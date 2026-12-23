using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Monitaris.Desktop.Shared.Utilities;

/// <summary>
/// Quem está usando o computador, para o técnico ver o nome no suporte instantâneo
/// (o app roda na conta do próprio usuário). Nome completo quando o sistema informa.
/// </summary>
public static class LoggedOnUser
{
    public static (string Login, string? DisplayName) Get()
    {
        var login = Environment.UserName;
        string? displayName = null;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                displayName = GetWindowsDisplayName();
            }
            else if (OperatingSystem.IsLinux())
            {
                displayName = GetLinuxDisplayName(login);
            }
        }
        catch
        {
            // Sem nome completo: fica só o login.
        }

        displayName = displayName?.Trim();
        if (string.IsNullOrWhiteSpace(displayName) || string.Equals(displayName, login, StringComparison.OrdinalIgnoreCase))
        {
            displayName = null;
        }
        return (login, displayName);
    }

    [SupportedOSPlatform("windows")]
    private static string? GetWindowsDisplayName()
    {
        // NameDisplay = 3: nome de exibição da conta (funciona em contas de domínio e Microsoft Entra).
        var size = 256u;
        var buffer = new StringBuilder((int)size);
        return GetUserNameEx(3, buffer, ref size) ? buffer.ToString() : null;
    }

    private static string? GetLinuxDisplayName(string login)
    {
        // /etc/passwd: login:x:uid:gid:Nome Completo,sala,telefone:home:shell
        foreach (var line in File.ReadLines("/etc/passwd"))
        {
            var parts = line.Split(':');
            if (parts.Length > 4 && parts[0] == login)
            {
                return parts[4].Split(',')[0];
            }
        }
        return null;
    }

    [DllImport("secur32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserNameEx(int nameFormat, StringBuilder userName, ref uint userNameSize);
}
