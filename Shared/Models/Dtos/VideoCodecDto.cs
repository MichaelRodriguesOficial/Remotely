using System.Runtime.Serialization;

namespace Monitaris.Shared.Models.Dtos;

/// <summary>
/// Formato da imagem do acesso remoto (experimental).
/// Do visualizador para o computador: pede o formato (e um quadro-chave, se perdeu o fio).
/// Do computador para o visualizador: o formato em uso e, se voltou para JPEG, o motivo.
/// </summary>
[DataContract]
public class VideoCodecDto
{
    /// <summary><see cref="VideoCodecs"/>.</summary>
    [DataMember(Name = "Codec")]
    public string Codec { get; set; } = VideoCodecs.Jpeg;

    [DataMember(Name = "RequestKeyFrame")]
    public bool RequestKeyFrame { get; set; }

    /// <summary>Nome do codificador em uso (ex.: "H.264 por hardware (NVIDIA)").</summary>
    [DataMember(Name = "Encoder")]
    public string? Encoder { get; set; }

    [DataMember(Name = "Message")]
    public string? Message { get; set; }
}

public static class VideoCodecs
{
    public const string Jpeg = "jpeg";
    public const string H264 = "h264";

    /// <summary>H.265 (HEVC): metade da banda do H.264 na mesma qualidade. Só com placa de vídeo que codifica HEVC.</summary>
    public const string Hevc = "hevc";

    public static bool IsVideo(string? codec) => codec is H264 or Hevc;
}
