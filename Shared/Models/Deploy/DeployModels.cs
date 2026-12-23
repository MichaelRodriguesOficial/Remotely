using Monitaris.Shared.Enums;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Monitaris.Shared.Models.Deploy;

public static class DeployPlatforms
{
    public const string Windows = "windows";
    public const string Linux = "linux";
    public const string Any = "any";

    public static readonly string[] All = [Windows, Linux, Any];

    public static string Label(string? platform) => platform switch
    {
        Windows => "Windows",
        Linux => "Linux",
        Any => "Windows e Linux",
        _ => platform ?? string.Empty
    };

    /// <summary>O pacote serve para o sistema do computador (texto de <c>Device.Platform</c>)?</summary>
    public static bool Matches(string? packagePlatform, string? devicePlatform)
    {
        if (packagePlatform == Any)
        {
            return true;
        }
        var device = devicePlatform?.ToLowerInvariant() ?? string.Empty;
        return packagePlatform switch
        {
            Windows => device.Contains("win"),
            Linux => device.Contains("linux"),
            _ => false
        };
    }
}

public static class DeployOperations
{
    public const string Install = "install";
    public const string Uninstall = "uninstall";

    public static readonly string[] All = [Install, Uninstall];

    public static string Label(string? operation) => operation == Uninstall ? "Desinstalar" : "Instalar";
}

public static class DeployJobKinds
{
    public const string Package = "package";
    public const string Script = "script";
}

/// <summary>Repetição de uma implantação (todo dia, toda semana...).</summary>
public static class DeployRepeat
{
    public const string Hourly = "hourly";
    public const string Daily = "daily";
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";

    public static readonly string[] All = [Hourly, Daily, Weekly, Monthly];

    public static bool IsValid(string? value) => value is null || All.Contains(value);

    public static string Label(string? value) => value switch
    {
        Hourly => "De hora em hora",
        Daily => "Todo dia",
        Weekly => "Toda semana",
        Monthly => "Todo mês",
        _ => "Uma vez"
    };

    public static string? FromLegacy(RepeatInterval interval) => interval switch
    {
        RepeatInterval.Hourly => Hourly,
        RepeatInterval.Daily => Daily,
        RepeatInterval.Weekly => Weekly,
        RepeatInterval.Monthly => Monthly,
        _ => null
    };

    private static DateTimeOffset Step(DateTimeOffset from, string interval) => interval switch
    {
        Hourly => from.AddHours(1),
        Daily => from.AddDays(1),
        Weekly => from.AddDays(7),
        Monthly => from.AddMonths(1),
        _ => DateTimeOffset.MaxValue
    };

    /// <summary>Próxima repetição depois de <paramref name="after"/>, mantendo o horário de <paramref name="anchor"/>.</summary>
    public static DateTimeOffset? Next(DateTimeOffset anchor, string? interval, DateTimeOffset after)
    {
        if (interval is null || !All.Contains(interval))
        {
            return null;
        }

        var next = anchor;
        var guard = 0;
        while (next <= after && guard++ < 100_000)
        {
            next = Step(next, interval);
        }
        return next;
    }

    /// <summary>"Todo dia às 03:00", "Toda semana (domingo) às 03:00".</summary>
    public static string Describe(string? interval, DateTimeOffset anchor)
    {
        var local = anchor.ToLocalTime();
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return interval switch
        {
            Hourly => $"De hora em hora (minuto {local:mm})",
            Daily => $"Todo dia às {time}",
            Weekly => $"Toda {DayName(local.DayOfWeek)} às {time}",
            Monthly => $"Todo dia {local.Day} do mês às {time}",
            _ => "Uma vez"
        };
    }

    public static string DayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => "domingo",
        DayOfWeek.Monday => "segunda",
        DayOfWeek.Tuesday => "terça",
        DayOfWeek.Wednesday => "quarta",
        DayOfWeek.Thursday => "quinta",
        DayOfWeek.Friday => "sexta",
        _ => "sábado"
    };
}

public static class DeployJobStatuses
{
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Canceled = "Canceled";
    public const string Finished = "Finished";

    public static string Label(string? status) => status switch
    {
        Active => "Ativa",
        Paused => "Pausada",
        Canceled => "Cancelada",
        Finished => "Encerrada",
        _ => status ?? string.Empty
    };
}

public static class DeployTargetStatuses
{
    /// <summary>Esperando o computador ficar online (ou a janela de horário).</summary>
    public const string Pending = "Pending";
    public const string Sent = "Sent";
    public const string Downloading = "Downloading";
    public const string Checking = "Checking";
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";

    /// <summary>As verificações mostraram que não era preciso fazer nada (ex.: já instalado).</summary>
    public const string Skipped = "Skipped";
    public const string Failed = "Failed";

    /// <summary>Falhou e vai tentar de novo em <see cref="Entities.DeployJobTarget.NextAttemptAt"/>.</summary>
    public const string Retrying = "Retrying";
    public const string Canceled = "Canceled";

    /// <summary>O pacote não é para o sistema desse computador.</summary>
    public const string Incompatible = "Incompatible";

    /// <summary>A distribuição terminou (data final) sem o computador aparecer.</summary>
    public const string Expired = "Expired";

    public static readonly string[] InProgress = [Sent, Downloading, Checking, Running];
    public static readonly string[] Done = [Succeeded, Skipped, Failed, Canceled, Incompatible, Expired];
    public static readonly string[] Ok = [Succeeded, Skipped];

    public static bool IsInProgress(string? status) => InProgress.Contains(status);
    public static bool IsDone(string? status) => Done.Contains(status);

    public static string Label(string? status) => status switch
    {
        Pending => "Aguardando",
        Sent => "Enviado",
        Downloading => "Baixando",
        Checking => "Verificando",
        Running => "Executando",
        Succeeded => "Concluído",
        Skipped => "Não necessário",
        Failed => "Erro",
        Retrying => "Nova tentativa",
        Canceled => "Cancelado",
        Incompatible => "Incompatível",
        Expired => "Não executado",
        _ => status ?? string.Empty
    };
}

