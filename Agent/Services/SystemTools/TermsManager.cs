using Microsoft.Win32;
using Remotely.Shared.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text.Json;

namespace Remotely.Agent.Services.SystemTools;

/// <summary>
/// Termo de uso na tela de entrada do Windows (o mesmo "aviso legal" da política de grupo).
/// O Windows só deixa entrar depois de clicar em OK, então cada sessão nova depois de aplicar conta como aceite.
/// </summary>
public static class TermsManager
{
    private const string NoticeKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    private static readonly object _lock = new();

    private static string StateFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Remotely", "terms.json");

    public static DeviceCommandResult Apply(TermsNotice notice)
    {
        if (!OperatingSystem.IsWindows())
        {
            return DeviceCommandResult.Fail("O termo na tela de entrada só existe no Windows.");
        }
        return ApplyWindows(notice);
    }

    [SupportedOSPlatform("windows")]
    private static DeviceCommandResult ApplyWindows(TermsNotice notice)
    {
        lock (_lock)
        {
            try
            {
                var caption = notice.Enabled ? notice.Title.Trim() : null;
                var text = notice.Enabled ? TermsRules.NormalizeText(notice.Text) : null;

                // Modo perdido ligado: a mensagem dele continua na tela; o termo volta quando sair.
                var lostMode = LocationManager.ReplaceSavedNotice(caption, text);
                if (!lostMode)
                {
                    using var key = Registry.LocalMachine.CreateSubKey(NoticeKey, true);
                    if (notice.Enabled)
                    {
                        key.SetValue("legalnoticecaption", caption!, RegistryValueKind.String);
                        key.SetValue("legalnoticetext", text!, RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue("legalnoticecaption", false);
                        key.DeleteValue("legalnoticetext", false);
                    }
                }

                var state = Load();
                var versionChanged = state.Version != notice.Version || state.Enabled != notice.Enabled;
                state.Version = notice.Version;
                state.Enabled = notice.Enabled;
                if (versionChanged)
                {
                    state.AppliedAt = DateTimeOffset.Now;
                    // Quem já está dentro não viu esta versão: só sessões novas contam.
                    state.Known = CurrentSessions();
                    state.Pending.RemoveAll(x => x.Version != notice.Version);
                }
                Save(state);

                if (!notice.Enabled)
                {
                    return DeviceCommandResult.Ok("Termo retirado da tela de entrada.");
                }
                return DeviceCommandResult.Ok(lostMode
                    ? "Termo guardado: aparece na tela de entrada quando o modo perdido for desligado."
                    : "Termo aplicado: aparece na próxima entrada de cada usuário.");
            }
            catch (Exception ex)
            {
                return DeviceCommandResult.Fail("Não foi possível aplicar o termo: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// Confere as sessões abertas e devolve as entradas (novas e ainda não confirmadas) para enviar ao servidor.
    /// </summary>
    public static List<TermsLogon> CollectLogons()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }
        lock (_lock)
        {
            try
            {
                var state = Load();
                if (!state.Enabled || state.Version <= 0)
                {
                    return [];
                }
                var added = TermsRules.NewSessions(state.Known, CurrentSessions());
                foreach (var key in added)
                {
                    state.Pending.Add(new TermsLogon
                    {
                        UserName = TermsRules.UserFromKey(key),
                        Version = state.Version,
                        SeenAt = DateTimeOffset.Now
                    });
                }
                Save(state);
                return state.Pending.ToList();
            }
            catch
            {
                return [];
            }
        }
    }

    /// <summary>O servidor guardou: tira da fila.</summary>
    public static void Confirm(IReadOnlyCollection<TermsLogon> sent)
    {
        lock (_lock)
        {
            var state = Load();
            state.Pending.RemoveAll(x => sent.Any(s => s.UserName == x.UserName && s.Version == x.Version && s.SeenAt == x.SeenAt));
            Save(state);
        }
    }

    private static List<string> CurrentSessions()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }
        return AccountManagerWin.GetSessions()
            .Select(x => TermsRules.SessionKey(x.Id, x.Domain, x.UserName))
            .ToList();
    }

    private static TermsAgentState Load()
    {
        try
        {
            if (File.Exists(StateFile))
            {
                return JsonSerializer.Deserialize<TermsAgentState>(File.ReadAllText(StateFile)) ?? new();
            }
        }
        catch
        {
            // Arquivo corrompido: recomeça.
        }
        return new();
    }

    private static void Save(TermsAgentState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
        // Fila limitada: o servidor fora do ar por muito tempo não enche o disco.
        if (state.Pending.Count > 200)
        {
            state.Pending.RemoveRange(0, state.Pending.Count - 200);
        }
        File.WriteAllText(StateFile, JsonSerializer.Serialize(state));
    }
}
