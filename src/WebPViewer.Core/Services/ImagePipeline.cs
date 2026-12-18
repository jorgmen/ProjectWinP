using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;

namespace WebPViewer.Core.Services;

/// <summary>
/// Default implementation of <see cref="IImagePipeline"/>.
/// Routes file loading to the appropriate decoder:
/// <list type="bullet">
///   <item><description>WebP files → <see cref="IWebPDecoder"/> (native libwebp path)</description></item>
///   <item><description>PNG / JPEG / GIF / BMP / … → <see cref="SkiaImageDecoder"/></description></item>
/// </list>
/// Frames are cached via <see cref="FrameCache"/>.
/// </summary>
public class ImagePipeline : IImagePipeline
{
    private readonly IEnumerable<IImageDecoder> _decoders;
    private readonly FrameCache _frameCache;

    public ImagePipeline(IEnumerable<IImageDecoder> decoders, FrameCache frameCache)
    {
        _decoders = decoders ?? throw new ArgumentNullException(nameof(decoders));
        _frameCache = frameCache ?? throw new ArgumentNullException(nameof(frameCache));
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetSupportedExtensions()
    {
        var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var decoder in _decoders)
        {
            exts.UnionWith(decoder.SupportedExtensions);
        }
        return exts.OrderBy(e => e).ToList();
    }

    /// <inheritdoc />
    public async Task<WebPImage> LoadAsync(string filePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            var ext = Path.GetExtension(filePath).ToLowerInvariant();

            var decoder = _decoders.FirstOrDefault(d => 
                d.SupportedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) 
                ?? throw new NotSupportedException($"No decoder found for extension {ext}");

            return decoder.LoadMetadata(filePath);
        }, ct);
    }

    /// <inheritdoc />
    public async Task<byte[]> GetFrameAsync(WebPImage image, int frameIndex, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frameIndex, image.FrameCount);

        var cacheKey = $"{image.FilePath}:{frameIndex}";

        if (_frameCache.TryGet(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            byte[] frameData;
            var ext = Path.GetExtension(image.FilePath).ToLowerInvariant();
            
            var decoder = _decoders.FirstOrDefault(d => 
                d.SupportedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) 
                ?? throw new NotSupportedException($"No decoder found for extension {ext}");

            frameData = decoder.DecodeFrame(image.FilePath, frameIndex);

            _frameCache.Set(cacheKey, frameData);
            return frameData;
        }, ct);
    }

    /// <inheritdoc />
    public Task<IAnimationSession> OpenAnimationAsync(WebPImage image, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(image);

        var ext = Path.GetExtension(image.FilePath);
        var decoder = _decoders.FirstOrDefault(d =>
            d.SupportedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase));

        if (decoder is not IAnimatedImageDecoder animated)
        {
            throw new NotSupportedException($"No animation decoder found for extension {ext}");
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return animated.OpenAnimation(image.FilePath);
        }, ct);
    }
}