/// <summary>O que fazer quando uma verificação não é atendida.</summary>
public static class DeployCheckFailBehaviors
{
    /// <summary>Para com erro.</summary>
    public const string Abort = "abort";

    /// <summary>Para sem erro: não é preciso fazer nada (ex.: já instalado).</summary>
    public const string Skip = "skip";

    /// <summary>Registra um aviso e segue.</summary>
    public const string Warn = "warn";

    public static readonly string[] All = [Skip, Abort, Warn];

    public static string Label(string? value) => value switch
    {
        Abort => "Parar com erro",
        Skip => "Pular o computador (já está ok)",
        Warn => "Só avisar e seguir",
        _ => value ?? string.Empty
    };
}

public static class DeployCheckTypes
{
    public const string FileExists = "fileExists";
    public const string FileMissing = "fileMissing";
    public const string DirectoryExists = "dirExists";
    public const string DirectoryMissing = "dirMissing";
    public const string FileSizeGreater = "fileSizeGreater";
    public const string FileSizeLower = "fileSizeLower";
    public const string FileHashEquals = "fileHash";
    public const string FileHashDiffers = "fileHashDiffers";
    public const string FreeSpaceGreater = "freeSpace";
    public const string RegistryKeyExists = "regKeyExists";
    public const string RegistryKeyMissing = "regKeyMissing";
    public const string RegistryValueExists = "regValueExists";
    public const string RegistryValueMissing = "regValueMissing";
    public const string RegistryValueEquals = "regValueEquals";
    public const string RegistryValueDiffers = "regValueDiffers";
    public const string SoftwareInstalled = "softwareInstalled";
    public const string SoftwareMissing = "softwareMissing";
    public const string WingetInstalled = "wingetInstalled";
    public const string WingetMissing = "wingetMissing";
    public const string Command = "command";

    public sealed record Info(string Type, string Label, string Help, bool WindowsOnly, bool UsesPath, bool UsesName, bool UsesValue, string? PathLabel = null, string? NameLabel = null, string? ValueLabel = null);

    public static readonly IReadOnlyList<Info> All =
    [
        new(SoftwareMissing, "Software não instalado", "Segue se nenhum programa instalado tem esse nome (ou tem versão menor que a informada).", false, false, true, true, NameLabel: "Nome contém", ValueLabel: "Versão mínima (opcional)"),
        new(SoftwareInstalled, "Software instalado", "Segue se há um programa instalado com esse nome (e versão mínima, se informada).", false, false, true, true, NameLabel: "Nome contém", ValueLabel: "Versão mínima (opcional)"),
        new(FileExists, "Arquivo existe", "Segue se o arquivo existe.", false, true, false, false, PathLabel: "Arquivo"),
        new(FileMissing, "Arquivo não existe", "Segue se o arquivo não existe.", false, true, false, false, PathLabel: "Arquivo"),
        new(DirectoryExists, "Pasta existe", "Segue se a pasta existe.", false, true, false, false, PathLabel: "Pasta"),
        new(DirectoryMissing, "Pasta não existe", "Segue se a pasta não existe.", false, true, false, false, PathLabel: "Pasta"),
        new(FileSizeGreater, "Arquivo maior que", "Segue se o arquivo existe e tem mais que o tamanho informado.", false, true, false, true, PathLabel: "Arquivo", ValueLabel: "Tamanho (MB)"),
        new(FileSizeLower, "Arquivo menor que", "Segue se o arquivo existe e tem menos que o tamanho informado.", false, true, false, true, PathLabel: "Arquivo", ValueLabel: "Tamanho (MB)"),
        new(FileHashEquals, "Hash do arquivo igual", "Segue se o SHA-256 do arquivo é o informado.", false, true, false, true, PathLabel: "Arquivo", ValueLabel: "SHA-256"),
        new(FileHashDiffers, "Hash do arquivo diferente", "Segue se o arquivo não existe ou o SHA-256 é outro.", false, true, false, true, PathLabel: "Arquivo", ValueLabel: "SHA-256"),
        new(FreeSpaceGreater, "Espaço livre maior que", "Segue se a unidade do caminho tem pelo menos esse espaço livre.", false, true, false, true, PathLabel: "Unidade ou pasta", ValueLabel: "Espaço (MB)"),
        new(RegistryKeyExists, "Chave do registro existe", "Segue se a chave existe (ex.: HKLM\\SOFTWARE\\Empresa).", true, true, false, false, PathLabel: "Chave"),
        new(RegistryKeyMissing, "Chave do registro não existe", "Segue se a chave não existe.", true, true, false, false, PathLabel: "Chave"),
        new(RegistryValueExists, "Valor do registro existe", "Segue se o valor existe na chave.", true, true, true, false, PathLabel: "Chave", NameLabel: "Nome do valor"),
        new(RegistryValueMissing, "Valor do registro não existe", "Segue se o valor não existe na chave.", true, true, true, false, PathLabel: "Chave", NameLabel: "Nome do valor"),
        new(RegistryValueEquals, "Valor do registro igual a", "Segue se o valor existe e é igual ao informado.", true, true, true, true, PathLabel: "Chave", NameLabel: "Nome do valor", ValueLabel: "Conteúdo"),
        new(RegistryValueDiffers, "Valor do registro diferente de", "Segue se o valor não existe ou é diferente do informado.", true, true, true, true, PathLabel: "Chave", NameLabel: "Nome do valor", ValueLabel: "Conteúdo"),
        new(WingetMissing, "Não instalado pelo winget", "Segue se o winget não encontra o pacote instalado (ex.: Google.Chrome).", true, false, true, false, NameLabel: "ID do pacote no winget"),
        new(WingetInstalled, "Instalado (winget)", "Segue se o winget encontra o pacote instalado.", true, false, true, false, NameLabel: "ID do pacote no winget"),
        new(Command, "Comando retorna sucesso", "Segue se o script termina com código 0.", false, false, false, false),
    ];

