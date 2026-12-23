using Monitaris.Shared.Models;
using Monitaris.Shared.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>Aba Contas: Windows (contas locais) e Linux (usuários do sistema).</summary>
public static class AccountManager
{
    public static DeviceAccountsInfo GetInfo()
    {
        if (OperatingSystem.IsWindows())
        {
            return AccountManagerWin.GetInfo();
        }
        if (OperatingSystem.IsLinux())
        {
            return GetLinuxInfo();
        }
        return new DeviceAccountsInfo { Error = "A aba Contas funciona em Windows e Linux." };
    }

    public static DeviceCommandResult Edit(DeviceAccountEdit edit)
    {
        if (!AccountOperations.IsKnown(edit.Operation))
        {
            return DeviceCommandResult.Fail("Operação desconhecida.");
        }
        if (OperatingSystem.IsWindows())
        {
            return AccountManagerWin.Edit(edit);
        }
        if (OperatingSystem.IsLinux())
        {
            return EditLinux(edit);
        }
        return DeviceCommandResult.Fail("A aba Contas funciona em Windows e Linux.");
    }

    // ---------- Linux ----------

    private static DeviceAccountsInfo GetLinuxInfo()
    {
        var info = new DeviceAccountsInfo { AdminGroupName = "sudo" };
        try
        {
            var shadow = File.Exists("/etc/shadow") ? TryRead("/etc/shadow") : null;
            var (uidMin, uidMax) = LinuxAccountParser.ReadUidRange(TryRead("/etc/login.defs"));
            info.Users = LinuxAccountParser.Parse(File.ReadAllText("/etc/passwd"), File.ReadAllText("/etc/group"), shadow, uidMin, uidMax);
            info.AdminGroupName = File.ReadAllText("/etc/group").Split('\n').Any(x => x.StartsWith("sudo:")) ? "sudo" : "wheel";
            if (shadow is null)
            {
                info.Error = "Sem acesso ao /etc/shadow: a situação das senhas pode estar incompleta.";
            }
        }
        catch (Exception ex)
        {
            info.Error = "Não foi possível ler os usuários: " + ex.Message;
        }

        var sessions = Run("loginctl", ["list-sessions", "--no-legend", "--no-pager"]);
        if (sessions.ExitCode == 0)
        {
            info.Sessions = LinuxAccountParser.ParseLoginctl(sessions.Output);
        }
        return info;
    }

