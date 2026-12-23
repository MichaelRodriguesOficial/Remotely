using Microsoft.AspNetCore.Identity;
using Monitaris.Shared.Models;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Monitaris.Shared.Entities;

public class MonitarisUser : IdentityUser
{
    public ICollection<Alert> Alerts { get; set; } = new List<Alert>();

    public List<DeviceGroup> DeviceGroups { get; set; } = new();
    public bool IsAdministrator { get; set; }
    public bool IsServerAdmin { get; set; }

    [JsonIgnore]
    public Organization? Organization { get; set; }

    public string OrganizationID { get; set; } = null!;

    public List<SavedScript> SavedScripts { get; set; } = new();
    public List<ScriptSchedule> ScriptSchedules { get; set; } = new();

    public string? TempPassword { get; set; }

    public MonitarisUserOptions? UserOptions { get; set; }

    // Cadastro da pessoa (aba Usuários e Minha conta). O telefone principal é o PhoneNumber do Identity.

    [StringLength(100)]
    public string? FirstName { get; set; }

    [StringLength(100)]
    public string? LastName { get; set; }

    /// <summary>Matrícula ou código do colaborador.</summary>
    [StringLength(50)]
    public string? EmployeeId { get; set; }

    [StringLength(100)]
    public string? JobTitle { get; set; }

    [StringLength(100)]
    public string? Department { get; set; }

    [StringLength(30)]
    public string? MobilePhone { get; set; }

    [StringLength(200)]
    public string? Address { get; set; }

    [StringLength(100)]
    public string? City { get; set; }

    [StringLength(60)]
    public string? State { get; set; }

    [StringLength(20)]
    public string? PostalCode { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }

    public DateTimeOffset? CreatedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>Quando a senha foi definida pela última vez (para a validade da política de senha).</summary>
    public DateTimeOffset? PasswordChangedAt { get; set; }

    /// <summary>
    /// Vê os computadores que ainda não estão em nenhum grupo (para colocá-los no grupo certo).
    /// Mantido pelo perfil de acesso (opção "Ver computadores sem grupo"); sem perfil = sim.
    /// Administradores veem tudo de qualquer forma.
    /// </summary>
    public bool SeeUngroupedDevices { get; set; } = true;

    /// <summary>"Nome Sobrenome", ou o e-mail se o nome não foi preenchido.</summary>
    [JsonIgnore]
    public string FullName
    {
        get
        {
            var name = $"{FirstName} {LastName}".Trim();
            return name.Length > 0 ? name : UserName ?? Email ?? string.Empty;
        }
    }
}
