using Microsoft.Win32;
using Remotely.Shared.Models;
using System.Text.Json;

namespace Remotely.Desktop.Shared.Utilities;

/// <summary>De onde veio o servidor em que o app confia.</summary>
public enum TrustedServerSource
{
    /// <summary>Cópia instalada pelo agente: vale a configuração do agente (só administrador altera).</summary>
    InstalledAgent,

    /// <summary>App baixado do painel: vale o servidor embutido no arquivo na hora do download.</summary>
    Embedded,

    /// <summary>Só em compilação de desenvolvimento: --host da linha de comando.</summary>
    Development
}

public sealed record TrustedServerInfo(string Host, string OrganizationId, TrustedServerSource Source);

/// <summary>
/// O servidor do app de suporte nunca vem do usuário (sem botão "Trocar servidor", sem janela pedindo
/// endereço e sem --host). Um atalho falso com --host poderia ligar a tela do usuário ao servidor de outra
/// pessoa, com cara de suporte da empresa. Regra:
/// 1. Rodando de dentro da pasta do agente instalado: o servidor e a organização do agente
///    (ConnectionInfo.json, numa pasta que só administrador ou root altera).
/// 2. Senão, o servidor embutido no próprio arquivo quando ele foi baixado do painel.
/// 3. Senão, nenhum: o app avisa que precisa ser baixado do painel.
/// </summary>
public static class TrustedServer
{
    public const string WindowsServiceName = "Remotely_Service";

    /// <summary>Pasta do agente instalado neste computador.</summary>
    public static string AgentDirectory
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                    using var key = hklm.OpenSubKey(@"SOFTWARE\Remotely");
                    if (key?.GetValue("InstallPath") is string path && Path.IsPathFullyQualified(path))
                    {
                        return Path.TrimEndingDirectorySeparator(path);
                    }
                }
                catch
                {
                    // Sem acesso ao registro: usa o padrão.
                }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Remotely");
            }
            return "/usr/local/bin/Remotely";
        }
    }

    /// <summary>O agente está instalado (existe a configuração dele).</summary>
    public static bool IsAgentInstalled() => File.Exists(Path.Combine(AgentDirectory, "ConnectionInfo.json"));

    /// <summary>Este executável é a cópia que o agente instalou (dentro da pasta do agente).</summary>
    public static bool IsRunningFromAgent(string processPath)
    {
        try
        {
            var full = Path.GetFullPath(processPath);
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AgentDirectory)) + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return full.StartsWith(root, comparison);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Servidor e organização do agente instalado.</summary>
    public static TrustedServerInfo? FromInstalledAgent()
    {
        try
        {
            var path = Path.Combine(AgentDirectory, "ConnectionInfo.json");
            if (!File.Exists(path))
            {
                return null;
            }
            var info = JsonSerializer.Deserialize<ConnectionInfo>(File.ReadAllText(path));
            return info?.Host is { } host && IsValidServer(host)
                ? new TrustedServerInfo(host.TrimEnd('/'), info.OrganizationID ?? string.Empty, TrustedServerSource.InstalledAgent)
                : null;
        }
        catch
        {
            return null;
        }
    }

    public static TrustedServerInfo? Resolve(string processPath, EmbeddedServerData? embedded, string? developmentHost, bool isDevelopment)
    {
        if (IsRunningFromAgent(processPath))
        {
            return FromInstalledAgent();
        }

        if (embedded is not null && IsValidServer(embedded.ServerUrl.AbsoluteUri))
        {
            return new TrustedServerInfo(embedded.ServerUrl.AbsoluteUri.TrimEnd('/'), embedded.OrganizationId, TrustedServerSource.Embedded);
        }

        if (isDevelopment && !string.IsNullOrWhiteSpace(developmentHost) && IsValidServer(developmentHost))
        {
            return new TrustedServerInfo(developmentHost.TrimEnd('/'), string.Empty, TrustedServerSource.Development);
        }

        return null;
    }

    public static bool IsValidServer(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        !string.IsNullOrWhiteSpace(uri.Host);
}
