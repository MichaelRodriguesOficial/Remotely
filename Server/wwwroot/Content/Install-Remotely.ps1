<#
.SYNOPSIS
   Installs the Remotely Client.
.DESCRIPTION
   Do not modify this script.  It was generated specifically for your account.
.EXAMPLE
   powershell.exe -f Install-Remotely.ps1
   powershell.exe -f Install-Remotely.ps1 -DeviceAlias "My Super Computer" -DeviceGroup "My Stuff"
   powershell.exe -f Install-Remotely.ps1 -DeviceGroupId "<ID do grupo>" -Tags "Financeiro, Notebook"
#>

param (
	[string]$DeviceAlias,
	[string]$DeviceGroup,
	[string]$DeviceGroupId,
	[string]$Tags,
	[string]$Path,
	[string]$OrganizationId,
	[string]$ServerUrl,
	[switch]$Uninstall,
	[switch]$Quiet
)

#region Set SecurityProtocol
# This will include all security protocols greater than or equal to TLS 1.2.
[System.Net.SecurityProtocolType]$SecurityProtocols = 0;
[System.Enum]::GetValues([System.Net.SecurityProtocolType]) | Where-Object {
	$_ -ge [System.Net.SecurityProtocolType]::Tls12
} | ForEach-Object {
	$SecurityProtocols = $SecurityProtocols -bor $_
}
[System.Net.ServicePointManager]::SecurityProtocol = $SecurityProtocols
#endregion

#region Set Variables
$LogPath = "$env:TEMP\Remotely_Install.txt"

[string]$HostName = $null
if ($ServerUrl) {
	$HostName = $ServerUrl
}

[string]$Organization = $null
if ($OrganizationId) {
	$Organization = $OrganizationId
}

# Grupo e tags escolhidos em "Instalar agente" (o servidor preenche estas linhas no link).
# Vão no ConnectionInfo.json; o agente manda ao servidor na primeira conexão e apaga de lá.
[string]$InstallerGroupId = $null
if ($DeviceGroupId) {
	$InstallerGroupId = $DeviceGroupId
}

[string]$InstallerTags = $null
if ($Tags) {
	$InstallerTags = $Tags
}

$ConnectionInfo = $null

if ([System.Environment]::Is64BitOperatingSystem) {
	$Platform = "x64"
}
else {
	$Platform = "x86"
}

$InstallPath = "$env:ProgramFiles\Remotely"
#endregion

#region Functions
function Write-Log($Message) {
	if (!$Quiet) {
		Write-Host $Message
	}
	"$((Get-Date).ToString()) - $Message" | Out-File -FilePath $LogPath -Append
}
function Do-Exit() {
	Write-Log "Exiting..."
	Start-Sleep -Seconds 3
	exit
}
function Is-Administrator() {
	$Identity = [Security.Principal.WindowsIdentity]::GetCurrent()
	$Principal = New-Object System.Security.Principal.WindowsPrincipal -ArgumentList $Identity
	return $Principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Run-StartupChecks {

	if (!$HostName -or !$Organization) {
		Write-Log "Required parameters are missing.  Please try downloading the installer again."
		Do-Exit
	}

	if (!(Is-Administrator)) {
		Write-Log -Message "Install script requires elevation.  Attempting to self-elevate..."
		Start-Sleep -Seconds 3

		$Params = "-File `"$($MyInvocation.ScriptName)`"";
		if ($OrganizationId) {
			$Params += " -OrganizationId $OrganizationId"
		}
		if ($ServerUrl) {
			$Params += " -ServerUrl $ServerUrl"
		}
		if ($DeviceAlias) {
			$Params += " -DeviceAlias $DeviceAlias"
		}
		if ($DeviceGroup) {
			$Params += " -DeviceGroup $DeviceGroup"
		}
		if ($InstallerGroupId) {
			$Params += " -DeviceGroupId `"$InstallerGroupId`""
		}
		if ($InstallerTags) {
			$Params += " -Tags `"$InstallerTags`""
		}
		if ($Path) {
			$Params += " -Path `"$Path`""
		}
		if ($Uninstall) {
			$Params += " -Uninstall"
		}
		if ($Quiet) {
			$Params += " -Quiet"
		}
		Start-Process -FilePath powershell.exe -ArgumentList $Params -Verb RunAs
		exit
	}
}

