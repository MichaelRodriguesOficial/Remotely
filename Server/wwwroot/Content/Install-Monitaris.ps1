<#
.SYNOPSIS
   Installs the Monitaris Client.
.DESCRIPTION
   Do not modify this script.  It was generated specifically for your account.
.EXAMPLE
   powershell.exe -f Install-Monitaris.ps1
   powershell.exe -f Install-Monitaris.ps1 -DeviceAlias "My Super Computer" -DeviceGroup "My Stuff"
   powershell.exe -f Install-Monitaris.ps1 -DeviceGroupId "<ID do grupo>" -Tags "Financeiro, Notebook"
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
$LogPath = "$env:TEMP\Monitaris_Install.txt"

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

$InstallPath = "$env:ProgramFiles\Monitaris"
$DataPath = "$env:ProgramData\Monitaris"

# Ate a v1.73.1 o programa se chamava Remotely. Quem ja tem o agente antigo e migrado: mesmo computador
# no painel (ID e chave), dados levados junto, e o antigo so sai depois que o novo estiver rodando.
$OldInstallPath = "$env:ProgramFiles\Remotely"
$OldDataPath = "$env:ProgramData\Remotely"
$OldServiceName = "Remotely_Service"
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

function Stop-Monitaris {
	Stop-Service -Name Monitaris_Service -Force -ErrorAction SilentlyContinue
	Start-Process -FilePath "cmd.exe" -ArgumentList "/c sc delete Monitaris_Service" -Wait -WindowStyle Hidden
	Stop-Process -Name Monitaris_Agent -Force -ErrorAction SilentlyContinue
	Stop-Process -Name Monitaris_Desktop -Force -ErrorAction SilentlyContinue
	# Qualquer outro programa aberto de dentro da pasta (versoes antigas tinham outros nomes) travaria os arquivos.
	Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$InstallPath\", [System.StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue
	# O servico so some de verdade quando para; ate la o New-Service falharia ("marcado para exclusao").
	for ($i = 0; $i -lt 30 -and (Get-Service -Name Monitaris_Service -ErrorAction SilentlyContinue); $i++) {
		Start-Sleep -Seconds 1
	}
	Start-Sleep -Seconds 1
}

function Test-OldAgent {
	return [bool](Get-Service -Name $OldServiceName -ErrorAction SilentlyContinue) -or (Test-Path -Path "$OldInstallPath\ConnectionInfo.json")
}

