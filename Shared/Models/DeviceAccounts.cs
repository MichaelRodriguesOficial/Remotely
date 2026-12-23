using System;
using System.Collections.Generic;
using System.Linq;

namespace Monitaris.Shared.Models;

/// <summary>Uma conta local do computador (aba Contas).</summary>
public class DeviceLocalUser
{
    public string Name { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string? Description { get; set; }
    public string? Sid { get; set; }

    public bool Enabled { get; set; }
    public bool LockedOut { get; set; }
    public bool PasswordNeverExpires { get; set; }
    public bool CannotChangePassword { get; set; }

    /// <summary>"O usuário deve alterar a senha no próximo logon".</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>A conta aceita senha em branco.</summary>
    public bool PasswordNotRequired { get; set; }

    public bool IsAdmin { get; set; }

    /// <summary>Conta do próprio sistema (Administrador, Convidado, DefaultAccount, WDAGUtilityAccount, root...).</summary>
    public bool IsBuiltIn { get; set; }

    public List<string> Groups { get; set; } = [];
    public DateTimeOffset? LastLogon { get; set; }
    public DateTimeOffset? PasswordLastSet { get; set; }
}

/// <summary>Sessão aberta no computador (quem está usando agora).</summary>
public class DeviceUserSession
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? Domain { get; set; }

    /// <summary>"Ativa", "Desconectada"...</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>"Console", "RDP-Tcp#0", "tty1", "pts/0"...</summary>
    public string? Station { get; set; }

    public bool IsConsole { get; set; }
}

/// <summary>Perfil de usuário guardado no computador (inclui contas do domínio que já entraram).</summary>
public class DeviceUserProfile
{
    public string Sid { get; set; } = string.Empty;
    public string? Account { get; set; }
    public string? Path { get; set; }
    public DateTimeOffset? LastUsed { get; set; }
    public bool Loaded { get; set; }
}

public class DeviceAccountsInfo
{
    public List<DeviceLocalUser> Users { get; set; } = [];
    public List<DeviceUserSession> Sessions { get; set; } = [];
    public List<DeviceUserProfile> Profiles { get; set; } = [];

    /// <summary>Domínio ou grupo de trabalho do computador.</summary>
    public string? Domain { get; set; }
    public bool IsDomainJoined { get; set; }

    /// <summary>Nome do grupo de administradores no idioma do sistema (ex.: "Administradores").</summary>
    public string? AdminGroupName { get; set; }

    public string? Error { get; set; }
}

public static class AccountOperations
{
    public const string Create = "create";
    public const string Update = "update";
    public const string SetPassword = "set-password";
    public const string RemovePassword = "remove-password";
    public const string Unlock = "unlock";
    public const string Delete = "delete";
    public const string Logoff = "logoff";

    public static readonly string[] All = [Create, Update, SetPassword, RemovePassword, Unlock, Delete, Logoff];

    public static bool IsKnown(string? operation) => All.Contains(operation);
}

/// <summary>Pedido de alteração de conta. A senha nunca vai para o log.</summary>
public class DeviceAccountEdit
{
    public string Operation { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;

    public string? FullName { get; set; }
    public string? Description { get; set; }

    // Nulo = não mexe.
    public bool? Enabled { get; set; }
    public bool? PasswordNeverExpires { get; set; }
    public bool? CannotChangePassword { get; set; }
    public bool? MustChangePassword { get; set; }
    public bool? IsAdmin { get; set; }

    /// <summary>Senha nova (criar ou definir senha).</summary>
    public string? Password { get; set; }

    /// <summary>Encerrar sessão: ID da sessão.</summary>
    public int? SessionId { get; set; }

    /// <summary>Cópia sem a senha, para log e auditoria.</summary>
    public string Describe()
    {
        var parts = new List<string> { Operation, UserName };
        if (Enabled is { } enabled) parts.Add(enabled ? "ativar" : "desativar");
        if (PasswordNeverExpires is { } never) parts.Add($"senha-nunca-expira={never}");
        if (CannotChangePassword is { } cannot) parts.Add($"nao-pode-alterar={cannot}");
        if (MustChangePassword is { } must) parts.Add($"trocar-no-logon={must}");
        if (IsAdmin is { } admin) parts.Add($"admin={admin}");
        if (SessionId is { } session) parts.Add($"sessao={session}");
        if (!string.IsNullOrEmpty(Password)) parts.Add("senha=(oculta)");
        return string.Join(' ', parts);
    }
}

public static class AccountRules
{
    public const int MaxPasswordLength = 127;