    private static DeviceCommandResult EditLinux(DeviceAccountEdit edit)
    {
        if (edit.Operation == AccountOperations.Logoff)
        {
            if (edit.SessionId is not { } sessionId || sessionId <= 0)
            {
                return DeviceCommandResult.Fail("Sessão inválida.");
            }
            var result = Run("loginctl", ["terminate-session", sessionId.ToString()]);
            return result.ExitCode == 0 ? DeviceCommandResult.Ok("Sessão encerrada.") : Fail("loginctl", result);
        }

        if (!AccountRules.IsValidLinuxName(edit.UserName, out var nameError))
        {
            return DeviceCommandResult.Fail(nameError);
        }
        var name = edit.UserName.Trim();
        var info = GetLinuxInfo();
        if (AccountRules.CheckSafety(edit, info.Users, isWindows: false) is { } safety)
        {
            return DeviceCommandResult.Fail(safety);
        }
        var adminGroup = info.AdminGroupName ?? "sudo";

        switch (edit.Operation)
        {
            case AccountOperations.Create:
                {
                    if (!AccountRules.IsValidPassword(edit.Password, out var passwordError))
                    {
                        return DeviceCommandResult.Fail(passwordError);
                    }
                    var args = new List<string> { "-m", "-s", "/bin/bash" };
                    if (!string.IsNullOrWhiteSpace(edit.FullName))
                    {
                        args.AddRange(["-c", Gecos(edit.FullName)]);
                    }
                    if (edit.IsAdmin == true)
                    {
                        args.AddRange(["-G", adminGroup]);
                    }
                    args.Add(name);
                    var created = Run("useradd", args);
                    if (created.ExitCode != 0)
                    {
                        return Fail("useradd", created);
                    }
                    var password = SetLinuxPassword(name, edit.Password!);
                    if (!password.Success)
                    {
                        return password;
                    }
                    if (edit.MustChangePassword == true)
                    {
                        Run("chage", ["-d", "0", name]);
                    }
                    if (edit.Enabled == false)
                    {
                        Run("usermod", ["-L", "-e", "1", name]);
                    }
                    return DeviceCommandResult.Ok($"Usuário \"{name}\" criado.");
                }

            case AccountOperations.Update:
                {
                    var steps = new List<(string File, List<string> Args)>();
                    if (edit.FullName is not null)
                    {
                        steps.Add(("usermod", new List<string> { "-c", Gecos(edit.FullName), name }));
                    }
                    if (edit.Enabled is { } enabled)
                    {
                        steps.Add(("usermod", enabled
                            ? new List<string> { "-U", "-e", "", name }
                            : new List<string> { "-L", "-e", "1", name }));
                    }
                    if (edit.PasswordNeverExpires is { } never)
                    {
                        steps.Add(("chage", new List<string> { "-M", never ? "-1" : "90", name }));
                    }
                    if (edit.MustChangePassword == true)
                    {
                        steps.Add(("chage", new List<string> { "-d", "0", name }));
                    }
                    else if (edit.MustChangePassword == false)
                    {
                        steps.Add(("chage", new List<string> { "-d", ((long)(DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).TotalDays).ToString(), name }));
                    }
                    if (edit.IsAdmin is { } admin)
                    {
                        steps.Add(admin
                            ? ("usermod", new List<string> { "-aG", adminGroup, name })
                            : ("gpasswd", new List<string> { "-d", name, adminGroup }));
                    }
                    foreach (var (file, args) in steps)
                    {
                        var result = Run(file, args);
                        if (result.ExitCode != 0 && !(file == "gpasswd" && result.Output.Contains("not a member", StringComparison.OrdinalIgnoreCase)))
                        {
                            return Fail(file, result);
                        }
                    }
                    return DeviceCommandResult.Ok($"\"{name}\" atualizado.");
                }

            case AccountOperations.SetPassword:
                {
                    if (!AccountRules.IsValidPassword(edit.Password, out var passwordError))
                    {
                        return DeviceCommandResult.Fail(passwordError);
                    }
                    var result = SetLinuxPassword(name, edit.Password!);
                    if (result.Success && edit.MustChangePassword == true)
                    {
                        Run("chage", ["-d", "0", name]);
                    }
                    return result;
                }

            case AccountOperations.RemovePassword:
                {
                    var result = Run("passwd", ["-d", name]);
                    return result.ExitCode == 0
                        ? DeviceCommandResult.Ok($"\"{name}\" agora entra sem senha. Isso deixa o computador menos seguro.")
                        : Fail("passwd", result);
                }

            case AccountOperations.Unlock:
                {
                    Run("faillock", ["--user", name, "--reset"]);
                    var result = Run("usermod", ["-U", name]);
                    return result.ExitCode == 0 ? DeviceCommandResult.Ok($"\"{name}\" desbloqueado.") : Fail("usermod", result);
                }

            case AccountOperations.Delete:
                {
                    var result = Run("userdel", [name]);
                    return result.ExitCode == 0
                        ? DeviceCommandResult.Ok($"Usuário \"{name}\" excluído. A pasta pessoal continua no disco.")
                        : Fail("userdel", result);
                }

            default:
                return DeviceCommandResult.Fail("Operação desconhecida.");
        }
    }

    private static DeviceCommandResult SetLinuxPassword(string name, string password)
    {
        // chpasswd lê "usuario:senha" da entrada padrão: a senha não aparece na lista de processos.
        var result = Run("chpasswd", [], $"{name}:{password}\n");
        return result.ExitCode == 0
            ? DeviceCommandResult.Ok($"Senha de \"{name}\" definida.")
            : Fail("chpasswd", result);
    }

    private static string Gecos(string text) => new(text.Trim().Where(c => c is not (':' or ',' or '\n' or '\r')).Take(100).ToArray());

    private static string? TryRead(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch
        {
            return null;
        }
    }

    private static DeviceCommandResult Fail(string tool, (int ExitCode, string Output) result) =>
        DeviceCommandResult.Fail($"{tool} falhou (código {result.ExitCode}): {result.Output.Trim()}".TrimEnd(':', ' '));

    private static (int ExitCode, string Output) Run(string file, IEnumerable<string> args, string? input = null)
    {
        try
        {
            var info = new ProcessStartInfo(file)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = input is not null,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
            {
                info.ArgumentList.Add(arg);
            }
            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, $"não foi possível iniciar {file}");
            }
            if (input is not null)
            {
                process.StandardInput.Write(input);
                process.StandardInput.Close();
            }
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                try { process.Kill(true); } catch { }
                return (-1, $"{file} não respondeu");
            }
            return (process.ExitCode, (stdout.Result + "\n" + stderr.Result).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
