using Moq;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;
using WebPViewer.Shared.Abstractions;
using WebPViewer.Shared.ViewModels;
using Xunit;

namespace WebPViewer.Shared.Tests;

public class ExportViewModelTests
{
    private readonly Mock<IFormatConverter> _formatConverterMock;
    private readonly Mock<IFileDialogService> _fileDialogServiceMock;
    private readonly ExportViewModel _viewModel;

    public ExportViewModelTests()
    {
        _formatConverterMock = new Mock<IFormatConverter>();
        _fileDialogServiceMock = new Mock<IFileDialogService>();
        _viewModel = new ExportViewModel(_formatConverterMock.Object, _fileDialogServiceMock.Object);
    }

    [Fact]
    public void Constructor_SetsDefaultValues()
    {
        Assert.Equal(ImageFormat.Png, _viewModel.TargetFormat);
        Assert.Equal(85, _viewModel.Quality);
        Assert.False(_viewModel.IsExporting);
        Assert.False(_viewModel.ExportComplete);
        Assert.Null(_viewModel.ErrorMessage);
    }

    [Fact]
    public void OnTargetFormatChanged_UpdatesTargetPathExtension()
    {
        _viewModel.SourcePath = @"C:\images\test.webp";
        _viewModel.TargetPath = @"C:\images\test.png";

        _viewModel.TargetFormat = ImageFormat.Jpeg;
        Assert.Equal(@"C:\images\test.jpg", _viewModel.TargetPath);

        _viewModel.TargetFormat = ImageFormat.WebP;
        Assert.Equal(@"C:\images\test.webp", _viewModel.TargetPath);

        _viewModel.TargetFormat = ImageFormat.Avif;
        Assert.Equal(@"C:\images\test.avif", _viewModel.TargetPath);

        _viewModel.TargetFormat = ImageFormat.Png;
        Assert.Equal(@"C:\images\test.png", _viewModel.TargetPath);
    }

    [Fact]
    public void OnTargetFormatChanged_ClearsTargetPath_WhenItWouldReplaceAnExistingFile()
    {
        var existing = Path.ChangeExtension(Path.GetTempFileName(), ".webp");
        File.WriteAllText(existing, "original");
        try
        {
            _viewModel.SourcePath = existing;
            _viewModel.TargetPath = Path.ChangeExtension(existing, ".png");

            _viewModel.TargetFormat = ImageFormat.WebP;

            Assert.Null(_viewModel.TargetPath);
        }
        finally
        {
            File.Delete(existing);
        }
    }

    [Fact]
    public async Task BrowseTargetAsync_UpdatesTargetPathOnSuccess()
    {
        _viewModel.SourcePath = @"C:\images\test.webp";
        _viewModel.TargetFormat = ImageFormat.Jpeg;

        _fileDialogServiceMock
            .Setup(f => f.SaveFileAsync("test.jpg", It.Is<IReadOnlyList<string>>(l => l.SequenceEqual(new[] { "*.jpg", "*.jpeg" }))))
            .ReturnsAsync(@"C:\images\custom_name.jpg");

        await _viewModel.BrowseTargetCommand.ExecuteAsync(null);

        Assert.Equal(@"C:\images\custom_name.jpg", _viewModel.TargetPath);
        _fileDialogServiceMock.VerifyAll();
    }

    [Fact]
    public async Task ExportAsync_CallsConverterWithProperParameters()
    {
        _viewModel.SourcePath = @"C:\images\test.webp";
        _viewModel.TargetPath = @"C:\images\test.jpg";
        _viewModel.TargetFormat = ImageFormat.Jpeg;
        _viewModel.Quality = 92;

        _formatConverterMock
            .Setup(f => f.ConvertAsync(@"C:\images\test.webp", @"C:\images\test.jpg", ImageFormat.Jpeg, 92, It.IsAny<EditOptions?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await _viewModel.ExportCommand.ExecuteAsync(null);

        Assert.True(_viewModel.ExportComplete);
        Assert.False(_viewModel.IsExporting);
        Assert.Null(_viewModel.ErrorMessage);
        _formatConverterMock.VerifyAll();
    }

    [Fact]
    public async Task ExportAsync_HandlesErrorsGracefully()
    {
        _viewModel.SourcePath = @"C:\images\test.webp";
        _viewModel.TargetPath = @"C:\images\test.png";
        _viewModel.TargetFormat = ImageFormat.Png;

        _formatConverterMock
            .Setup(f => f.ConvertAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ImageFormat>(), It.IsAny<int>(), It.IsAny<EditOptions?>(), It.IsAny<CancellationToken>()))
            .Throws(new Exception("Write permission denied"));

        await _viewModel.ExportCommand.ExecuteAsync(null);

        Assert.False(_viewModel.ExportComplete);
        Assert.False(_viewModel.IsExporting);
        Assert.NotNull(_viewModel.ErrorMessage);
        Assert.Contains("Write permission denied", _viewModel.ErrorMessage);
    }
}
