using Moq;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

public class FormatConverterTests
{
    private readonly Mock<IImageDecoder> _mockDecoder;
    private readonly FormatConverter _converter;

    public FormatConverterTests()
    {
        _mockDecoder = new Mock<IImageDecoder>();
        _mockDecoder.Setup(d => d.SupportedExtensions).Returns(new[] { ".tmp", ".webp" });
        _converter = new FormatConverter(new IImageDecoder[] { _mockDecoder.Object });
    }

    [Theory]
    [InlineData(ImageFormat.Bmp)]
    [InlineData(ImageFormat.Gif)]
    [InlineData(ImageFormat.Tiff)]
    public async Task ConvertAsync_ThrowsArgumentException_WhenTargetFormatIsNotSupported(ImageFormat format)
    {
        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _converter.ConvertAsync("dummy.webp", "dummy_out", format));
    }

    [Fact]
    public async Task ConvertAsync_WritesValidFile_WhenFormatIsPng()
    {
        // Arrange
        var tempInput = Path.GetTempFileName();
        var tempOutput = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(tempInput, new byte[] { 0, 1, 2, 3 });
            _mockDecoder.Setup(d => d.LoadMetadata(It.IsAny<string>()))
                .Returns(new WebPImage { FilePath = tempInput, Width = 1, Height = 1, FrameCount = 1 });
            _mockDecoder.Setup(d => d.DecodeFrame(It.IsAny<string>(), 0))
                .Returns(new byte[] { 255, 0, 0, 255 }); // BGRA for Blue

            // Act
            await _converter.ConvertAsync(tempInput, tempOutput, ImageFormat.Png);

            // Assert
            Assert.True(File.Exists(tempOutput));
            var outputInfo = new FileInfo(tempOutput);
            Assert.True(outputInfo.Length > 0);
        }
        finally
        {
            if (File.Exists(tempInput)) File.Delete(tempInput);
            if (File.Exists(tempOutput)) File.Delete(tempOutput);
        }
    }
}
