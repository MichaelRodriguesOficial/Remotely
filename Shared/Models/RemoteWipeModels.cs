using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Monitaris.Shared.Models;

/// <summary>O que apagar.</summary>
public static class WipeModes
{
    /// <summary>Apaga pastas (arquivos dos usuários, dados de navegadores e/ou pastas escolhidas).</summary>
    public const string Folders = "folders";

    /// <summary>Restaura o Windows de fábrica (apaga tudo, inclusive programas e contas).</summary>
    public const string FactoryReset = "factory-reset";

    public static string Label(string? mode) => mode switch
    {
        Folders => "Apagar pastas",
        FactoryReset => "Restaurar de fábrica",
        _ => mode ?? string.Empty
    };
}

public static class WipeStatuses
{
    /// <summary>Esperando o computador ficar online.</summary>
    public const string Pending = "pending";
    public const string Sent = "sent";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Canceled = "canceled";

    public static string Label(string? status) => status switch
    {
        Pending => "Aguardando ficar online",
        Sent => "Enviado",
        Done => "Concluído",
        Failed => "Falhou",
        Canceled => "Cancelado",
        _ => status ?? string.Empty
    };

    public static bool IsOpen(string? status) => status is Pending or Sent;
}

/// <summary>Pedido enviado ao agente.</summary>
public class RemoteWipeRequest
{
    public string RequestId { get; set; } = string.Empty;
    public string Mode { get; set; } = WipeModes.Folders;

    /// <summary>Área de trabalho, Documentos, Downloads, Imagens, Vídeos e Músicas de todos os perfis.</summary>
    public bool UserFiles { get; set; }

    /// <summary>Perfis do Chrome, Edge e Firefox (senhas salvas, cookies, histórico).</summary>
    public bool BrowserData { get; set; }

    /// <summary>Pastas a mais, caminho completo.</summary>
    public List<string> Paths { get; set; } = [];

    /// <summary>Restaurar de fábrica "protegido": não dá para interromper desligando (mas pode deixar o PC sem iniciar se falhar).</summary>
    public bool Protected { get; set; }
}

public class RemoteWipeResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int FilesDeleted { get; set; }
    public int FoldersDeleted { get; set; }
    public int Errors { get; set; }
    public List<string> Details { get; set; } = [];
}

public static class WipeRules
{
    public const int MaxPaths = 20;

    /// <summary>Nomes das pastas pessoais apagadas em cada perfil (Windows e Linux, em inglês e português).</summary>
    public static readonly string[] UserFolderNames =
    [
        "Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music",
        "Área de Trabalho", "Documentos", "Imagens", "Vídeos", "Músicas"
    ];

    /// <summary>Perfis do Windows que não são de pessoas.</summary>
    public static readonly string[] SkippedProfiles = ["Public", "Default", "Default User", "All Users", "defaultuser0", "WDAGUtilityAccount"];

    private static readonly string[] _blockedWindows =
    [
        @"C:\", @"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData", @"C:\Users",
        @"C:\Boot", @"C:\Recovery", @"C:\System Volume Information", @"C:\$Recycle.Bin"
    ];

    private static readonly string[] _blockedLinux =
    [
        "/", "/bin", "/boot", "/dev", "/etc", "/home", "/lib", "/lib32", "/lib64", "/opt", "/proc", "/root",
        "/run", "/sbin", "/snap", "/srv", "/sys", "/usr", "/var", "/tmp"
    ];

    /// <summary>Confere o pedido antes de enviar. Devolve a primeira mensagem de erro, ou null.</summary>
    public static string? Validate(RemoteWipeRequest request, bool isWindows)
    {
        if (request.Mode == WipeModes.FactoryReset)
        {
            return isWindows ? null : "Restaurar de fábrica só existe no Windows.";
        }
        if (request.Mode != WipeModes.Folders)
        {
            return "Escolha o que apagar.";
        }
        var paths = request.Paths.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (!request.UserFiles && !request.BrowserData && paths.Count == 0)
        {
            return "Marque o que apagar ou digite ao menos uma pasta.";
        }
        if (paths.Count > MaxPaths)
        {
            return $"No máximo {MaxPaths} pastas por pedido.";
        }
        foreach (var path in paths)
        {
            if (PathError(path, isWindows) is { } error)
            {
                return error;
            }
        }
        return null;
    }

    /// <summary>Caminho absoluto e que não seja do sistema. Null = pode apagar.</summary>
    public static string? PathError(string path, bool isWindows)
    {
        var trimmed = path.Trim();
        if (trimmed.Contains("..") || trimmed.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0)
        {
            return $"Caminho inválido: {trimmed}";
        }
        if (isWindows)
        {
            if (trimmed.Length < 4 || !char.IsLetter(trimmed[0]) || trimmed[1] != ':' || trimmed[2] is not ('\\' or '/'))
            {
                return $"Use o caminho completo (ex.: D:\\Empresa): {trimmed}";
            }
            var normalized = trimmed.Replace('/', '\\').TrimEnd('\\');
            if (normalized.Length <= 2 || _blockedWindows.Any(x => string.Equals(x.TrimEnd('\\'), normalized, StringComparison.OrdinalIgnoreCase)) ||
                normalized.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(@"C:\Program Files", StringComparison.OrdinalIgnoreCase))
            {
                return $"Pasta do sistema não pode ser apagada: {trimmed}";
            }
            return null;
        }

        if (!trimmed.StartsWith('/'))
        {
            return $"Use o caminho completo (ex.: /srv/empresa): {trimmed}";
        }
        var linux = trimmed.TrimEnd('/');
        if (linux.Length == 0 || _blockedLinux.Contains(linux) ||
            _blockedLinux.Where(x => x != "/" && x is not "/home" and not "/srv" and not "/opt" and not "/tmp").Any(x => linux.StartsWith(x + "/")))
        {
            return $"Pasta do sistema não pode ser apagada: {trimmed}";
        }
        return null;
    }

    /// <summary>Texto da confirmação: o que vai acontecer, em linguagem simples.</summary>
    public static string Describe(RemoteWipeRequest request)
    {
        if (request.Mode == WipeModes.FactoryReset)
        {
            return "Restaurar o Windows de fábrica: apaga tudo (arquivos, programas e contas) e o computador volta como novo." +
                   (request.Protected ? " Modo protegido: continua mesmo se desligarem no meio." : "");
        }
        var parts = new List<string>();
        if (request.UserFiles)
        {
            parts.Add("arquivos dos usuários (Área de Trabalho, Documentos, Downloads, Imagens, Vídeos e Músicas)");
        }
        if (request.BrowserData)
        {
            parts.Add("dados dos navegadores (senhas salvas, cookies e histórico do Chrome, Edge e Firefox)");
        }
        var paths = request.Paths.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (paths.Count > 0)
        {
            parts.Add(paths.Count == 1 ? $"a pasta {paths[0]}" : $"{paths.Count} pastas ({string.Join(", ", paths.Take(3))}{(paths.Count > 3 ? "..." : "")})");
        }
        return "Apagar " + string.Join("; ", parts) + ".";
    }

    public static List<string> SplitPaths(string? text) =>
        (text ?? string.Empty)
            .Split(['\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