function Stop-Remotely {
	Stop-Service -Name Remotely_Service -Force -ErrorAction SilentlyContinue
	Start-Process -FilePath "cmd.exe" -ArgumentList "/c sc delete Remotely_Service" -Wait -WindowStyle Hidden
	Stop-Process -Name Remotely_Agent -Force -ErrorAction SilentlyContinue
	Stop-Process -Name Remotely_Desktop -Force -ErrorAction SilentlyContinue
	# Qualquer outro programa aberto de dentro da pasta (versoes antigas tinham outros nomes) travaria os arquivos.
	Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$InstallPath\", [System.StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue
	# O servico so some de verdade quando para; ate la o New-Service falharia ("marcado para exclusao").
	for ($i = 0; $i -lt 30 -and (Get-Service -Name Remotely_Service -ErrorAction SilentlyContinue); $i++) {
		Start-Sleep -Seconds 1
	}
	Start-Sleep -Seconds 1
}

# Confere o pacote ANTES de mexer na instalacao atual: um download cortado ou trocado por uma pagina de
# bloqueio (proxy, antivirus, filtro de rede) nao pode apagar o agente que esta funcionando.
function Test-Package($File) {
	try {
		Add-Type -AssemblyName System.IO.Compression.FileSystem
		$Zip = [System.IO.Compression.ZipFile]::OpenRead($File)
		try {
			return [bool]($Zip.Entries | Where-Object { $_.FullName -eq "Remotely_Agent.exe" })
		}
		finally {
			$Zip.Dispose()
		}
	}
	catch {
		$Size = (Get-Item -Path $File -ErrorAction SilentlyContinue).Length
		Write-Log "Pacote invalido ($Size bytes): $($_.Exception.Message)"
		return $false
	}
}

function Uninstall-Remotely {
	Stop-Remotely
	# Atalhos, Programas e Recursos, chave do registro e ícone da bandeja (criados pelo agente).
	$AppKey = Get-ItemProperty -Path "HKLM:\SOFTWARE\Remotely" -ErrorAction SilentlyContinue
	if ($AppKey -and $AppKey.ShortcutName) {
		Remove-Item -Path "$env:PUBLIC\Desktop\$($AppKey.ShortcutName).lnk" -Force -ErrorAction SilentlyContinue
		Remove-Item -Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\$($AppKey.ShortcutName).lnk" -Force -ErrorAction SilentlyContinue
	}
	Remove-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run" -Name "RemotelyTray" -Force -ErrorAction SilentlyContinue
	Remove-Item -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Remotely" -Recurse -Force -ErrorAction SilentlyContinue
	Remove-Item -Path "HKLM:\SOFTWARE\Remotely" -Recurse -Force -ErrorAction SilentlyContinue
	Remove-Item -Path $InstallPath -Force -Recurse -ErrorAction SilentlyContinue
	Remove-NetFirewallRule -Name "Remotely Desktop Unattended" -ErrorAction SilentlyContinue
}