    public static Info? Get(string? type) => All.FirstOrDefault(x => x.Type == type);
}

public static class DeployActionTypes
{
    public const string Command = "command";
    public const string Msi = "msi";
    public const string Installer = "installer";
    public const string Extract = "extract";
    public const string Copy = "copy";
    public const string Move = "move";
    public const string Delete = "delete";
    public const string CreateDirectory = "mkdir";
    public const string Winget = "winget";
    public const string WindowsUpdate = "windows-update";
    public const string Registry = "registry";
    public const string Reboot = "reboot";

    public sealed record Info(string Type, string Label, string Icon, string Help, bool WindowsOnly);

    public static readonly IReadOnlyList<Info> All =
    [
        new(Command, "Executar script", "fa-solid fa-terminal", "PowerShell, CMD ou Bash. Código de saída e texto da saída decidem se deu certo.", false),
        new(Msi, "Instalar MSI", "fa-solid fa-box-open", "msiexec com o arquivo do pacote (silencioso por padrão).", true),
        new(Installer, "Executar instalador", "fa-solid fa-gear", "Roda um .exe (ou outro executável) do pacote com os argumentos informados.", false),
        new(Extract, "Extrair .zip", "fa-regular fa-file-zipper", "Extrai um .zip do pacote para uma pasta.", false),
        new(Copy, "Copiar", "fa-regular fa-copy", "Copia arquivo ou pasta.", false),
        new(Move, "Mover", "fa-solid fa-right-left", "Move arquivo ou pasta.", false),
        new(Delete, "Excluir", "fa-regular fa-trash-can", "Exclui arquivo ou pasta.", false),
        new(CreateDirectory, "Criar pasta", "fa-solid fa-folder-plus", "Cria a pasta (e as de cima, se faltarem).", false),
        new(Winget, "winget", "fa-brands fa-windows", "Instala, atualiza ou remove um programa do catálogo do winget (sem enviar instalador).", true),
        new(WindowsUpdate, "Windows Update", "fa-solid fa-shield-halved", "Procura e instala as atualizações do Windows (segurança, críticas ou todas).", true),
        new(Registry, "Registro", "fa-solid fa-sitemap", "Grava ou apaga um valor (ou apaga uma chave) no registro do Windows.", true),
        new(Reboot, "Reiniciar o computador", "fa-solid fa-rotate-right", "Reinicia no fim, depois de relatar o resultado.", false),
    ];

    public static Info? Get(string? type) => All.FirstOrDefault(x => x.Type == type);
}

public static class DeployActionErrorBehaviors
{
    public const string Abort = "abort";
    public const string Continue = "continue";
}

public static class DeployFileSources
{
    public const string Upload = "upload";
    public const string Url = "url";
}

/// <summary>Arquivo usado pelo pacote. Fica na pasta do pacote no computador, com o nome <see cref="Name"/>.</summary>
public class DeployPackageFile
{
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = DeployFileSources.Upload;

    /// <summary>ID do <see cref="Entities.DeployFile"/> (upload).</summary>
    public string? FileId { get; set; }

    /// <summary>Endereço de download (link).</summary>
    public string? Url { get; set; }

    /// <summary>SHA-256 esperado (obrigatório no upload; opcional no link).</summary>
    public string? Sha256 { get; set; }

    public long? Size { get; set; }
}

public class DeployCheck
{
    public string Type { get; set; } = DeployCheckTypes.FileExists;

    /// <summary>Descrição opcional que aparece no log.</summary>
    public string? Label { get; set; }

    public string? Path { get; set; }
    public string? Name { get; set; }
    public string? Value { get; set; }

    public ScriptingShell Shell { get; set; } = ScriptingShell.WinPS;
    public string? Script { get; set; }

    public string OnFail { get; set; } = DeployCheckFailBehaviors.Abort;
}

public class DeployAction
{
    public string Type { get; set; } = DeployActionTypes.Command;
    public string? Label { get; set; }

    public ScriptingShell Shell { get; set; } = ScriptingShell.WinPS;
    public string? Script { get; set; }

    /// <summary>Arquivo do pacote (msi, instalador, zip).</summary>
    public string? File { get; set; }
    public string? Arguments { get; set; }

    public string? Source { get; set; }
    public string? Destination { get; set; }

    /// <summary>Caminho de excluir e criar pasta.</summary>
    public string? Path { get; set; }

    public int TimeoutMinutes { get; set; } = DeployLimits.DefaultTimeoutMinutes;

    /// <summary>Códigos de saída que contam como sucesso, separados por vírgula.</summary>
    public string? SuccessCodes { get; set; }

    /// <summary>Se informado, a saída precisa conter esse texto.</summary>
    public string? OutputContains { get; set; }

    /// <summary>Se informado, a saída não pode conter esse texto.</summary>
    public string? OutputNotContains { get; set; }

    public string OnError { get; set; } = DeployActionErrorBehaviors.Abort;

    /// <summary>Reiniciar: espera antes de reiniciar (segundos).</summary>
    public int RebootDelaySeconds { get; set; } = 60;

    /// <summary>winget: ID do pacote (ex.: Google.Chrome).</summary>
    public string? PackageId { get; set; }

    /// <summary>winget: <see cref="WingetModes"/>.</summary>
    public string? WingetMode { get; set; }

    /// <summary>winget: versão exata (opcional).</summary>
    public string? Version { get; set; }

    /// <summary>Windows Update: <see cref="WindowsUpdateCategories"/>.</summary>
    public string? UpdateCategories { get; set; }

    /// <summary>Windows Update: incluir drivers.</summary>
    public bool IncludeDrivers { get; set; }

