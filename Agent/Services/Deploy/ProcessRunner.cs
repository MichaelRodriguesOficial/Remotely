using Monitaris.Shared.Enums;
using Monitaris.Shared.Models.Deploy;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Agent.Services.Deploy;

/// <summary>Roda scripts e instaladores dos pacotes com tempo limite, saída e código de saída.</summary>
internal static class ProcessRunner
{
    public sealed record Result(int ExitCode, string Output, bool TimedOut, string? StartError);

    /// <summary>Variáveis que os scripts da biblioteca já conheciam (DeviceId, ServerUrl).</summary>
    public static System.Collections.Concurrent.ConcurrentDictionary<string, string> Environment { get; } = new();

    public static async Task<Result> RunScript(ScriptingShell shell, string script, string workDir, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        switch (shell)
        {
            case ScriptingShell.WinPS when OperatingSystem.IsWindows():
            case ScriptingShell.PSCore:
                {
                    var file = Path.Combine(workDir, $"script-{id}.ps1");
                    var content = "$ProgressPreference = 'SilentlyContinue'\r\n" +
                        "try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }\r\n" +
                        script.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    // Com BOM: o Windows PowerShell 5 lê os acentos certo.
                    await File.WriteAllTextAsync(file, content, new UTF8Encoding(true), cancellationToken);
                    var exe = shell == ScriptingShell.PSCore ? FindPwsh() : Path.Combine(System.Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                    return await Run(exe, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\"", workDir, timeout, cancellationToken, Encoding.UTF8);
                }
            case ScriptingShell.CMD when OperatingSystem.IsWindows():
                {
                    var file = Path.Combine(workDir, $"script-{id}.cmd");
                    var content = "@echo off\r\nchcp 65001 >nul\r\n" + script.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    await File.WriteAllTextAsync(file, content, new UTF8Encoding(false), cancellationToken);
                    return await Run(Path.Combine(System.Environment.SystemDirectory, "cmd.exe"), $"/d /c \"{file}\"", workDir, timeout, cancellationToken, Encoding.UTF8);
                }
            case ScriptingShell.Bash when !OperatingSystem.IsWindows():
                {
                    var file = Path.Combine(workDir, $"script-{id}.sh");
                    await File.WriteAllTextAsync(file, script.Replace("\r\n", "\n"), new UTF8Encoding(false), cancellationToken);
                    return await Run("/bin/bash", $"\"{file}\"", workDir, timeout, cancellationToken, Encoding.UTF8);
                }
            default:
                return new Result(-1, string.Empty, false, $"{shell} não está disponível neste sistema");
        }
    }

    public static async Task<Result> Run(
        string fileName,
        string? arguments,
        string workDir,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Encoding? encoding = null)
    {
        var output = new TailBuffer(DeployLimits.MaxOutputChars * 2);
        var psi = new ProcessStartInfo(fileName, arguments ?? string.Empty)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding
        };
        psi.Environment[DeployRules.PackageDirVariable] = workDir;
        psi.Environment[DeployRules.LegacyPackageDirVariable] = workDir;
        foreach (var (key, value) in Environment)
        {
            psi.Environment[key] = value;
        }

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                output.AppendLine(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                output.AppendLine(e.Data);
            }
        };

        try
        {
            if (!process.Start())
            {
                return new Result(-1, string.Empty, false, $"não foi possível iniciar {Path.GetFileName(fileName)}");
            }
        }
        catch (Exception ex)
        {
            return new Result(-1, string.Empty, false, $"não foi possível iniciar {Path.GetFileName(fileName)}: {ex.Message}");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
            // Garante que a saída terminou de chegar.
            process.WaitForExit();
            return new Result(process.ExitCode, output.ToString(), false, null);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Já saiu.
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new Result(-1, output.ToString(), true, null);
        }
    }

    private static string FindPwsh()
    {
        if (OperatingSystem.IsWindows())
        {
            var programFiles = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
            var path = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
            return File.Exists(path) ? path : "pwsh.exe";
        }
        foreach (var path in new[] { "/usr/bin/pwsh", "/usr/local/bin/pwsh", "/opt/microsoft/powershell/7/pwsh", "/snap/bin/pwsh" })
        {
            if (File.Exists(path))
            {
                return path;
            }
        }
        return "pwsh";
    }

    /// <summary>Guarda só o fim da saída (instaladores falam muito).</summary>
    private sealed class TailBuffer(int max)
    {
        private readonly StringBuilder _builder = new();
        private bool _cut;

        public void AppendLine(string line)
        {
            lock (_builder)
            {
                _builder.AppendLine(line);
                if (_builder.Length > max)
                {
                    _builder.Remove(0, _builder.Length - max);
                    _cut = true;
                }
            }
        }

        public override string ToString()
        {
            lock (_builder)
            {
                return (_cut ? "…" : string.Empty) + _builder.ToString();
            }
        }
    }
}
