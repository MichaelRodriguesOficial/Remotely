using System;
using System.Collections.Generic;

namespace Monitaris.Shared.Utilities;

/// <summary>
/// Quadros H.264 do acesso remoto. O cabeçalho é o mesmo do JPEG (28 bytes):
/// tamanho, X, Y, largura, altura e horário. X = -1 marca vídeo; Y = 1 marca quadro-chave.
/// </summary>
public static class VideoFrames
{
    public const float H264Marker = -1;

    /// <summary>Tipos de NAL do H.264 que importam aqui.</summary>
    public const int NalIdr = 5;
    public const int NalSps = 7;
    public const int NalPps = 8;

    /// <summary>Tipos das unidades NAL de um fluxo Annex B (separadas por 00 00 01 ou 00 00 00 01).</summary>
    public static List<int> NalTypes(ReadOnlySpan<byte> data)
    {
        var types = new List<int>();
        for (var i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
            {
                types.Add(data[i + 3] & 0x1F);
                i += 3;
            }
        }
        return types;
    }

    public static bool IsKeyFrame(ReadOnlySpan<byte> data) => NalTypes(data).Contains(NalIdr);

    public static bool HasParameterSets(ReadOnlySpan<byte> data)
    {
        var types = NalTypes(data);
        return types.Contains(NalSps) && types.Contains(NalPps);
    }

    /// <summary>Tipos de NAL do H.265 (HEVC): 6 bits depois do primeiro bit do cabeçalho.</summary>
    public static List<int> HevcNalTypes(ReadOnlySpan<byte> data)
    {
        var types = new List<int>();
        for (var i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
            {
                types.Add((data[i + 3] >> 1) & 0x3F);
                i += 3;
            }
        }
        return types;
    }

    /// <summary>Quadro-chave do H.265: IDR ou CRA (tipos 16 a 21, "IRAP").</summary>
    public static bool IsKeyFrame(ReadOnlySpan<byte> data, bool hevc) =>
        hevc ? HevcNalTypes(data).Any(x => x is >= 16 and <= 21) : IsKeyFrame(data);

    /// <summary>H.265 precisa de VPS (32), SPS (33) e PPS (34) no fluxo para o navegador começar.</summary>
    public static bool HasParameterSets(ReadOnlySpan<byte> data, bool hevc)
    {
        if (!hevc)
        {
            return HasParameterSets(data);
        }
        var types = HevcNalTypes(data);
        return types.Contains(32) && types.Contains(33) && types.Contains(34);
    }

    /// <summary>
    /// Taxa em bits/s para a tela: cerca de 3 bits por pixel por segundo na qualidade padrão (80),
    /// entre 1,5 e 20 Mbps.
    /// </summary>
    public static int Bitrate(int width, int height, int quality)
    {
        var factor = Math.Clamp(quality, 10, 100) / 80.0;
        var bits = width * (long)height * 3 * factor;
        return (int)Math.Clamp(bits, 1_500_000, 20_000_000);
    }

    /// <summary>Largura e altura pares (o H.264 com NV12 exige).</summary>
    public static (int Width, int Height) EvenSize(int width, int height) => (width & ~1, height & ~1);

    /// <summary>
    /// Converte BGRA (32 bits, como o SKBitmap no Windows) para NV12 (Y cheio + UV intercalado em meia resolução),
    /// BT.601 faixa limitada. <paramref name="nv12"/> precisa ter width * height * 3 / 2 bytes.
    /// </summary>
    public static void BgraToNv12(ReadOnlySpan<byte> bgra, int stride, int width, int height, Span<byte> nv12)
    {
        var ySize = width * height;
        if (nv12.Length < ySize + ySize / 2)
        {
            throw new ArgumentException("Buffer NV12 pequeno demais.", nameof(nv12));
        }

        for (var y = 0; y < height; y++)
        {
            var row = bgra.Slice(y * stride, width * 4);
            var yRow = nv12.Slice(y * width, width);
            for (var x = 0; x < width; x++)
            {
                int b = row[x * 4], g = row[x * 4 + 1], r = row[x * 4 + 2];
                yRow[x] = (byte)(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16);
            }
        }

        var uv = nv12.Slice(ySize);
        for (var y = 0; y < height; y += 2)
        {
            var row0 = bgra.Slice(y * stride);
            var row1 = bgra.Slice(Math.Min(y + 1, height - 1) * stride);
            var uvRow = uv.Slice(y / 2 * width, width);
            for (var x = 0; x < width; x += 2)
            {
                // Média dos 4 pixels do bloco 2x2.
                int b = row0[x * 4] + row0[x * 4 + 4] + row1[x * 4] + row1[x * 4 + 4];
                int g = row0[x * 4 + 1] + row0[x * 4 + 5] + row1[x * 4 + 1] + row1[x * 4 + 5];
                int r = row0[x * 4 + 2] + row0[x * 4 + 6] + row1[x * 4 + 2] + row1[x * 4 + 6];
                b >>= 2; g >>= 2; r >>= 2;
                uvRow[x] = (byte)Math.Clamp(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128, 0, 255);
                uvRow[x + 1] = (byte)Math.Clamp(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128, 0, 255);
            }
        }
    }
}