    /// <summary>Registro: <see cref="RegistryActionModes"/>. A chave vai em <see cref="Path"/>.</summary>
    public string? RegistryMode { get; set; }
    public string? ValueName { get; set; }

    /// <summary>Registro: <see cref="Monitaris.Shared.Models.RegistryValueKinds"/>.</summary>
    public string? ValueKind { get; set; }
    public string? ValueData { get; set; }
}

public static class WingetModes
{
    public const string Install = "install";
    public const string Upgrade = "upgrade";
    public const string Uninstall = "uninstall";

    public static readonly string[] All = [Install, Upgrade, Uninstall];

    public static string Label(string? mode) => mode switch
    {
        Upgrade => "Atualizar (se instalado)",
        Uninstall => "Desinstalar",
        _ => "Instalar (ou manter)"
    };
}

public static class WindowsUpdateCategories
{
    public const string Security = "security";
    public const string Critical = "critical";
    public const string All = "all";

    public static readonly string[] Values = [Security, Critical, All];

    public static string Label(string? category) => category switch
    {
        Critical => "Segurança e críticas",
        All => "Todas (menos as opcionais de recurso)",
        _ => "Só de segurança"
    };
}

public static class RegistryActionModes
{
    public const string SetValue = "set";
    public const string DeleteValue = "delete-value";
    public const string DeleteKey = "delete-key";

    public static readonly string[] All = [SetValue, DeleteValue, DeleteKey];

    public static string Label(string? mode) => mode switch
    {
        DeleteValue => "Apagar valor",
        DeleteKey => "Apagar chave",
        _ => "Gravar valor"
    };
}

public class DeployPhase
{
    public List<DeployCheck> Checks { get; set; } = [];
    public List<DeployAction> Actions { get; set; } = [];
}

/// <summary>Conteúdo do pacote (guardado em JSON).</summary>
public class DeployDefinition
{
    public List<DeployPackageFile> Files { get; set; } = [];
    public DeployPhase Install { get; set; } = new();
    public DeployPhase Uninstall { get; set; } = new();

    public DeployPhase GetPhase(string? operation) => operation == DeployOperations.Uninstall ? Uninstall : Install;
}

/// <summary>Alvos de uma distribuição (guardado em JSON).</summary>
public class DeployTargets
{
    public List<string> DeviceIds { get; set; } = [];
    public List<string> GroupIds { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => DeviceIds.Count == 0 && GroupIds.Count == 0;
}

/// <summary>Pedido para o agente executar um pacote.</summary>
public class DeployInstruction
{
    public string TargetId { get; set; } = string.Empty;
    public string JobName { get; set; } = string.Empty;
    public string PackageName { get; set; } = string.Empty;
    public string? PackageVersion { get; set; }
    public string Operation { get; set; } = DeployOperations.Install;

    /// <summary>"package" ou "script" (só muda o texto do registro).</summary>
    public string Kind { get; set; } = DeployJobKinds.Package;
    public DeployPhase Phase { get; set; } = new();
    public List<DeployPackageFile> Files { get; set; } = [];

    /// <summary>Token para baixar os arquivos enviados ao servidor.</summary>
    public string DownloadToken { get; set; } = string.Empty;
}

public static class DeployLogLevels
{
    public const string Info = "info";
    public const string Warning = "warn";
    public const string Error = "error";
}

public class DeployLogEntry
{
    public DateTimeOffset At { get; set; }
    public string Level { get; set; } = DeployLogLevels.Info;
    public string Text { get; set; } = string.Empty;
}

/// <summary>Andamento enviado pelo agente durante a execução.</summary>
public class DeployProgress
{
    public string TargetId { get; set; } = string.Empty;
    public string Status { get; set; } = DeployTargetStatuses.Running;
    public string? Message { get; set; }
}

/// <summary>Resultado final enviado pelo agente.</summary>
public class DeployReport
{
    public string TargetId { get; set; } = string.Empty;

    /// <summary>Succeeded, Skipped, Failed ou Canceled.</summary>
    public string Status { get; set; } = DeployTargetStatuses.Failed;
    public string? Message { get; set; }
    public bool RebootRequired { get; set; }
    public List<DeployLogEntry> Log { get; set; } = [];
    public DateTimeOffset FinishedAt { get; set; }
}

public static class DeployLimits
{
    public const int MaxChecks = 30;
    public const int MaxActions = 50;
    public const int MaxFiles = 20;
    public const int MaxLogEntries = 400;
    public const int MaxLogTextLength = 4000;
    public const int MaxOutputChars = 8000;
    public const int DefaultTimeoutMinutes = 30;
    public const int MaxTimeoutMinutes = 240;
    public const int MaxAttempts = 10;
    public const int MaxTargets = 5000;

    /// <summary>Tamanho máximo padrão de um instalador enviado ao servidor (MB), se a configuração não disser outro.</summary>
    public const int DefaultMaxFileSizeMb = 4096;

    /// <summary>Por quanto tempo o servidor espera o resultado antes de considerar a execução perdida.</summary>
    public static TimeSpan RunTimeout(DeployPhase phase) =>
        TimeSpan.FromMinutes(Math.Min(24 * 60,
            60 + phase.Actions.Sum(x => Math.Clamp(x.TimeoutMinutes, 1, MaxTimeoutMinutes)) +
            phase.Checks.Count(x => x.Type == DeployCheckTypes.Command) * 5));
}

/// <summary>Regras puras usadas pelo agente e pelo servidor (com testes).</summary>
public static class DeployRules
{
    /// <summary>Marcador da pasta do pacote nos caminhos e argumentos.</summary>
    public const string PackageDirToken = "{pacote}";

    /// <summary>Variável de ambiente com a pasta do pacote, nos scripts.</summary>
    public const string PackageDirVariable = "MONITARIS_PACKAGE_DIR";

    /// <summary>Nome de antes da troca de nome: os scripts já salvos usam esta.</summary>
    public const string LegacyPackageDirVariable = "REMOTELY_PACKAGE_DIR";

