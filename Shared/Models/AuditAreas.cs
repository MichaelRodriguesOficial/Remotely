using System.Linq;

namespace Monitaris.Shared.Models;

/// <summary>Áreas da auditoria da organização (aba Atividade).</summary>
public static class AuditAreas
{
    public const string Organization = "organization";
    public const string Groups = "groups";
    public const string Users = "users";
    public const string Profiles = "profiles";
    public const string Invites = "invites";
    public const string Branding = "branding";
    public const string ApiKeys = "api-keys";
    public const string Server = "server";
    public const string Devices = "devices";
    public const string Tags = "tags";

    public static readonly (string Key, string Label, string Icon)[] All =
    [
        (Organization, "Organização", "fa-solid fa-building"),
        (Groups, "Grupos", "fa-solid fa-layer-group"),
        (Users, "Usuários", "fa-solid fa-users"),
        (Profiles, "Perfis de acesso", "fa-solid fa-id-badge"),
        (Invites, "Convites", "fa-solid fa-envelope-open-text"),
        (Branding, "Personalização", "fa-solid fa-palette"),
        (ApiKeys, "Chaves de API", "fa-solid fa-key"),
        (Server, "Servidor", "fa-solid fa-sliders"),
        (Devices, "Computadores", "fa-solid fa-display"),
        (Tags, "Tags", "fa-solid fa-tags")
    ];

    public static string Label(string? area) => All.FirstOrDefault(x => x.Key == area).Label ?? area ?? string.Empty;

    public static string Icon(string? area) => All.FirstOrDefault(x => x.Key == area).Icon ?? "fa-solid fa-circle";
}
