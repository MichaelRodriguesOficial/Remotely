using System;
using System.Collections.Generic;

namespace Monitaris.Shared.Utilities;

/// <summary>
/// Caminhos do computador remoto vistos no servidor: o servidor pode ser Linux e o computador Windows
/// (ou o contrário), então nada aqui usa <see cref="System.IO.Path"/>.
/// </summary>
public static class DevicePath
{
    public sealed record Segment(string Name, string Path);

    public static bool LooksLikeWindows(string? path) =>
        !string.IsNullOrEmpty(path) &&
        ((path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal));

    /// <summary>"C:\Users\ana" → C:\, Users, ana (cada um com o caminho até ele).</summary>
    public static IReadOnlyList<Segment> Breadcrumbs(string? path)
    {
        var result = new List<Segment>();
        if (string.IsNullOrWhiteSpace(path))
        {
            return result;
        }

        if (LooksLikeWindows(path))
        {
            var normalized = path.Replace('/', '\\');
            string root;
            string rest;
            if (normalized.StartsWith(@"\\", StringComparison.Ordinal))
            {
                // \\servidor\compartilhamento\...
                var parts = normalized[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    result.Add(new(normalized, normalized));
                    return result;
                }
                root = $@"\\{parts[0]}\{parts[1]}\";
                rest = string.Join('\\', parts[2..]);
                result.Add(new($@"\\{parts[0]}\{parts[1]}", root));
            }
            else
            {
                root = normalized[..2].ToUpperInvariant() + "\\";
                rest = normalized.Length > 2 ? normalized[2..] : string.Empty;
                result.Add(new(root[..2], root));
            }

            var current = root;
            foreach (var part in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                current = current.EndsWith('\\') ? current + part : current + "\\" + part;
                result.Add(new(part, current));
            }
            return result;
        }

        result.Add(new("/", "/"));
        var unixCurrent = string.Empty;
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            unixCurrent += "/" + part;
            result.Add(new(part, unixCurrent));
        }
        return result;
    }

    /// <summary>Extensão em minúsculas, sem o ponto ("" para pastas ou sem extensão).</summary>
    public static string Extension(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? name[(dot + 1)..].ToLowerInvariant() : string.Empty;
    }

    /// <summary>Ícone Font Awesome para o tipo de arquivo.</summary>
    public static string Icon(string? name, bool isDirectory)
    {
        if (isDirectory)
        {
            return "fa-solid fa-folder";
        }

        return Extension(name) switch
        {
            "txt" or "log" or "md" or "ini" or "cfg" or "conf" or "json" or "xml" or "yml" or "yaml" or "csv" => "fa-regular fa-file-lines",
            "pdf" => "fa-regular fa-file-pdf",
            "doc" or "docx" or "odt" or "rtf" => "fa-regular fa-file-word",
            "xls" or "xlsx" or "ods" => "fa-regular fa-file-excel",
            "ppt" or "pptx" or "odp" => "fa-regular fa-file-powerpoint",
            "zip" or "rar" or "7z" or "gz" or "tar" or "tgz" or "bz2" or "xz" or "cab" => "fa-regular fa-file-zipper",
            "png" or "jpg" or "jpeg" or "gif" or "bmp" or "webp" or "svg" or "ico" or "tif" or "tiff" => "fa-regular fa-file-image",
            "mp3" or "wav" or "ogg" or "flac" or "m4a" => "fa-regular fa-file-audio",
            "mp4" or "mkv" or "avi" or "mov" or "wmv" or "webm" => "fa-regular fa-file-video",
            "exe" or "msi" or "msix" or "appx" or "bat" or "cmd" or "ps1" or "sh" or "deb" or "rpm" or "appimage" => "fa-solid fa-gear",
            "cs" or "js" or "ts" or "py" or "java" or "c" or "cpp" or "h" or "html" or "css" or "sql" or "php" or "go" or "rs" => "fa-regular fa-file-code",
            _ => "fa-regular fa-file"
        };
    }
}