    /// <summary>"0, 3010" → {0, 3010}. Vazio → só 0. Inválido → null.</summary>
    public static HashSet<int>? ParseSuccessCodes(string? codes, int[]? defaults = null)
    {
        var result = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(codes))
        {
            foreach (var code in defaults ?? [0])
            {
                result.Add(code);
            }
            return result;
        }

        foreach (var part in codes.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            {
                return null;
            }
            result.Add(code);
        }
        return result;
    }

    /// <summary>Códigos de sucesso padrão do MSI: 0, 3010 (reiniciar depois) e 1641 (reiniciando).</summary>
    public static readonly int[] MsiSuccessCodes = [0, 3010, 1641];

    public static bool IsRebootCode(int exitCode) => exitCode is 3010 or 1641;

    // Códigos do winget (https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md).
    public const int WingetNoApplicationsFound = unchecked((int)0x8A150014);
    public const int WingetUpdateNotApplicable = unchecked((int)0x8A15002B);
    public const int WingetPackageAlreadyInstalled = unchecked((int)0x8A150061);
    public const int WingetRebootRequiredToFinish = unchecked((int)0x8A150109);
    public const int WingetRebootInitiated = unchecked((int)0x8A15010B);
    public const int WingetPackageInUse = unchecked((int)0x8A150101);

    /// <summary>ID do catálogo do winget: letras, números, ponto, hífen, sublinhado e "+" (nada que vire outro argumento).</summary>
    public static bool IsWingetId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= 128 &&
        System.Text.RegularExpressions.Regex.IsMatch(id.Trim(), @"^[A-Za-z0-9][A-Za-z0-9.\-_+]*$");

    public static bool IsWingetVersion(string? version) =>
        !string.IsNullOrWhiteSpace(version) && version.Length <= 64 &&
        System.Text.RegularExpressions.Regex.IsMatch(version.Trim(), @"^[A-Za-z0-9][A-Za-z0-9.\-_+]*$");

    /// <summary>Argumentos do winget para o passo (sem interação, escopo da máquina, aceitando os contratos).</summary>
    public static string WingetArguments(DeployAction action)
    {
        var mode = action.WingetMode ?? WingetModes.Install;
        var id = action.PackageId!.Trim();
        var common = $"--id {id} --exact --accept-source-agreements --disable-interactivity";
        var version = string.IsNullOrWhiteSpace(action.Version) || mode == WingetModes.Uninstall ? string.Empty : $" --version {action.Version.Trim()}";
        return mode switch
        {
            WingetModes.Uninstall => $"uninstall {common} --silent --force",
            WingetModes.Upgrade => $"upgrade {common}{version} --silent --accept-package-agreements --include-unknown",
            _ => $"install {common}{version} --silent --accept-package-agreements --scope machine"
        };
    }

    /// <summary>O que o código de saída do winget significa para o passo.</summary>
    public static (bool Ok, bool Reboot, string Detail) WingetResult(string? mode, int exitCode) => exitCode switch
    {
        0 => (true, false, "concluído"),
        WingetRebootRequiredToFinish or WingetRebootInitiated or 3010 or 1641 => (true, true, "concluído, pede reinício"),
        WingetPackageAlreadyInstalled when mode is null or WingetModes.Install => (true, false, "já estava instalado"),
        WingetUpdateNotApplicable when mode is WingetModes.Upgrade or WingetModes.Install or null => (true, false, "já está na versão mais nova"),
        WingetNoApplicationsFound when mode == WingetModes.Uninstall => (true, false, "não estava instalado"),
        WingetNoApplicationsFound when mode == WingetModes.Upgrade => (true, false, "não está instalado (nada a atualizar)"),
        WingetNoApplicationsFound => (false, false, "pacote não encontrado no winget (confira o ID)"),
        WingetPackageInUse => (false, false, "o programa está aberto; feche e tente de novo"),
        _ => (false, false, $"o winget terminou com código 0x{exitCode:X8}")
    };

    /// <summary>
    /// Script do PowerShell (Windows PowerShell 5) que procura e instala as atualizações pela API do Windows Update.
    /// Termina com 0 (ok), 3010 (instalou e pede reinício) ou 1 (falhou).
    /// </summary>
    public static string WindowsUpdateScript(string? categories, bool includeDrivers)
    {
        var category = categories switch
        {
            WindowsUpdateCategories.All => "all",
            WindowsUpdateCategories.Critical => "critical",
            _ => "security"
        };
        return $$"""
            $ErrorActionPreference = 'Stop'
            $categoria = '{{category}}'
            $drivers = ${{(includeDrivers ? "true" : "false")}}
            $seguranca = '0FA1201D-4330-4FA8-8AE9-B877473B6441'
            $criticas = 'E6CF1350-C01B-414D-A61F-263D14D133B4'
            $recursos = 'B54E7D24-7ADD-428F-8B75-90A396FA584F'
            try {
                $sessao = New-Object -ComObject Microsoft.Update.Session
                $sessao.ClientApplicationID = 'Monitaris'
                $busca = $sessao.CreateUpdateSearcher()
                $criterio = "IsInstalled=0 and IsHidden=0 and Type='Software'"
                if ($drivers) { $criterio = "($criterio) or (IsInstalled=0 and IsHidden=0 and Type='Driver')" }
                Write-Output 'Procurando atualizações...'
                $resultado = $busca.Search($criterio)
                $lista = New-Object -ComObject Microsoft.Update.UpdateColl
                foreach ($u in $resultado.Updates) {
                    $ids = @($u.Categories | ForEach-Object { $_.CategoryID.ToUpper() })
                    $ok = switch ($categoria) {
                        'security' { $ids -contains $seguranca }
                        'critical' { ($ids -contains $seguranca) -or ($ids -contains $criticas) }
                        default { -not ($ids -contains $recursos) }
                    }
                    if ($u.Type -eq 2) { $ok = $drivers }
                    if ($ok) {
                        if (-not $u.EulaAccepted) { $u.AcceptEula() }
                        [void]$lista.Add($u)
                        Write-Output ("  - " + $u.Title)
                    }
                }
                if ($lista.Count -eq 0) { Write-Output 'Nenhuma atualização pendente.'; exit 0 }
                Write-Output ("Baixando " + $lista.Count + " atualização(ões)...")
                $download = $sessao.CreateUpdateDownloader()
                $download.Updates = $lista
                [void]$download.Download()
                $instalar = New-Object -ComObject Microsoft.Update.UpdateColl
                foreach ($u in $lista) { if ($u.IsDownloaded) { [void]$instalar.Add($u) } }
                if ($instalar.Count -eq 0) { Write-Output 'Nenhuma atualização foi baixada.'; exit 1 }
                Write-Output ("Instalando " + $instalar.Count + " atualização(ões)...")
                $instalador = $sessao.CreateUpdateInstaller()
                $instalador.Updates = $instalar
                $r = $instalador.Install()
                $falhas = 0
                for ($i = 0; $i -lt $instalar.Count; $i++) {
                    $c = $r.GetUpdateResult($i).ResultCode
                    $txt = switch ($c) { 2 { 'ok' } 3 { 'ok com avisos' } 4 { 'falhou' } 5 { 'cancelada' } default { "código $c" } }
                    if ($c -ge 4) { $falhas++ }
                    Write-Output ("  [" + $txt + "] " + $instalar.Item($i).Title)
                }
                if ($falhas -gt 0) { Write-Output "$falhas atualização(ões) falharam."; exit 1 }
                if ($r.RebootRequired) { Write-Output 'Instalado. O Windows pede reinício.'; exit 3010 }
                Write-Output 'Instalado.'
                exit 0
            } catch {
                Write-Output ("Erro do Windows Update: " + $_.Exception.Message)
                exit 1
            }
            """;
    }