# Para o agente antigo sem apagar nada, para poder voltar a ele se o novo nao subir.
function Suspend-OldAgent {
	# Sem isto, o Windows religaria o servico antigo 5 segundos depois de ele ser encerrado.
	Start-Process -FilePath "cmd.exe" -ArgumentList "/c sc.exe failure $OldServiceName reset= 0 actions= `"`"" -Wait -WindowStyle Hidden
	Stop-Service -Name $OldServiceName -Force -ErrorAction SilentlyContinue
	Stop-Process -Name Remotely_Agent -Force -ErrorAction SilentlyContinue
	Stop-Process -Name Remotely_Desktop -Force -ErrorAction SilentlyContinue
	# Aberto pelo agente antigo, este script comeca dentro da pasta dele, e o PowerShell nao apaga a pasta em que esta.
	Set-Location -Path $env:SystemRoot
	[System.Environment]::CurrentDirectory = $env:SystemRoot
	Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$OldInstallPath\", [System.StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue
	Start-Sleep -Seconds 1
}

function Restore-OldAgent {
	Write-Log "O agente novo nao subiu. Voltando para o agente anterior."
	Stop-Monitaris
	# O agente novo pode ter registrado a chave deste computador no servidor: o antigo precisa dela.
	if (Test-Path -Path "$InstallPath\ConnectionInfo.json") {
		Copy-Item -Path "$InstallPath\ConnectionInfo.json" -Destination "$OldInstallPath\ConnectionInfo.json" -Force -ErrorAction SilentlyContinue
	}
	Start-Process -FilePath "cmd.exe" -ArgumentList "/c sc.exe failure $OldServiceName reset= 5 actions= restart/5000" -Wait -WindowStyle Hidden
	Start-Service -Name $OldServiceName -ErrorAction SilentlyContinue
	# So agora: se a volta falhasse, a configuracao ainda estaria nas duas pastas.
	if ((Get-Service -Name $OldServiceName -ErrorAction SilentlyContinue).Status -eq "Running") {
		Remove-Item -Path $InstallPath -Recurse -Force -ErrorAction SilentlyContinue
		Write-Log "Agente anterior rodando de novo."
	}
}

# Atalhos, bandeja e registro do nome antigo. Antes de ligar o agente novo, porque ele cria os dele na
# partida e os atalhos podem ter o mesmo nome (o da Personalizacao). O antigo refaz os seus se voltar.
function Remove-OldRegistration {
	$AppKey = Get-ItemProperty -Path "HKLM:\SOFTWARE\Remotely" -ErrorAction SilentlyContinue
	if ($AppKey -and $AppKey.ShortcutName) {
		Remove-Item -Path "$env:PUBLIC\Desktop\$($AppKey.ShortcutName).lnk" -Force -ErrorAction SilentlyContinue
		Remove-Item -Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\$($AppKey.ShortcutName).lnk" -Force -ErrorAction SilentlyContinue
	}
	Remove-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run" -Name "RemotelyTray" -Force -ErrorAction SilentlyContinue
	Remove-Item -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Remotely" -Recurse -Force -ErrorAction SilentlyContinue
	Remove-Item -Path "HKLM:\SOFTWARE\Remotely" -Recurse -Force -ErrorAction SilentlyContinue
	Remove-NetFirewallRule -Name "Remotely Desktop Unattended" -ErrorAction SilentlyContinue
}

function Remove-OldAgent {
	Suspend-OldAgent
	Start-Process -FilePath "cmd.exe" -ArgumentList "/c sc.exe delete $OldServiceName" -Wait -WindowStyle Hidden
	# Um programa que ainda esta fechando pode segurar a pasta por alguns segundos.
	for ($i = 0; $i -lt 15 -and ((Test-Path -Path $OldInstallPath) -or (Test-Path -Path $OldDataPath)); $i++) {
		Remove-Item -Path $OldInstallPath, $OldDataPath -Recurse -Force -ErrorAction SilentlyContinue
		Start-Sleep -Seconds 1
	}
	foreach ($Folder in $OldInstallPath, $OldDataPath) {
		if (Test-Path -Path $Folder) {
			$Left = @(Get-ChildItem -Path $Folder -Recurse -Force -ErrorAction SilentlyContinue)
			Write-Log "A pasta $Folder ficou para tras com $($Left.Count) itens. $(($Left | Select-Object -First 5 -ExpandProperty FullName) -join '; ')"
		}
	}
}

# Copias do registro, modo perdido e logs. O robocopy leva junto as permissoes de cada arquivo.
function Copy-OldData {
	if (Test-Path -Path $OldDataPath) {
		& robocopy.exe $OldDataPath $DataPath /E /COPY:DATS /XD Presence /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
		if ($LASTEXITCODE -ge 8) {
			Write-Log "Parte dos dados antigos nao foi copiada (robocopy $LASTEXITCODE)."
		}
	}
}

# O servico precisa ficar de pe por 15 segundos seguidos (ate 1 minuto e meio de tentativa).
function Test-NewAgent {
	$Good = 0
	for ($i = 0; $i -lt 90 -and $Good -lt 15; $i++) {
		$Service = Get-Service -Name Monitaris_Service -ErrorAction SilentlyContinue
		if ($Service -and $Service.Status -eq "Running" -and (Get-Process -Name Monitaris_Agent -ErrorAction SilentlyContinue)) {
			$Good++
		}
		else {
			$Good = 0
		}
		Start-Sleep -Seconds 1
	}
	return $Good -ge 15
}

# Confere o pacote ANTES de mexer na instalacao atual: um download cortado ou trocado por uma pagina de
# bloqueio (proxy, antivirus, filtro de rede) nao pode apagar o agente que esta funcionando.
function Test-Package($File) {
	try {
		Add-Type -AssemblyName System.IO.Compression.FileSystem
		$Zip = [System.IO.Compression.ZipFile]::OpenRead($File)
		try {
			return [bool]($Zip.Entries | Where-Object { $_.FullName -eq "Monitaris_Agent.exe" })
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

function Uninstall-Monitaris {
	Stop-Monitaris
	# Atalhos, Programas e Recursos, chave do registro e ícone da bandeja (criados pelo agente).
	$AppKey = Get-ItemProperty -Path "HKLM:\SOFTWARE\Monitaris" -ErrorAction SilentlyContinue
	if ($AppKey -and $AppKey.ShortcutName) {
		Remove-Item -Path "$env:PUBLIC\Desktop\$($AppKey.ShortcutName).lnk" -Force -ErrorAction SilentlyContinue
		Remove-Item -Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\$($AppKey.ShortcutName).lnk" -Force -ErrorAction SilentlyContinue
	}
	Remove-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run" -Name "MonitarisTray" -Force -ErrorAction SilentlyContinue
	Remove-Item -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Monitaris" -Recurse -Force -ErrorAction SilentlyContinue
	Remove-Item -Path "HKLM:\SOFTWARE\Monitaris" -Recurse -Force -ErrorAction SilentlyContinue
	Remove-Item -Path $InstallPath -Force -Recurse -ErrorAction SilentlyContinue
	if (Test-OldAgent) {
		Remove-OldRegistration
		Remove-OldAgent
	}
}

function Install-Monitaris {
	$Migrating = Test-OldAgent
	$SavedConnection = "$InstallPath\ConnectionInfo.json"
	if (!(Test-Path -Path $SavedConnection) -and (Test-Path -Path "$OldInstallPath\ConnectionInfo.json")) {
		Write-Log "Agente com o nome antigo encontrado: o computador continua com o mesmo ID no painel."
		$SavedConnection = "$OldInstallPath\ConnectionInfo.json"
	}

	if (Test-Path -Path $SavedConnection) {
		$ConnectionInfo = Get-Content -Path $SavedConnection | ConvertFrom-Json
		if ($ConnectionInfo) {
			$ConnectionInfo.Host = $HostName
			$ConnectionInfo.OrganizationID = $Organization
			$ConnectionInfo.ServerVerificationToken = ""
		}
	}
	New-Item -ItemType Directory -Path "$InstallPath" -Force | Out-Null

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
	$DownloadDir = Join-Path $env:ProgramFiles ("Monitaris_Install_" + [System.Guid]::NewGuid().ToString("N"))
	New-Item -ItemType Directory -Path $DownloadDir -Force | Out-Null
	$PackagePath = Join-Path $DownloadDir "Monitaris-Win-$Platform.zip"

	if ($Path) {
		Write-Log "Copying install files..."
		Copy-Item -Path $Path -Destination $PackagePath

	}
	else {
		$ProgressPreference = 'SilentlyContinue'
		Write-Log "Downloading client..."
		Invoke-WebRequest -Uri "$HostName/Content/Monitaris-Win-$Platform.zip" -OutFile $PackagePath -UseBasicParsing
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
			Invoke-WebRequest -Uri "$HostName/Content/Monitaris-Win-$Platform.zip" -OutFile $PackagePath -UseBasicParsing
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

	try {
		Stop-Monitaris
		if ($Migrating) {
			Write-Log "Parando o agente antigo e copiando os dados dele."
			Suspend-OldAgent
			Copy-OldData
		}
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
				Stop-Monitaris
				Start-Sleep -Seconds 5
			}
		}
		Remove-Item -Path $DownloadDir -Recurse -Force -ErrorAction SilentlyContinue
		# O pacote traz uma copia do executavel com o nome antigo so para os agentes antigos aceitarem a atualizacao.
		Remove-Item -Path "$InstallPath\Remotely_Agent*" -Force -ErrorAction SilentlyContinue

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

		if (Get-Service -Name Monitaris_Service -ErrorAction SilentlyContinue) {
			Write-Log "Servico ainda existe; aguardando a exclusao terminar."
			for ($i = 0; $i -lt 30 -and (Get-Service -Name Monitaris_Service -ErrorAction SilentlyContinue); $i++) {
				Start-Sleep -Seconds 1
			}
		}
		New-Service -Name "Monitaris_Service" -BinaryPathName "`"$InstallPath\Monitaris_Agent.exe`"" -DisplayName "Monitaris Service" -StartupType Automatic -Description "Background service that maintains a connection to the Monitaris server.  The service is used for remote support and maintenance by this computer's administrators."
		Start-Process -FilePath "cmd.exe" -ArgumentList "/c sc.exe failure `"Monitaris_Service`" reset=5 actions=restart/5000" -Wait -WindowStyle Hidden
		if ($Migrating) {
			Remove-OldRegistration
		}
		Start-Service -Name Monitaris_Service

		if ($Migrating) {
			if (!(Test-NewAgent)) {
				throw "O servico Monitaris_Service nao ficou rodando."
			}
			Remove-OldAgent
			Write-Log "Migracao do Remotely para o Monitaris concluida."
		}
	}
	catch {
		if ($Migrating -and (Get-Service -Name $OldServiceName -ErrorAction SilentlyContinue)) {
			Restore-OldAgent
		}
		throw
	}
}

#endregion

#region Main

try {
	Run-StartupChecks

	Write-Log "Install/uninstall logs are being written to `"$LogPath`""

	if ($Uninstall) {
		Write-Log "Uninstall started."
		Uninstall-Monitaris
		Write-Log "Uninstall completed."
		exit
	}
	else {
		Write-Log "Install started."
		Install-Monitaris
		Write-Log "Install completed."
		exit
	}
}
catch {
	Write-Log -Message "Error occurred: $($Error[0].InvocationInfo.PositionMessage)"
	throw $Error[0]
}
#endregion