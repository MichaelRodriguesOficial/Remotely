using Microsoft.AspNetCore.Identity;
using Monitaris.Server.Models;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Auth;

/// <summary>
/// Política de senha configurável em Configuração do servidor › Segurança.
/// As regras de composição valem para senhas novas; bloqueio e validade valem para todos.
/// </summary>
public static class PasswordPolicy
{
    /// <summary>As regras em frases curtas, para mostrar nos formulários de senha.</summary>
    public static IReadOnlyList<string> Describe(SettingsModel settings)
    {
        var rules = new List<string> { $"Pelo menos {settings.PasswordMinLength} caracteres" };
        if (settings.PasswordRequireUppercase) rules.Add("Uma letra maiúscula (A-Z)");
        if (settings.PasswordRequireLowercase) rules.Add("Uma letra minúscula (a-z)");
        if (settings.PasswordRequireDigit) rules.Add("Um número (0-9)");
        if (settings.PasswordRequireSymbol) rules.Add("Um símbolo (ex.: ! @ # $ %)");
        if (settings.PasswordDisallowPersonalInfo) rules.Add("Sem o seu e-mail ou nome");
        return rules;
    }

    /// <summary>Confere a senha contra a política. Lista vazia = senha aceita.</summary>
    public static List<string> Validate(SettingsModel settings, string? password, MonitarisUser? user)
    {
        var errors = new List<string>();
        password ??= string.Empty;

        if (password.Length < settings.PasswordMinLength)
        {
            errors.Add($"A senha precisa ter pelo menos {settings.PasswordMinLength} caracteres.");
        }
        if (settings.PasswordRequireUppercase && !password.Any(char.IsUpper))
        {
            errors.Add("A senha precisa ter uma letra maiúscula.");
        }
        if (settings.PasswordRequireLowercase && !password.Any(char.IsLower))
        {
            errors.Add("A senha precisa ter uma letra minúscula.");
        }
        if (settings.PasswordRequireDigit && !password.Any(char.IsDigit))
        {
            errors.Add("A senha precisa ter um número.");
        }
        if (settings.PasswordRequireSymbol && password.All(char.IsLetterOrDigit))
        {
            errors.Add("A senha precisa ter um símbolo (ex.: ! @ # $ %).");
        }

        if (settings.PasswordDisallowPersonalInfo && user is not null && password.Length > 0)
        {
            var lower = password.ToLowerInvariant();
            var pieces = new List<string?>
            {
                user.Email?.Split('@')[0],
                user.UserName?.Split('@')[0],
                user.FirstName,
                user.LastName
            };
            if (pieces.Any(x => !string.IsNullOrWhiteSpace(x) && x.Trim().Length >= 3 && lower.Contains(x.Trim().ToLowerInvariant())))
            {
                errors.Add("A senha não pode conter o seu e-mail ou nome.");
            }
        }

        return errors;
    }

    /// <summary>A senha da pessoa venceu pela regra de validade?</summary>
    public static bool IsExpired(SettingsModel settings, MonitarisUser user, DateTimeOffset now) =>
        settings.PasswordMaxAgeDays > 0 &&
        !string.IsNullOrEmpty(user.PasswordHash) &&
        user.PasswordChangedAt is { } changed &&
        changed.AddDays(settings.PasswordMaxAgeDays) <= now;

    /// <summary>Leva o bloqueio por tentativas erradas para as opções do Identity (lidas a cada login).</summary>
    public static void ApplyLockout(IdentityOptions options, SettingsModel settings)
    {
        options.Lockout.AllowedForNewUsers = true;
        // Zero = não bloqueia: contas existentes continuam com o bloqueio habilitado, então o limite fica inalcançável.
        options.Lockout.MaxFailedAccessAttempts = settings.LockoutMaxFailedAttempts > 0 ? settings.LockoutMaxFailedAttempts : int.MaxValue;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(settings.LockoutMinutes);
    }
}

/// <summary>Validador de senha do Identity que usa a política configurada no servidor.</summary>
public class ConfigurablePasswordValidator(IDataService dataService) : IPasswordValidator<MonitarisUser>
{
    public async Task<IdentityResult> ValidateAsync(UserManager<MonitarisUser> manager, MonitarisUser user, string? password)
    {
        var settings = await dataService.GetSettings();
        var errors = PasswordPolicy.Validate(settings, password, user);
        return errors.Count == 0
            ? IdentityResult.Success
            : IdentityResult.Failed(errors.Select(x => new IdentityError { Code = "PasswordPolicy", Description = x }).ToArray());
    }
}

/// <summary>
/// Hasher padrão do Identity que também anota quando a senha mudou (criação, troca, redefinição),
/// para a validade da política de senha. O Identity salva o usuário logo depois.
/// </summary>
public class TrackingPasswordHasher : PasswordHasher<MonitarisUser>
{
    public TrackingPasswordHasher(Microsoft.Extensions.Options.IOptions<PasswordHasherOptions>? options = null) : base(options)
    {
    }

    public override string HashPassword(MonitarisUser user, string password)
    {
        user.PasswordChangedAt = DateTimeOffset.Now;
        return base.HashPassword(user, password);
    }
}