function Install-Remotely {
	if ((Test-Path -Path "$InstallPath") -and (Test-Path -Path "$InstallPath\ConnectionInfo.json")) {
		$ConnectionInfo = Get-Content -Path "$InstallPath\ConnectionInfo.json" | ConvertFrom-Json
		if ($ConnectionInfo) {
			$ConnectionInfo.Host = $HostName
			$ConnectionInfo.OrganizationID = $Organization
			$ConnectionInfo.ServerVerificationToken = ""
		}
	}
	else {
		New-Item -ItemType Directory -Path "$InstallPath" -Force
	}

	if (!$ConnectionInfo) {
		$NewDeviceId = [System.Guid]::NewGuid().ToString();
		$ConnectionInfo = @{
			DeviceID                = $NewDeviceId;
			Host                    = $HostName;
			OrganizationID          = $Organization;
			ServerVerificationToken = "";
		}
	}

	if ($InstallerGroupId -or $InstallerTags) {
		if ($ConnectionInfo -is [hashtable]) {
			$ConnectionInfo.EnrollGroupId = $InstallerGroupId
			$ConnectionInfo.EnrollTags = $InstallerTags
		}
		else {
			$ConnectionInfo | Add-Member -NotePropertyName EnrollGroupId -NotePropertyValue $InstallerGroupId -Force
			$ConnectionInfo | Add-Member -NotePropertyName EnrollTags -NotePropertyValue $InstallerTags -Force
		}
		Write-Log "Grupo e tags do instalador serao aplicados na primeira conexao."
	}

	if ($HostName.EndsWith("/")) {
		$HostName = $HostName.Substring(0, $HostName.LastIndexOf("/"))
	}

	# Pasta nova dentro de Arquivos de Programas (so administrador escreve): no TEMP do usuario,
	# outro programa do usuario poderia trocar o pacote entre o download e a extracao (e rodar como SYSTEM).
	$DownloadDir = Join-Path $env:ProgramFiles ("Remotely_Install_" + [System.Guid]::NewGuid().ToString("N"))
	New-Item -ItemType Directory -Path $DownloadDir -Force | Out-Null
	$PackagePath = Join-Path $DownloadDir "Remotely-Win-$Platform.zip"

	if ($Path) {
		Write-Log "Copying install files..."
		Copy-Item -Path $Path -Destination $PackagePath

	}
	else {
		$ProgressPreference = 'SilentlyContinue'
		Write-Log "Downloading client..."
		Invoke-WebRequest -Uri "$HostName/Content/Remotely-Win-$Platform.zip" -OutFile $PackagePath -UseBasicParsing
		$ProgressPreference = 'Continue'
	}

	if (!(Test-Path -Path $PackagePath)) {
		Write-Log "Client files failed to download."
		Do-Exit
	}

	if (!(Test-Package $PackagePath)) {
		Write-Log "Baixando o pacote de novo direto do servidor..."
		Remove-Item -Path $PackagePath -Force -ErrorAction SilentlyContinue
		$ProgressPreference = 'SilentlyContinue'
		try {
			Invoke-WebRequest -Uri "$HostName/Content/Remotely-Win-$Platform.zip" -OutFile $PackagePath -UseBasicParsing
		}
		catch {
			Write-Log "Download falhou: $($_.Exception.Message)"
		}
		$ProgressPreference = 'Continue'
		if (!(Test-Path -Path $PackagePath) -or !(Test-Package $PackagePath)) {
			Write-Log "Pacote continua invalido. Nada foi alterado: o agente atual continua instalado."
			Remove-Item -Path $DownloadDir -Recurse -Force -ErrorAction SilentlyContinue
			Do-Exit
		}
	}

	Stop-Remotely
	Get-ChildItem -Path $InstallPath | Where-Object { $_.Name -notlike "ConnectionInfo.json" } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

	# Um arquivo ainda preso (antivirus, programa fechando) nao pode deixar o computador sem agente: tenta de novo.
	for ($i = 1; $i -le 5; $i++) {
		try {
			Expand-Archive -Path $PackagePath -DestinationPath "$InstallPath" -Force -ErrorAction Stop
			break
		}
		catch {
			Write-Log "Extracao falhou (tentativa $i): $($_.Exception.Message)"
			if ($i -eq 5) { throw }
			Stop-Remotely
			Start-Sleep -Seconds 5
		}
	}
	Remove-Item -Path $DownloadDir -Recurse -Force -ErrorAction SilentlyContinue

	New-Item -ItemType File -Path "$InstallPath\ConnectionInfo.json" -Value (ConvertTo-Json -InputObject $ConnectionInfo) -Force

	if ($DeviceAlias -or $DeviceGroup) {
		$DeviceSetupOptions = @{
			DeviceAlias     = $DeviceAlias;
			DeviceGroupName = $DeviceGroup;
			OrganizationID  = $Organization;
			DeviceID        = $ConnectionInfo.DeviceID;
		}

		$Body = $DeviceSetupOptions | ConvertTo-Json
		Invoke-RestMethod -Method Post -ContentType "application/json" -Uri "$HostName/api/devices" -Body $Body
	}

	if (Get-Service -Name Remotely_Service -ErrorAction SilentlyContinue) {
		Write-Log "Servico ainda existe; aguardando a exclusao terminar."
		for ($i = 0; $i -lt 30 -and (Get-Service -Name Remotely_Service -ErrorAction SilentlyContinue); $i++) {
			Start-Sleep -Seconds 1
		}
	}
	New-Service -Name "Remotely_Service" -BinaryPathName "`"$InstallPath\Remotely_Agent.exe`"" -DisplayName "Remotely Service" -StartupType Automatic -Description "Background service that maintains a connection to the Remotely server.  The service is used for remote support and maintenance by this computer's administrators."
	Start-Process -FilePath "cmd.exe" -ArgumentList "/c sc.exe failure `"Remotely_Service`" reset=5 actions=restart/5000" -Wait -WindowStyle Hidden
	Start-Service -Name Remotely_Service
}

#endregion

#region Main

try {
	Run-StartupChecks

	Write-Log "Install/uninstall logs are being written to `"$LogPath`""

	if ($Uninstall) {
		Write-Log "Uninstall started."
		Uninstall-Remotely
		Write-Log "Uninstall completed."
		exit
	}
	else {
		Write-Log "Install started."
		Install-Remotely
		Write-Log "Install completed."
		exit
	}
}
catch {
	Write-Log -Message "Error occurred: $($Error[0].InvocationInfo.PositionMessage)"
	throw $Error[0]
}
#endregion