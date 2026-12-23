#nullable enable

using MessagePack;
using Monitaris.Shared.Models;
using Monitaris.Shared.Primitives;
using System.Buffers.Binary;
using System.Text;

namespace Monitaris.Shared.Services;

public interface IEmbeddedServerDataProvider
{


    /// <summary>
    /// Bloco com o endereço do servidor e a organização, anexado ao final do executável
    /// do cliente. Assim o arquivo pode ter um nome simples ("Monitaris_Desktop_x64.exe").
    /// </summary>
    byte[] CreateTrailer(EmbeddedServerData serverData);

    /// <summary>
    /// Lê os dados do servidor gravados no final do executável (o nome do arquivo não conta).
    /// </summary>
    Result<EmbeddedServerData> TryGetEmbeddedData(string filePath);
}

public class EmbeddedServerDataProvider : IEmbeddedServerDataProvider
{
    public static EmbeddedServerDataProvider Instance { get; } = new();

    // Formato do final do arquivo: [dados MessagePack][tamanho int32 LE][marcador de 8 bytes].
    private static readonly byte[] _trailerMagic = Encoding.ASCII.GetBytes("RMTLYSD1");
    private const int TrailerFooterLength = 12;
    private const int MaxTrailerPayload = 16 * 1024;

    public byte[] CreateTrailer(EmbeddedServerData serverData)
    {
        var payload = MessagePackSerializer.Serialize(serverData);
        var trailer = new byte[payload.Length + TrailerFooterLength];
        payload.CopyTo(trailer, 0);
        BinaryPrimitives.WriteInt32LittleEndian(trailer.AsSpan(payload.Length, 4), payload.Length);
        _trailerMagic.CopyTo(trailer, payload.Length + 4);
        return trailer;
    }

    public Result<EmbeddedServerData> TryGetEmbeddedData(string filePath)
    {
        // Só o que o servidor gravou dentro do arquivo. O nome do arquivo não conta mais: renomear o
        // executável não pode trocar o servidor a que ele se conecta.
        return TryReadTrailer(filePath, out var trailerData)
            ? Result.Ok(trailerData)
            : Result.Fail<EmbeddedServerData>("O arquivo não tem os dados do servidor embutidos.");
    }

    private static bool TryReadTrailer(string filePath, out EmbeddedServerData data)
    {
        data = null!;

        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return false;
            }

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < TrailerFooterLength + 1)
            {
                return false;
            }

            var footer = new byte[TrailerFooterLength];
            stream.Seek(-TrailerFooterLength, SeekOrigin.End);
            stream.ReadExactly(footer);

            if (!footer.AsSpan(4).SequenceEqual(_trailerMagic))
            {
                return false;
            }

            var length = BinaryPrimitives.ReadInt32LittleEndian(footer.AsSpan(0, 4));
            if (length <= 0 || length > MaxTrailerPayload || length > stream.Length - TrailerFooterLength)
            {
                return false;
            }

            var payload = new byte[length];
            stream.Seek(-(TrailerFooterLength + length), SeekOrigin.End);
            stream.ReadExactly(payload);

            var result = MessagePackSerializer.Deserialize<EmbeddedServerData>(payload);
            if (result?.ServerUrl is null)
            {
                return false;
            }

            data = result;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
