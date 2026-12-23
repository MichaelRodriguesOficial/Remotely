using Monitaris.Server.Models;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Services;

/// <summary>Regras de aceite do usuário no controle remoto (servidor e grupos de dispositivos).</summary>
public static class RemoteControlPolicy
{
    public static IReadOnlyList<(string Value, string Label)> ConsentOptions { get; } =
    [
        (ConsentModes.AutoAccept, "Perguntar e aceitar sozinho"),
        (ConsentModes.Ask, "Sempre exigir o aceite"),
        (ConsentModes.Never, "Não perguntar")
    ];

    public static string Normalize(string? mode) => mode switch
    {
        ConsentModes.Ask or ConsentModes.Never or ConsentModes.AutoAccept => mode,
        _ => ConsentModes.AutoAccept
    };

    /// <summary>Modo do servidor (a opção antiga "Pedir consentimento" já vira "Ask" em <see cref="SettingsModel.Normalize"/>).</summary>
    public static string ServerMode(SettingsModel settings) => Normalize(settings.RemoteControlConsent);

    /// <summary>
    /// Aceite efetivo para um computador: o do grupo, se definido, senão o do servidor.
    /// AutoAcceptSeconds &gt; 0 só no modo AutoAccept.
    /// </summary>
    public static (bool RequireConsent, int AutoAcceptSeconds, string Mode) Resolve(SettingsModel settings, DeviceGroup? group)
    {
        var mode = string.IsNullOrWhiteSpace(group?.RemoteControlConsent)
            ? ServerMode(settings)
            : Normalize(group!.RemoteControlConsent);

        return mode switch
        {
            ConsentModes.Never => (false, 0, mode),
            ConsentModes.Ask => (true, 0, mode),
            _ => (true, AutoAcceptSeconds(settings, group), mode)
        };
    }

    /// <summary>Segundos do aceite automático: o do grupo, se definido, senão o do servidor.</summary>
    public static int AutoAcceptSeconds(SettingsModel settings, DeviceGroup? group) =>
        Monitaris.Shared.Models.BrandingTexts.NormalizeAutoAcceptSeconds(group?.RemoteControlConsentSeconds) ?? settings.RemoteControlConsentSeconds;

    public static string Describe(string? mode) =>
        ConsentOptions.FirstOrDefault(x => x.Value == mode).Label ?? "Padrão do servidor";

    /// <summary>Opções da tela preta para o grupo.</summary>
    public static readonly (string Value, string Label)[] PrivacyOptions =
    [
        (PrivacyScreenModes.Allow, "O técnico pode ligar"),
        (PrivacyScreenModes.Auto, "Liga ao conectar"),
        (PrivacyScreenModes.Deny, "Desativada")
    ];

    public static string NormalizePrivacy(string? value) =>
        string.Equals(value, PrivacyScreenModes.Auto, StringComparison.OrdinalIgnoreCase) ? PrivacyScreenModes.Auto :
        string.Equals(value, PrivacyScreenModes.Deny, StringComparison.OrdinalIgnoreCase) ? PrivacyScreenModes.Deny :
        PrivacyScreenModes.Allow;
}
