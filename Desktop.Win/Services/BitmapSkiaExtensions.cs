using SkiaSharp;
using System.Drawing;
using System.Drawing.Imaging;

namespace Monitaris.Desktop.Win.Services;

/// <summary>
/// Converte <see cref="Bitmap"/> em <see cref="SKBitmap"/>. O SkiaSharp 3 deixou de trazer
/// essa extensão no SkiaSharp.Views.Desktop.Common, então a cópia é feita aqui.
/// </summary>
internal static class BitmapSkiaExtensions
{
    public static unsafe SKBitmap ToSKBitmap(this Bitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var skBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

        var data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppPArgb);
        try
        {
            var src = (byte*)data.Scan0;
            var dst = (byte*)skBitmap.GetPixels();
            var dstStride = skBitmap.RowBytes;
            var rowBytes = width * 4;
            for (var y = 0; y < height; y++)
            {
                Buffer.MemoryCopy(src + (long)y * data.Stride, dst + (long)y * dstStride, dstStride, rowBytes);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        skBitmap.NotifyPixelsChanged();
        return skBitmap;
    }
}
