using SkiaSharp;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;

namespace WebPViewer.Core.Services;

/// <summary>
/// Default implementation of <see cref="IFormatConverter"/>.
/// Converts any supported source image to PNG, JPEG, WebP or AVIF.
/// Animated images export their first frame.
/// </summary>
public class FormatConverter : IFormatConverter
{
    private readonly IEnumerable<IImageDecoder> _decoders;

    public FormatConverter(IEnumerable<IImageDecoder> decoders)
    {
        _decoders = decoders ?? throw new ArgumentNullException(nameof(decoders));
    }

    /// <inheritdoc />
    public async Task ConvertAsync(string inputPath, string outputPath, ImageFormat format, int quality = 85, EditOptions? editOptions = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        if (format is not (ImageFormat.Png or ImageFormat.Jpeg or ImageFormat.WebP or ImageFormat.Avif))
        {
            throw new ArgumentException($"Export to {format} is not supported. Use PNG, JPEG, WebP or AVIF.", nameof(format));
        }

        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            int width, height;
            byte[] pixelData;

            var ext = Path.GetExtension(inputPath).ToLowerInvariant();
            var decoder = _decoders.FirstOrDefault(d => 
                d.SupportedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) 
                ?? throw new NotSupportedException($"No decoder found for extension {ext}");

            var metadata = decoder.LoadMetadata(inputPath);
            if (metadata.IsAnimated && string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Only the first frame is exported, so this would replace the animation. Choose another file name.");
            }

            pixelData = decoder.DecodeFrame(inputPath, 0);
            width = metadata.Width;
            height = metadata.Height;

            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);

            unsafe
            {
                fixed (byte* p = pixelData)
                {
                    using var pixmap = new SKPixmap(info, (IntPtr)p, width * 4);

                    // Each edit replaces this image and disposes the one it was made from.
                    SKImage imageToEncode = SKImage.FromPixels(pixmap);
                    try
                    {
                        // Apply edits if necessary
                        if (editOptions != null && editOptions.HasEdits)
                        {
                            var currentInfo = info;

                            // 1. Crop
                            if (editOptions.CropRect.HasValue)
                            {
                                var rect = EditGeometry.ClampCrop(editOptions.CropRect.Value, width, height);
                                var skRect = new SKRectI(rect.Left, rect.Top, rect.Right, rect.Bottom);
                                var croppedImage = imageToEncode.Subset(skRect)
                                    ?? throw new InvalidOperationException("The selected crop area could not be applied.");
                                Replace(ref imageToEncode, croppedImage);
                                currentInfo = new SKImageInfo(imageToEncode.Width, imageToEncode.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                            }

                            // 2. Resize
                            if (editOptions.ResizeWidth.HasValue || editOptions.ResizeHeight.HasValue)
                            {
                                int newWidth = editOptions.ResizeWidth ?? currentInfo.Width;
                                int newHeight = editOptions.ResizeHeight ?? currentInfo.Height;
                            
                                var targetInfo = new SKImageInfo(newWidth, newHeight, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                                using var surface = SKSurface.Create(targetInfo);
                                using var paint = new SKPaint { IsAntialias = true };
                                var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
                            
                                surface.Canvas.DrawImage(imageToEncode, new SKRect(0, 0, newWidth, newHeight), sampling, paint);
                                Replace(ref imageToEncode, surface.Snapshot());
                                currentInfo = targetInfo;
                            }

                            // 3. Rotate & Flip
                            if (editOptions.RotationDegrees != 0 || editOptions.FlipHorizontal || editOptions.FlipVertical)
                            {
                                int targetWidth = currentInfo.Width;
                                int targetHeight = currentInfo.Height;
                            
                                if (editOptions.RotationDegrees == 90 || editOptions.RotationDegrees == 270)
                                {
                                    targetWidth = currentInfo.Height;
                                    targetHeight = currentInfo.Width;
                                }

                                var targetInfo = new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                                using var surface = SKSurface.Create(targetInfo);
                                var canvas = surface.Canvas;

                                canvas.Translate(targetWidth / 2f, targetHeight / 2f);

                                if (editOptions.RotationDegrees != 0)
                                {
                                    canvas.RotateDegrees(editOptions.RotationDegrees);
                                }

                                float scaleX = editOptions.FlipHorizontal ? -1 : 1;
                                float scaleY = editOptions.FlipVertical ? -1 : 1;
                                if (scaleX != 1 || scaleY != 1)
                                {
                                    canvas.Scale(scaleX, scaleY);
                                }

                                canvas.Translate(-currentInfo.Width / 2f, -currentInfo.Height / 2f);
                            
                                canvas.DrawImage(imageToEncode, 0, 0);
                                Replace(ref imageToEncode, surface.Snapshot());
                            }
                        }

                        var encoded = Encode(imageToEncode, format, quality);
                        ct.ThrowIfCancellationRequested();
                        AtomicFile.WriteAllBytes(outputPath, encoded);
                    }
                    finally
                    {
                        imageToEncode.Dispose();
                    }
                }
            }
        }, ct);
    }

    private static byte[] Encode(SKImage image, ImageFormat format, int quality)
    {
        if (format == ImageFormat.Avif) return AvifEncoder.Encode(image, quality);

        var skFormat = format switch
        {
            ImageFormat.Png => SKEncodedImageFormat.Png,
            ImageFormat.Jpeg => SKEncodedImageFormat.Jpeg,
            ImageFormat.WebP => SKEncodedImageFormat.Webp,
            _ => throw new ArgumentException($"Unsupported format: {format}", nameof(format))
        };

        // Encode returns null when Skia cannot write the image (for example, too large for WebP).
        using var data = image.Encode(skFormat, quality)
            ?? throw new InvalidOperationException($"The image could not be saved as {format}.");
        return data.ToArray();
    }

    private static void Replace(ref SKImage current, SKImage next)
    {
        // Skia may return the same image when an edit changes nothing (a full-size crop).
        if (ReferenceEquals(current, next)) return;

        current.Dispose();
        current = next;
    }
}
