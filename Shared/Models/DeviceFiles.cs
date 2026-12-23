using System;
using System.Collections.Generic;

namespace Monitaris.Shared.Models;

/// <summary>Um arquivo, pasta ou local (unidade, pasta de usuário) da aba Arquivos.</summary>
public class DeviceFileEntry
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }

    /// <summary>Tamanho em bytes (arquivos) ou espaço total (unidades).</summary>
    public long? Size { get; set; }

    /// <summary>Espaço livre em bytes (só unidades).</summary>
    public long? FreeSpace { get; set; }

    public DateTimeOffset? Modified { get; set; }
    public bool Hidden { get; set; }

    /// <summary>Unidade, pasta de usuário ou outro atalho mostrado em "Locais".</summary>
    public string? Kind { get; set; }
}

public class DeviceDirectoryListing
{
    /// <summary>Pasta listada (vazio = só os locais).</summary>
    public string Path { get; set; } = string.Empty;
    public string? ParentPath { get; set; }
    public List<DeviceFileEntry> Entries { get; set; } = [];

    /// <summary>Unidades e pastas de usuário, sempre enviadas para a barra "Locais".</summary>
    public List<DeviceFileEntry> Places { get; set; } = [];

    /// <summary>A pasta tem mais itens do que o limite; só os primeiros vieram.</summary>
    public bool Truncated { get; set; }
    public string? Error { get; set; }
}

/// <summary>Resultado de enviar um arquivo (ou pasta compactada) do computador para o servidor.</summary>
public class DeviceFileDownload
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? FileId { get; set; }
    public string? FileName { get; set; }
    public long Size { get; set; }
}
