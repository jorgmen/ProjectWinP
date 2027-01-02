using ImageMagick;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

/// <summary>Every extension the app offers must really open.</summary>
[Collection("NativeLibrary")]
public class SupportedFormatsTests
{
    private static ImagePipeline CreatePipeline()
        => new(new IImageDecoder[] { new WebPDecoder(), new SkiaImageDecoder(), new AvifImageDecoder() }, new FrameCache());

    public static TheoryData<string> OfferedExtensions()
    {
        var data = new TheoryData<string>();
        foreach (var extension in CreatePipeline().GetSupportedExtensions()) data.Add(extension);
        return data;
    }

    [Theory]
    [MemberData(nameof(OfferedExtensions))]
    public async Task OfferedExtension_Opens(string extension)
    {
        var format = Enum.Parse<MagickFormat>(extension[1..], ignoreCase: true);
        var path = Path.Combine(Path.GetTempPath(), $"webpviewer-format-{Guid.NewGuid():N}{extension}");
        try
        {
            using (var source = new MagickImage(MagickColors.White, 16, 12))
            {
                File.WriteAllBytes(path, source.ToByteArray(format));
            }

            var pipeline = CreatePipeline();
            var image = await pipeline.LoadAsync(path);
            var pixels = await pipeline.GetFrameAsync(image, 0);

            Assert.Equal((16, 12), (image.Width, image.Height));
            Assert.InRange(pixels[0], 250, 255);
            Assert.Equal(255, pixels[3]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(".tif")]
    [InlineData(".tiff")]
    [InlineData(".pkm")]
    [InlineData(".ktx")]
    [InlineData(".astc")]
    public void FormatsWithoutADecoder_AreNotOffered(string extension)
        => Assert.DoesNotContain(extension, CreatePipeline().GetSupportedExtensions());
}
