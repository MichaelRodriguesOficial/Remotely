using Monitaris.Desktop.Shared.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IO;
using Monitaris.Shared.Primitives;
using SkiaSharp;

namespace Monitaris.Desktop.Shared.Services;

public interface IImageHelper
{
    SKBitmap CropBitmap(SKBitmap bitmap, SKRect cropArea);
    byte[] EncodeBitmap(SKBitmap bitmap, SKEncodedImageFormat format, int quality);
    SKRect GetDiffArea(SKBitmap currentFrame, SKBitmap? previousFrame, bool forceFullscreen = false);
}

public class ImageHelper : IImageHelper
{
    private static readonly RecyclableMemoryStreamManager _recycleManager = new();
    private readonly ILogger<ImageHelper> _logger;

    public ImageHelper(ILogger<ImageHelper> logger)
    {
        _logger = logger;
    }

    public byte[] EncodeBitmap(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var ms = _recycleManager.GetStream();
        bitmap.Encode(ms, format, quality);
        return ms.ToArray();
    }

    public SKBitmap CropBitmap(SKBitmap bitmap, SKRect cropArea)
    {
        var cropped = new SKBitmap((int)cropArea.Width, (int)cropArea.Height);
        using var canvas = new SKCanvas(cropped);
        canvas.DrawBitmap(
            bitmap,
            cropArea,
            new SKRect(0, 0, cropArea.Width, cropArea.Height));
        return cropped;
    }

    public SKRect GetDiffArea(SKBitmap currentFrame, SKBitmap? previousFrame, bool forceFullscreen = false)
    {
        try
        {
            if (currentFrame is null)
            {
                return SKRect.Empty;
            }

            if (previousFrame is null || forceFullscreen)
            {
                return currentFrame.ToRectangle();
            }

            if (currentFrame.Height != previousFrame.Height ||
                currentFrame.Width != previousFrame.Width ||
                currentFrame.BytesPerPixel != previousFrame.BytesPerPixel)
            {
                return SKRect.Empty;
            }

            var width = currentFrame.Width;
            var height = currentFrame.Height;
            int left = int.MaxValue;
            int top = int.MaxValue;
            int right = int.MinValue;
            int bottom = int.MinValue;

            var bytesPerPixel = currentFrame.BytesPerPixel;
            var totalSize = currentFrame.ByteCount;

            unsafe
            {
                byte* scan1 = (byte*)currentFrame.GetPixels().ToPointer();
                byte* scan2 = (byte*)previousFrame.GetPixels().ToPointer();

                for (var row = 0; row < height; row++)
                {
                    for (var column = 0; column < width; column++)
                    {
                        var index = (row * width * bytesPerPixel) + (column * bytesPerPixel);

                        byte* data1 = scan1 + index;
                        byte* data2 = scan2 + index;

                        if (data1[0] != data2[0] ||
                            data1[1] != data2[1] ||
                            data1[2] != data2[2])
                        {

                            if (row < top)
                            {
                                top = row;
                            }
                            if (row > bottom)
                            {
                                bottom = row;
                            }
                            if (column < left)
                            {
                                left = column;
                            }
                            if (column > right)
                            {
                                right = column;
                            }
                        }

                    }
                }

                // Check for valid bounding box.
                if (left <= right && top <= bottom)
                {
                    left = Math.Max(left - 2, 0);
                    top = Math.Max(top - 2, 0);
                    right = Math.Min(right + 2, width);
                    bottom = Math.Min(bottom + 2, height);
                    return new SKRect(left, top, right, bottom);
                }

                return SKRect.Empty;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while getting area diff.");
            return SKRect.Empty;
        }
    }
}
