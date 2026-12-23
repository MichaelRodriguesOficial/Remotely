using Monitaris.Shared.Entities;
using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Models;

/// <summary>
/// Cadastro editável de um usuário (aba Usuários e Minha conta). Usado nos formulários
/// para não expor a entidade do Identity inteira.
/// </summary>
public class UserProfileModel
{
    // Vazio é aceito (o [Phone] recusava campo em branco vindo do formulário).
    private const string PhonePattern = @"^[0-9+()\-\s.]{6,30}$";

    [Display(Name = "Nome")]
    [StringLength(100, ErrorMessage = "Use no máximo {1} caracteres no nome.")]
    public string? FirstName { get; set; }

    [Display(Name = "Sobrenome")]
    [StringLength(100, ErrorMessage = "Use no máximo {1} caracteres no sobrenome.")]
    public string? LastName { get; set; }

    [Display(Name = "Matrícula")]
    [StringLength(50, ErrorMessage = "Use no máximo {1} caracteres na matrícula.")]
    public string? EmployeeId { get; set; }

    [Display(Name = "Cargo")]
    [StringLength(100, ErrorMessage = "Use no máximo {1} caracteres no cargo.")]
    public string? JobTitle { get; set; }

    [Display(Name = "Departamento")]
    [StringLength(100, ErrorMessage = "Use no máximo {1} caracteres no departamento.")]
    public string? Department { get; set; }

    [Display(Name = "Telefone")]
    [RegularExpression(PhonePattern, ErrorMessage = "Telefone inválido: use só números, espaços, parênteses, + e -.")]
    [StringLength(30, ErrorMessage = "Use no máximo {1} caracteres no telefone.")]
    public string? PhoneNumber { get; set; }

    [Display(Name = "Celular")]
    [RegularExpression(PhonePattern, ErrorMessage = "Celular inválido: use só números, espaços, parênteses, + e -.")]
    [StringLength(30, ErrorMessage = "Use no máximo {1} caracteres no celular.")]
    public string? MobilePhone { get; set; }

    [Display(Name = "Endereço")]
    [StringLength(200, ErrorMessage = "Use no máximo {1} caracteres no endereço.")]
    public string? Address { get; set; }

    [Display(Name = "Cidade")]
    [StringLength(100, ErrorMessage = "Use no máximo {1} caracteres na cidade.")]
    public string? City { get; set; }

    [Display(Name = "Estado")]
    [StringLength(60, ErrorMessage = "Use no máximo {1} caracteres no estado.")]
    public string? State { get; set; }

    [Display(Name = "CEP")]
    [StringLength(20, ErrorMessage = "Use no máximo {1} caracteres no CEP.")]
    public string? PostalCode { get; set; }

    [Display(Name = "Observações")]
    [StringLength(1000, ErrorMessage = "Use no máximo {1} caracteres nas observações.")]
    public string? Notes { get; set; }

    public static UserProfileModel From(MonitarisUser user) => new()
    {
        FirstName = user.FirstName,
        LastName = user.LastName,
        EmployeeId = user.EmployeeId,
        JobTitle = user.JobTitle,
        Department = user.Department,
        PhoneNumber = user.PhoneNumber,
        MobilePhone = user.MobilePhone,
        Address = user.Address,
        City = user.City,
        State = user.State,
        PostalCode = user.PostalCode,
        Notes = user.Notes
    };

    /// <summary>
    /// Copia o cadastro para o usuário. Sem <paramref name="includeAdminFields"/>, a matrícula e as
    /// observações ficam como estão (só o administrador da organização muda).
    /// </summary>
    /// <returns>Os nomes dos campos que mudaram (para o registro de atividade).</returns>
    public List<string> ApplyTo(MonitarisUser user, bool includeAdminFields)
    {
        var changed = new List<string>();
        void Set(string label, string? current, string? value, Action<string?> setter)
        {
            var clean = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (!string.Equals(current ?? "", clean ?? "", StringComparison.Ordinal))
            {
                setter(clean);
                changed.Add(label);
            }
        }

        Set("nome", user.FirstName, FirstName, v => user.FirstName = v);
        Set("sobrenome", user.LastName, LastName, v => user.LastName = v);
        Set("cargo", user.JobTitle, JobTitle, v => user.JobTitle = v);
        Set("departamento", user.Department, Department, v => user.Department = v);
        Set("telefone", user.PhoneNumber, PhoneNumber, v => user.PhoneNumber = v);
        Set("celular", user.MobilePhone, MobilePhone, v => user.MobilePhone = v);
        Set("endereço", user.Address, Address, v => user.Address = v);
        Set("cidade", user.City, City, v => user.City = v);
        Set("estado", user.State, State, v => user.State = v);
        Set("CEP", user.PostalCode, PostalCode, v => user.PostalCode = v);
        if (includeAdminFields)
        {
            Set("matrícula", user.EmployeeId, EmployeeId, v => user.EmployeeId = v);
            Set("observações", user.Notes, Notes, v => user.Notes = v);
        }
        return changed;
    }
}