    /// <summary>Troca {pacote} pela pasta do pacote.</summary>
    public static string ExpandPath(string? value, string packageDir) =>
        (value ?? string.Empty).Replace(PackageDirToken, packageDir, StringComparison.OrdinalIgnoreCase).Trim();

    /// <summary>
    /// Compara versões como "1.10.2" e "1.9" (números por parte; texto vira comparação simples).
    /// Retorna negativo, zero ou positivo.
    /// </summary>
    public static int CompareVersions(string? left, string? right)
    {
        var a = SplitVersion(left);
        var b = SplitVersion(right);
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var x = i < a.Count ? a[i] : "0";
            var y = i < b.Count ? b[i] : "0";
            var xn = long.TryParse(x, out var xi);
            var yn = long.TryParse(y, out var yi);
            var compare = xn && yn ? xi.CompareTo(yi) : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
            if (compare != 0)
            {
                return compare;
            }
        }
        return 0;
    }

    private static List<string> SplitVersion(string? version) =>
        (version ?? string.Empty)
            .Split(['.', '-', '_', '+', ' '], StringSplitOptions.RemoveEmptyEntries)
            .ToList();

    /// <summary>Software com o nome (contém, sem diferenciar maiúsculas) e versão mínima, se informada.</summary>
    public static bool HasSoftware(IEnumerable<(string Name, string? Version)> installed, string? nameContains, string? minVersion)
    {
        if (string.IsNullOrWhiteSpace(nameContains))
        {
            return false;
        }

        return installed.Any(x =>
            x.Name.Contains(nameContains.Trim(), StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(minVersion) || CompareVersions(x.Version, minVersion.Trim()) >= 0));
    }

    /// <summary>Saída final de um comando: código de saída aceito e textos esperados.</summary>
    public static (bool Success, string? Reason) EvaluateCommand(
        int exitCode,
        string output,
        HashSet<int> successCodes,
        string? mustContain,
        string? mustNotContain)
    {
        if (!successCodes.Contains(exitCode))
        {
            return (false, $"código de saída {exitCode} (esperado: {string.Join(", ", successCodes.Order())})");
        }
        if (!string.IsNullOrWhiteSpace(mustContain) && !output.Contains(mustContain, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"a saída não contém \"{mustContain}\"");
        }
        if (!string.IsNullOrWhiteSpace(mustNotContain) && output.Contains(mustNotContain, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"a saída contém \"{mustNotContain}\"");
        }
        return (true, null);
    }

    /// <summary>"HH:mm" válido?</summary>
    public static bool TryParseTime(string? value, out TimeSpan time)
    {
        time = default;
        return !string.IsNullOrWhiteSpace(value) &&
            TimeSpan.TryParseExact(value.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out time) &&
            time < TimeSpan.FromDays(1);
    }

    /// <summary>
    /// A hora está dentro da janela? Sem janela = sempre. Janela que vira a noite (22:00–06:00) também vale.
    /// </summary>
    public static bool IsInWindow(TimeSpan timeOfDay, string? start, string? end)
    {
        if (!TryParseTime(start, out var from) || !TryParseTime(end, out var to) || from == to)
        {
            return true;
        }
        return from < to
            ? timeOfDay >= from && timeOfDay < to
            : timeOfDay >= from || timeOfDay < to;
    }

    /// <summary>Sistema em que um shell roda (scripts viram implantações com esse sistema).</summary>
    public static string PlatformForShell(ScriptingShell shell) => shell switch
    {
        ScriptingShell.WinPS or ScriptingShell.CMD => DeployPlatforms.Windows,
        ScriptingShell.Bash => DeployPlatforms.Linux,
        _ => DeployPlatforms.Any
    };

    /// <summary>Um script vira um pacote de uma ação só.</summary>
    public static DeployDefinition DefinitionForScript(ScriptingShell shell, string script, int timeoutMinutes = DeployLimits.DefaultTimeoutMinutes) => new()
    {
        Install = new DeployPhase
        {
            Actions =
            [
                new DeployAction
                {
                    Type = DeployActionTypes.Command,
                    Shell = shell,
                    Script = script,
                    TimeoutMinutes = Math.Clamp(timeoutMinutes, 1, DeployLimits.MaxTimeoutMinutes)
                }
            ]
        }
    };

    /// <summary>
    /// Arquivos que a fase usa: os escolhidos nas ações ou citados pelo nome em scripts, argumentos e caminhos.
    /// A desinstalação não baixa o instalador se não precisar dele.
    /// </summary>
    public static List<DeployPackageFile> FilesForPhase(DeployDefinition definition, DeployPhase phase)
    {
        var texts = phase.Actions
            .SelectMany(x => new[] { x.Script, x.Arguments, x.Source, x.Destination, x.Path })
            .Concat(phase.Checks.SelectMany(x => new[] { x.Script, x.Path }))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToList();

        return definition.Files
            .Where(file =>
                phase.Actions.Any(a => string.Equals(a.File, file.Name, StringComparison.OrdinalIgnoreCase)) ||
                texts.Any(t => t!.Contains(file.Name, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>Nome de arquivo do pacote aceitável (sem caminho).</summary>
    public static bool IsValidFileName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.Length <= 200 &&
        name is not "." and not ".." &&
        name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '\0']) < 0;

    public static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    /// <summary>Erros do pacote, em português, para mostrar no editor. Vazio = pronto para distribuir.</summary>
    public static List<string> Validate(string? name, string platform, DeployDefinition definition)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add("Dê um nome ao pacote.");
        }
        if (!DeployPlatforms.All.Contains(platform))
        {
            errors.Add("Escolha o sistema do pacote.");
        }
        if (definition.Files.Count > DeployLimits.MaxFiles)
        {
            errors.Add($"No máximo {DeployLimits.MaxFiles} arquivos por pacote.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in definition.Files)
        {
            if (!IsValidFileName(file.Name))
            {
                errors.Add($"Arquivo com nome inválido: \"{file.Name}\".");
            }
            else if (!names.Add(file.Name))
            {
                errors.Add($"Dois arquivos com o nome \"{file.Name}\".");
            }

            if (file.Source == DeployFileSources.Upload && (string.IsNullOrWhiteSpace(file.FileId) || !IsSha256(file.Sha256)))
            {
                errors.Add($"\"{file.Name}\": o envio do arquivo não terminou.");
            }
            if (file.Source == DeployFileSources.Url &&
                (!Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
            {
                errors.Add($"\"{file.Name}\": informe um link http(s) válido.");
            }
            if (file.Source == DeployFileSources.Url && !string.IsNullOrWhiteSpace(file.Sha256) && !IsSha256(file.Sha256))
            {
                errors.Add($"\"{file.Name}\": o SHA-256 precisa ter 64 caracteres hexadecimais.");
            }
        }

        ValidatePhase("Instalação", definition.Install, platform, names, errors);
        ValidatePhase("Desinstalação", definition.Uninstall, platform, names, errors);

        if (definition.Install.Actions.Count == 0 && definition.Uninstall.Actions.Count == 0)
        {
            errors.Add("Adicione pelo menos um passo de instalação ou de desinstalação.");
        }
        return errors;
    }

    private static void ValidatePhase(string label, DeployPhase phase, string platform, HashSet<string> fileNames, List<string> errors)
    {
        if (phase.Checks.Count > DeployLimits.MaxChecks)
        {
            errors.Add($"{label}: no máximo {DeployLimits.MaxChecks} condições.");
        }
        if (phase.Actions.Count > DeployLimits.MaxActions)
        {
            errors.Add($"{label}: no máximo {DeployLimits.MaxActions} passos.");
        }

        for (var i = 0; i < phase.Checks.Count; i++)
        {
            var check = phase.Checks[i];
            var info = DeployCheckTypes.Get(check.Type);
            var where = $"{label}, condição {i + 1}";
            if (info is null)
            {
                errors.Add($"{where}: tipo desconhecido.");
                continue;
            }
            if (info.WindowsOnly && platform != DeployPlatforms.Windows)
            {
                errors.Add($"{where}: \"{info.Label}\" só funciona em pacotes de Windows.");
            }
            if (info.UsesPath && string.IsNullOrWhiteSpace(check.Path))
            {
                errors.Add($"{where}: informe {info.PathLabel?.ToLowerInvariant() ?? "o caminho"}.");
            }
            if (info.UsesName && string.IsNullOrWhiteSpace(check.Name) && check.Type is not DeployCheckTypes.RegistryValueExists and not DeployCheckTypes.RegistryValueMissing and not DeployCheckTypes.RegistryValueEquals and not DeployCheckTypes.RegistryValueDiffers)
            {
                errors.Add($"{where}: informe {(check.Type is DeployCheckTypes.SoftwareInstalled or DeployCheckTypes.SoftwareMissing ? "o nome do programa" : "o nome")}.");
            }
            if (check.Type is DeployCheckTypes.FileSizeGreater or DeployCheckTypes.FileSizeLower or DeployCheckTypes.FreeSpaceGreater &&
                !double.TryParse(check.Value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                errors.Add($"{where}: informe o tamanho em MB.");
            }
            if (check.Type is DeployCheckTypes.FileHashEquals or DeployCheckTypes.FileHashDiffers && !IsSha256(check.Value?.Trim()))
            {
                errors.Add($"{where}: o SHA-256 precisa ter 64 caracteres hexadecimais.");
            }
            if (check.Type is DeployCheckTypes.WingetInstalled or DeployCheckTypes.WingetMissing && !IsWingetId(check.Name))
            {
                errors.Add($"{where}: informe o ID do pacote no winget (ex.: Google.Chrome).");
            }
            if (check.Type == DeployCheckTypes.Command && string.IsNullOrWhiteSpace(check.Script))
            {
                errors.Add($"{where}: escreva o script.");
            }
            if (check.Type == DeployCheckTypes.Command)
            {
                ValidateShell(where, check.Shell, platform, errors);
            }
            if (!DeployCheckFailBehaviors.All.Contains(check.OnFail))
            {
                errors.Add($"{where}: escolha o que fazer se não for atendida.");
            }
        }

        for (var i = 0; i < phase.Actions.Count; i++)
        {
            var action = phase.Actions[i];
            var info = DeployActionTypes.Get(action.Type);
            var where = $"{label}, passo {i + 1}";
            if (info is null)
            {
                errors.Add($"{where}: tipo desconhecido.");
                continue;
            }
            if (info.WindowsOnly && platform != DeployPlatforms.Windows)
            {
                errors.Add($"{where}: \"{info.Label}\" só funciona em pacotes de Windows.");
            }
            if (action.TimeoutMinutes < 1 || action.TimeoutMinutes > DeployLimits.MaxTimeoutMinutes)
            {
                errors.Add($"{where}: o tempo limite vai de 1 a {DeployLimits.MaxTimeoutMinutes} minutos.");
            }
            switch (action.Type)
            {
                case DeployActionTypes.Command:
                    if (string.IsNullOrWhiteSpace(action.Script))
                    {
                        errors.Add($"{where}: escreva o script.");
                    }
                    ValidateShell(where, action.Shell, platform, errors);
                    break;
                case DeployActionTypes.Msi:
                case DeployActionTypes.Installer:
                case DeployActionTypes.Extract:
                    if (string.IsNullOrWhiteSpace(action.File))
                    {
                        errors.Add($"{where}: escolha o arquivo do pacote.");
                    }
                    else if (!fileNames.Contains(action.File))
                    {
                        errors.Add($"{where}: o arquivo \"{action.File}\" não está no pacote.");
                    }
                    if (action.Type == DeployActionTypes.Extract && string.IsNullOrWhiteSpace(action.Destination))
                    {
                        errors.Add($"{where}: informe a pasta de destino.");
                    }
                    break;
                case DeployActionTypes.Copy:
                case DeployActionTypes.Move:
                    if (string.IsNullOrWhiteSpace(action.Source) || string.IsNullOrWhiteSpace(action.Destination))
                    {
                        errors.Add($"{where}: informe a origem e o destino.");
                    }
                    break;
                case DeployActionTypes.Delete:
                case DeployActionTypes.CreateDirectory:
                    if (string.IsNullOrWhiteSpace(action.Path))
                    {
                        errors.Add($"{where}: informe o caminho.");
                    }
                    break;
                case DeployActionTypes.Winget:
                    if (!IsWingetId(action.PackageId))
                    {
                        errors.Add($"{where}: informe o ID do pacote no winget (ex.: Google.Chrome).");
                    }
                    if (!string.IsNullOrWhiteSpace(action.Version) && !IsWingetVersion(action.Version))
                    {
                        errors.Add($"{where}: versão inválida.");
                    }
                    if (action.WingetMode is not null && !WingetModes.All.Contains(action.WingetMode))
                    {
                        errors.Add($"{where}: escolha instalar, atualizar ou desinstalar.");
                    }
                    break;
                case DeployActionTypes.WindowsUpdate:
                    if (action.UpdateCategories is not null && !WindowsUpdateCategories.Values.Contains(action.UpdateCategories))
                    {
                        errors.Add($"{where}: escolha quais atualizações.");
                    }
                    break;
                case DeployActionTypes.Registry:
                    {
                        var mode = action.RegistryMode ?? RegistryActionModes.SetValue;
                        if (!RegistryActionModes.All.Contains(mode))
                        {
                            errors.Add($"{where}: escolha o que fazer no registro.");
                        }
                        if (!Monitaris.Shared.Models.RegistryRules.TryNormalize(action.Path, out var key, out var keyError) || key.Length == 0)
                        {
                            errors.Add($"{where}: {(string.IsNullOrEmpty(keyError) ? "informe a chave (ex.: HKLM\\SOFTWARE\\Empresa)" : keyError)}");
                        }
                        else if (mode == RegistryActionModes.DeleteKey && Monitaris.Shared.Models.RegistryRules.IsProtectedKey(key))
                        {
                            errors.Add($"{where}: essa chave é essencial ao Windows e não pode ser apagada.");
                        }
                        if (mode == RegistryActionModes.SetValue &&
                            !Monitaris.Shared.Models.RegistryRules.TryParseData(action.ValueKind ?? Monitaris.Shared.Models.RegistryValueKinds.String, action.ValueData, out _, out var dataError))
                        {
                            errors.Add($"{where}: {dataError}");
                        }
                        break;
                    }
                case DeployActionTypes.Reboot:
                    if (i != phase.Actions.Count - 1)
                    {
                        errors.Add($"{where}: \"Reiniciar\" precisa ser o último passo.");
                    }
                    break;
            }
            if (action.Type is DeployActionTypes.Command or DeployActionTypes.Msi or DeployActionTypes.Installer &&
                ParseSuccessCodes(action.SuccessCodes) is null)
            {
                errors.Add($"{where}: os códigos de sucesso devem ser números separados por vírgula.");
            }
        }
    }

    private static void ValidateShell(string where, ScriptingShell shell, string platform, List<string> errors)
    {
        if (platform == DeployPlatforms.Linux && shell is ScriptingShell.WinPS or ScriptingShell.CMD)
        {
            errors.Add($"{where}: no Linux use Bash ou PowerShell Core.");
        }
        if (platform == DeployPlatforms.Windows && shell == ScriptingShell.Bash)
        {
            errors.Add($"{where}: no Windows use PowerShell ou CMD.");
        }
        if (platform == DeployPlatforms.Any && shell is ScriptingShell.WinPS or ScriptingShell.CMD or ScriptingShell.Bash)
        {
            errors.Add($"{where}: pacote para os dois sistemas só pode usar PowerShell Core.");
        }
    }
}