    private static readonly char[] _invalidWindowsChars = ['"', '/', '\\', '[', ']', ':', ';', '|', '=', ',', '+', '*', '?', '<', '>', '@'];

    /// <summary>Regras do Windows para nome de conta local (até 20 caracteres, sem "/ \ [ ] : ; | = , + * ? &lt; &gt; @).</summary>
    public static bool IsValidWindowsName(string? name, out string error)
    {
        error = string.Empty;
        var text = name?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            error = "Digite o nome de usuário.";
            return false;
        }
        if (text.Length > 20)
        {
            error = "No Windows, o nome de usuário tem no máximo 20 caracteres.";
            return false;
        }
        if (text.IndexOfAny(_invalidWindowsChars) >= 0 || text.Any(char.IsControl) || text.All(x => x == '.' || x == ' '))
        {
            error = "O nome não pode ter \" / \\ [ ] : ; | = , + * ? < > @.";
            return false;
        }
        return true;
    }

    /// <summary>Regras do Linux (useradd): letras minúsculas, números, "-", "_" e ".", começando por letra ou "_".</summary>
    public static bool IsValidLinuxName(string? name, out string error)
    {
        error = string.Empty;
        var text = name?.Trim() ?? string.Empty;
        if (text.Length is 0 or > 32 || !System.Text.RegularExpressions.Regex.IsMatch(text, "^[a-z_][a-z0-9_.-]*$"))
        {
            error = "No Linux, use letras minúsculas, números, \"-\", \"_\" ou \".\" (até 32), começando por letra.";
            return false;
        }
        return true;
    }

    public static bool IsValidPassword(string? password, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrEmpty(password))
        {
            error = "Digite a senha.";
            return false;
        }
        if (password.Length > MaxPasswordLength)
        {
            error = $"Senha grande demais (máximo {MaxPasswordLength}).";
            return false;
        }
        if (password.Any(c => c is '\n' or '\r' or '\0'))
        {
            error = "A senha não pode ter quebra de linha.";
            return false;
        }
        return true;
    }

    /// <summary>
    /// Confere o pedido contra a situação atual: não deixa o Windows sem nenhum administrador ativo
    /// e não apaga contas do sistema. Devolve a mensagem de erro, ou null.
    /// No Linux o root sempre existe, e "trocar no logon" convive com "nunca expira".
    /// </summary>
    public static string? CheckSafety(DeviceAccountEdit edit, IReadOnlyCollection<DeviceLocalUser> users, bool isWindows = true)
    {
        var user = users.FirstOrDefault(x => string.Equals(x.Name, edit.UserName, StringComparison.OrdinalIgnoreCase));
        if (edit.Operation == AccountOperations.Create)
        {
            return user is null ? null : $"Já existe a conta \"{user.Name}\".";
        }
        if (edit.Operation == AccountOperations.Logoff)
        {
            return null;
        }
        if (user is null)
        {
            return "A conta não existe mais.";
        }

        if (edit.Operation == AccountOperations.Delete && user.IsBuiltIn)
        {
            return "Contas do sistema não podem ser excluídas. Desative-a, se quiser.";
        }

        var losesAdmin = user.IsAdmin && user.Enabled &&
            (edit.Operation == AccountOperations.Delete ||
             (edit.Operation == AccountOperations.Update && (edit.Enabled == false || edit.IsAdmin == false)));
        if (isWindows && losesAdmin && !users.Any(x => x != user && x.IsAdmin && x.Enabled))
        {
            return $"\"{user.Name}\" é o único administrador local ativo. Ative outro administrador antes.";
        }

        if (isWindows && edit.Operation == AccountOperations.Update && edit.MustChangePassword == true &&
            (edit.PasswordNeverExpires ?? user.PasswordNeverExpires))
        {
            return "\"Deve alterar a senha no próximo logon\" não combina com \"A senha nunca expira\". Desmarque uma das duas.";
        }
        if (isWindows && edit.Operation == AccountOperations.Update && edit.MustChangePassword == true &&
            (edit.CannotChangePassword ?? user.CannotChangePassword))
        {
            return "\"Deve alterar a senha no próximo logon\" não combina com \"Não pode alterar a senha\".";
        }
        return null;
    }
}
