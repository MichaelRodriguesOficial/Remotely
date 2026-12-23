using Monitaris.Shared.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>Apagar dados à distância: pastas (arquivos dos usuários, navegadores, pastas escolhidas) ou restaurar de fábrica.</summary>
public static class WipeManager
{
    public static async Task<RemoteWipeResult> Run(RemoteWipeRequest request)
    {
        var isWindows = OperatingSystem.IsWindows();
        if (WipeRules.Validate(request, isWindows) is { } error)
        {
            return new RemoteWipeResult { Message = error };
        }
        if (request.Mode == WipeModes.FactoryReset)
        {
            if (OperatingSystem.IsWindows())
            {
                return await FactoryResetWindows(request.Protected);
            }
            return new RemoteWipeResult { Message = "Restaurar de fábrica só existe no Windows." };
        }
        return await Task.Run(() => WipeFolders(request));
    }

    private static RemoteWipeResult WipeFolders(RemoteWipeRequest request)
    {
        var result = new RemoteWipeResult();
        var targets = new List<string>();

        if (request.UserFiles)
        {
            foreach (var profile in Profiles())
            {
                targets.AddRange(WipeRules.UserFolderNames.Select(name => Path.Combine(profile, name)).Where(Directory.Exists));
            }
        }
        if (request.BrowserData)
        {
            StopBrowsers();
            foreach (var profile in Profiles())
            {
                targets.AddRange(BrowserFolders(profile).Where(Directory.Exists));
            }
        }
        foreach (var path in request.Paths.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            var full = Path.GetFullPath(path.Trim());
            if (File.Exists(full))
            {
                DeleteFile(full, result);
            }
            else if (Directory.Exists(full))
            {
                targets.Add(full);
            }
            else
            {
                result.Details.Add($"{full}: não existe");
            }
        }

        foreach (var target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var before = (result.FilesDeleted, result.Errors);
            EmptyDirectory(new DirectoryInfo(target), result);
            result.Details.Add($"{target}: {result.FilesDeleted - before.FilesDeleted} arquivo(s) apagado(s)" +
                (result.Errors > before.Errors ? $", {result.Errors - before.Errors} com erro" : ""));
        }

        result.Success = result.Errors == 0;
        result.Message = result.Errors == 0
            ? $"{result.FilesDeleted} arquivo(s) e {result.FoldersDeleted} pasta(s) apagados."
            : $"{result.FilesDeleted} arquivo(s) apagados; {result.Errors} não puderam ser apagados (em uso ou sem permissão).";
        if (result.Details.Count > 60)
        {
            result.Details = result.Details.Take(60).Append($"... e mais {result.Details.Count - 60} linha(s)").ToList();
        }
        return result;
    }

    /// <summary>Pastas de perfil das pessoas (C:\Users\* ou /home/*).</summary>
    private static IEnumerable<string> Profiles()
    {
        var root = OperatingSystem.IsWindows()
            ? Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "Users")
            : "/home";
        if (!Directory.Exists(root))
        {
            return [];
        }
        return new DirectoryInfo(root).EnumerateDirectories()
            .Where(x => !x.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Where(x => !WipeRules.SkippedProfiles.Contains(x.Name, StringComparer.OrdinalIgnoreCase))
            .Select(x => x.FullName)
            .ToList();
    }

