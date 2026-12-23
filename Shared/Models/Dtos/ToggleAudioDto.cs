using System.Runtime.Serialization;

namespace Monitaris.Shared.Models.Dtos;

[DataContract]
public class ToggleAudioDto
{
    [DataMember(Name = "ToggleOn")]
    public bool ToggleOn { get; set; }

    /// <summary>O navegador decodifica Opus (WebCodecs AudioDecoder). Sem isso, o som vai em ADPCM.</summary>
    [DataMember(Name = "Opus")]
    public bool Opus { get; set; }
}
