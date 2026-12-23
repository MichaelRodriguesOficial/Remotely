using Microsoft.Extensions.Logging;
using Monitaris.Desktop.Shared.Utilities;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Monitaris.Desktop.Shared.Services;

public enum AgentInstallOutcome
{
    Installed,
    Cancelled,
    Failed,
    NeedsTerminal
}

public sealed record AgentInstallResult(AgentInstallOutcome Outcome, string Message, string? Command = null);

public interface IAgentInstaller
{
    /// <summary>Dá para instalar daqui (Windows ou Linux, com servidor e organização conhecidos).</summary>
    bool CanInstall { get; }

    /// <summary>
    /// Instala o agente completo do próprio servidor do app, na organização embutida no download.
    /// Pede administrador (UAC no Windows, pkexec no Linux). O instalador é baixado já com os
    /// privilégios elevados, direto do servidor por HTTPS: nada fica num arquivo que o usuário possa trocar.
    /// </summary>
    Task<AgentInstallResult> Install(CancellationToken cancellationToken);
}

public class AgentInstaller : IAgentInstaller
{
    private readonly IAppState _appState;
    private readonly ILogger<AgentInstaller> _logger;

    public AgentInstaller(IAppState appState, ILogger<AgentInstaller> logger)
    {
        _appState = appState;
        _logger = logger;
    }

    public bool CanInstall =>
        (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) &&
        TrustedServer.IsValidServer(_appState.Host) &&
        Guid.TryParse(_appState.OrganizationId, out _);

    public async Task<AgentInstallResult> Install(CancellationToken cancellationToken)
    {
        if (!CanInstall)
        {
            return new(AgentInstallOutcome.Failed, "Baixe o app pelo painel do suporte para poder instalar.");
        }

        try
        {
            return OperatingSystem.IsWindows()
                ? await InstallWindows(cancellationToken)
                : await InstallLinux(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while installing the agent.");
            return new(AgentInstallOutcome.Failed, "Não foi possível instalar. Tente de novo ou fale com o suporte.");
        }
    }

    private string InstallerUrl(string platform) =>
        $"{_appState.Host.TrimEnd('/')}/api/ClientDownloads/{platform}/{Uri.EscapeDataString(_appState.OrganizationId)}";

    private async Task<AgentInstallResult> InstallWindows(CancellationToken cancellationToken)
    {
        // Só aspas simples precisam de escape dentro de '...' no PowerShell; a URL vem do servidor confiável.
        var url = InstallerUrl("WindowsInstaller").Replace("'", "''");
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $ProgressPreference = 'SilentlyContinue'
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            $r = Invoke-WebRequest -UseBasicParsing -Uri '{{url}}'
            $s = if ($r.Content -is [byte[]]) { [Text.Encoding]::UTF8.GetString($r.Content) } else { [string]$r.Content }
            & ([ScriptBlock]::Create($s)) -Quiet
            """;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

        var psi = new ProcessStartInfo(powershell)
        {
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand {encoded}",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new(AgentInstallOutcome.Cancelled, "A instalação foi cancelada na janela de administrador.");
        }

        if (process is null)
        {
            return new(AgentInstallOutcome.Failed, "Não foi possível iniciar o instalador.");
        }

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            await process.WaitForExitAsync(timeout.Token);
        }

        return await WaitForAgent(cancellationToken);
    }

    private async Task<AgentInstallResult> InstallLinux(CancellationToken cancellationToken)
    {
        var platform = IsArchFamily() ? "ManjaroInstaller-x64" : "UbuntuInstaller-x64";
        var url = InstallerUrl(platform);
        // A URL vai como argumento ($1), nunca colada dentro do comando; o arquivo fica numa pasta
        // temporária nova do root (mktemp -d), que nenhum outro usuário consegue trocar.
        const string bootstrap = "set -e; d=$(mktemp -d); trap 'rm -rf \"$d\"' EXIT; curl -fsSL --proto '=https,http' \"$1\" -o \"$d/install.sh\"; bash \"$d/install.sh\"";
        var terminalCommand = $"sudo bash -c '{bootstrap.Replace("'", "'\\''")}' _ '{url}'";

        if (!File.Exists("/usr/bin/pkexec") && !File.Exists("/bin/pkexec"))
        {
            return new(AgentInstallOutcome.NeedsTerminal,
                "Este Linux não tem a janela de senha de administrador (pkexec). Rode o comando abaixo num terminal:",
                terminalCommand);
        }

        var psi = new ProcessStartInfo("pkexec")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "/bin/bash", "-c", bootstrap, "_", url })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi);
        if (process is null)
        {
            return new(AgentInstallOutcome.Failed, "Não foi possível iniciar o instalador.");
        }

        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        await process.WaitForExitAsync(timeout.Token);

        // 126/127: a janela de senha foi fechada ou recusada.
        if (process.ExitCode is 126 or 127)
        {
            return new(AgentInstallOutcome.Cancelled, "A instalação foi cancelada na janela de administrador.");
        }

        _logger.LogInformation("Linux installer exited with {code}. {error}", process.ExitCode, (await error).Trim());
        _ = await output;
        return await WaitForAgent(cancellationToken);
    }

    /// <summary>O instalador termina antes do serviço subir: espera o agente estar rodando (até 1 minuto).</summary>
    private static async Task<AgentInstallResult> WaitForAgent(CancellationToken cancellationToken)
    {
        for (var i = 0; i < 120; i++)
        {
            if (TrustedServer.IsAgentRunning())
            {
                return new(AgentInstallOutcome.Installed,
                    "Pronto! Este computador agora aparece no painel do suporte, e o técnico pode ajudar mesmo sem você abrir o app.");
            }
            await Task.Delay(500, cancellationToken);
        }
        return new(AgentInstallOutcome.Failed,
            "O instalador terminou, mas o agente não apareceu neste computador. Tente de novo ou fale com o suporte.");
    }

    private static bool IsArchFamily()
    {
        try
        {
            var release = File.ReadAllText("/etc/os-release");
            return release.Contains("arch", StringComparison.OrdinalIgnoreCase) ||
                release.Contains("manjaro", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