    private static IEnumerable<string> BrowserFolders(string profile)
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(profile, @"AppData\Local\Google\Chrome\User Data");
            yield return Path.Combine(profile, @"AppData\Local\Microsoft\Edge\User Data");
            yield return Path.Combine(profile, @"AppData\Roaming\Mozilla\Firefox\Profiles");
            yield return Path.Combine(profile, @"AppData\Local\Mozilla\Firefox\Profiles");
        }
        else
        {
            yield return Path.Combine(profile, ".config/google-chrome");
            yield return Path.Combine(profile, ".config/chromium");
            yield return Path.Combine(profile, ".config/microsoft-edge");
            yield return Path.Combine(profile, ".mozilla/firefox");
        }
    }

    private static void StopBrowsers()
    {
        foreach (var name in new[] { "chrome", "msedge", "firefox", "chromium", "microsoft-edge" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
                catch
                {
                    // Já fechou ou sem permissão: o arquivo em uso aparece como erro.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
    }

    /// <summary>Apaga o conteúdo da pasta. Atalhos de pasta (junções e links) são removidos sem entrar neles.</summary>
    private static void EmptyDirectory(DirectoryInfo directory, RemoteWipeResult result)
    {
        IEnumerable<FileSystemInfo> entries;
        try
        {
            entries = directory.EnumerateFileSystemInfos().ToList();
        }
        catch (Exception ex)
        {
            result.Errors++;
            result.Details.Add($"{directory.FullName}: {ex.Message}");
            return;
        }

        foreach (var entry in entries)
        {
            if (entry is DirectoryInfo sub)
            {
                if (sub.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    // Junção ou link: apaga só o atalho, nunca o destino.
                    TryDelete(() => sub.Delete(false), sub.FullName, result, isFolder: true);
                    continue;
                }
                EmptyDirectory(sub, result);
                TryDelete(() => sub.Delete(false), sub.FullName, result, isFolder: true);
            }
            else
            {
                DeleteFile(entry.FullName, result);
            }
        }
    }

    private static void DeleteFile(string path, RemoteWipeResult result)
    {
        TryDelete(() =>
        {
            var info = new FileInfo(path);
            if (info.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                info.Attributes &= ~FileAttributes.ReadOnly;
            }
            info.Delete();
        }, path, result, isFolder: false);
    }

    private static void TryDelete(Action delete, string path, RemoteWipeResult result, bool isFolder)
    {
        try
        {
            delete();
            if (isFolder)
            {
                result.FoldersDeleted++;
            }
            else
            {
                result.FilesDeleted++;
            }
        }
        catch (Exception ex)
        {
            result.Errors++;
            if (result.Details.Count < 200)
            {
                result.Details.Add($"{path}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Restaurar de fábrica pelo MDM do próprio Windows (classe MDM_RemoteWipe, o mesmo do Intune).
    /// Precisa rodar como SYSTEM (o serviço do agente roda).
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static async Task<RemoteWipeResult> FactoryResetWindows(bool protectedWipe)
    {
        var method = protectedWipe ? "doWipeProtectedMethod" : "doWipeMethod";
        var script =
            "$ErrorActionPreference = 'Stop'\n" +
            "$ns = 'root\\cimv2\\mdm\\dmmap'\n" +
            "$session = New-CimSession\n" +
            "$params = New-Object Microsoft.Management.Infrastructure.CimMethodParametersCollection\n" +
            "$params.Add([Microsoft.Management.Infrastructure.CimMethodParameter]::Create('param', '', 'String', 'In'))\n" +
            "$instance = Get-CimInstance -Namespace $ns -ClassName 'MDM_RemoteWipe' -Filter \"ParentID='./Vendor/MSFT' and InstanceID='RemoteWipe'\"\n" +
            $"$session.InvokeMethod($ns, $instance, '{method}', $params) | Out-Null\n" +
            "Write-Output 'OK'";

        var info = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-ExecutionPolicy");
        info.ArgumentList.Add("Bypass");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add(script);

        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return new RemoteWipeResult { Message = "Não foi possível abrir o PowerShell." };
            }
            var output = await process.StandardOutput.ReadToEndAsync();
            var errors = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode == 0 && output.Contains("OK"))
            {
                return new RemoteWipeResult
                {
                    Success = true,
                    Message = "Restauração de fábrica iniciada. O computador reinicia em instantes e o agente sai do ar."
                };
            }
            return new RemoteWipeResult
            {
                Message = "O Windows recusou a restauração de fábrica: " +
                          (string.IsNullOrWhiteSpace(errors) ? output.Trim() : errors.Trim()).Split('\n').FirstOrDefault()
            };
        }
        catch (Exception ex)
        {
            return new RemoteWipeResult { Message = "Falha ao pedir a restauração de fábrica: " + ex.Message };
        }
    }
}
