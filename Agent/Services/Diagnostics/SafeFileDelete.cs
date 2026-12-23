using Microsoft.Win32.SafeHandles;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Monitaris.Agent.Services.Diagnostics;

/// <summary>
/// Apagar arquivos em pastas onde o usuário comum escreve (Temp, Lixeira, WER, spool) sendo SYSTEM.
/// Um usuário pode trocar uma pasta por um atalho de pasta (junção) apontando para o System32 e fazer o
/// agente apagar arquivos do sistema. Por isso o arquivo é aberto, o caminho real do que foi aberto é
/// conferido (tem de estar dentro da pasta esperada) e só então ele é apagado pelo próprio identificador:
/// trocar a pasta depois da conferência não muda o arquivo que será apagado.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class SafeFileDelete
{
    private const uint Delete = 0x00010000;
    private const uint FileReadAttributes = 0x0080;
    private const uint FileWriteAttributes = 0x0100;
    private const uint ShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint FlagBackupSemantics = 0x02000000;
    private const uint FlagOpenReparsePoint = 0x00200000;
    private const int FileBasicInfoClass = 0;
    private const int FileDispositionInfoClass = 4;
    private const uint AttributeReparsePoint = 0x400;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfo
    {
        [MarshalAs(UnmanagedType.U1)]
        public bool DeleteFile;
    }

    /// <summary>
    /// Caminho real da pasta (sem seguir ela própria, se for um link). Null se ela, ou uma pasta acima dela,
    /// for um link para outro lugar: nesse caso a pasta não é limpa.
    /// </summary>
    public static string? VerifiedRoot(string directory)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        using var handle = Open(full, FileReadAttributes, directory: true);
        if (handle is null || IsReparsePoint(handle))
        {
            return null;
        }
        var final = FinalPath(handle);
        return final is not null && string.Equals(final, full, StringComparison.OrdinalIgnoreCase) ? final : null;
    }

    /// <summary>Apaga o arquivo (ou a pasta vazia) se ele estiver de fato dentro de <paramref name="root"/>.</summary>
    public static bool TryDelete(string path, string root, bool directory = false)
    {
        using var handle = Open(path, Delete | FileReadAttributes | FileWriteAttributes, directory);
        if (handle is null || IsReparsePoint(handle))
        {
            return false;
        }
        var final = FinalPath(handle);
        if (final is null || !final.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Tira o "somente leitura" (senão o Windows recusa apagar).
        if (GetFileInformationByHandleEx(handle, FileBasicInfoClass, out FileBasicInfo basic, Marshal.SizeOf<FileBasicInfo>()) &&
            (basic.FileAttributes & 0x1) != 0)
        {
            var normal = new FileBasicInfo { FileAttributes = (basic.FileAttributes & ~0x1u) is 0 ? 0x80u : basic.FileAttributes & ~0x1u };
            SetFileInformationByHandle(handle, FileBasicInfoClass, ref normal, Marshal.SizeOf<FileBasicInfo>());
        }

        var disposition = new FileDispositionInfo { DeleteFile = true };
        return SetFileInformationByHandle(handle, FileDispositionInfoClass, ref disposition, Marshal.SizeOf<FileDispositionInfo>());
    }

    /// <summary>
    /// Nenhuma pasta entre <paramref name="baseDirectory"/> e <paramref name="path"/> é um link (só leitura:
    /// evita que o agente siga um link do usuário para outro lugar, inclusive um compartilhamento de rede).
    /// </summary>
    public static bool IsPlainPath(string baseDirectory, string path)
    {
        try
        {
            var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!full.StartsWith(current, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                if (!Directory.Exists(current) || File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                {
                    return false;
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static SafeFileHandle? Open(string path, uint access, bool directory)
    {
        var handle = CreateFileW(path, access, ShareAll, 0, OpenExisting,
            FlagOpenReparsePoint | (directory ? FlagBackupSemantics : 0), 0);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }
        return handle;
    }

    private static bool IsReparsePoint(SafeFileHandle handle) =>
        !GetFileInformationByHandleEx(handle, FileBasicInfoClass, out FileBasicInfo info, Marshal.SizeOf<FileBasicInfo>()) ||
        (info.FileAttributes & AttributeReparsePoint) != 0;

    private static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length)
        {
            return null;
        }
        var path = new string(buffer, 0, (int)length);
        // \\?\C:\... → C:\... (caminhos de rede, \\?\UNC\..., nunca são aceitos).
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out FileBasicInfo info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref FileBasicInfo info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref FileDispositionInfo info, int size);
}
