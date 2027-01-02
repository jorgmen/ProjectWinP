using Microsoft.Extensions.DependencyInjection;
using Moq;
using WebPViewer.Core.Services;
using WebPViewer.Shared.Abstractions;
using WebPViewer.Shared.DependencyInjection;
using WebPViewer.Shared.ViewModels;
using Xunit;

namespace WebPViewer.Shared.Tests;

/// <summary>The formats offered by the app come from the registered decoders.</summary>
public class SupportedFormatsTests
{
    [Fact]
    public async Task OpenDialog_OffersEveryFormatOfTheRegisteredDecoders()
    {
        IReadOnlyList<string>? filters = null;
        var dialog = new Mock<IFileDialogService>();
        dialog.Setup(d => d.OpenFileAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback<IReadOnlyList<string>>(f => filters = f)
            .ReturnsAsync((string?)null);

        using var services = new ServiceCollection()
            .AddWebPViewerCore(Path.Combine(Path.GetTempPath(), "webpviewer-unused-settings.json"))
            .BuildServiceProvider();
        var viewModel = new ImageViewerViewModel(services.GetRequiredService<IImagePipeline>(), dialog.Object);

        await viewModel.OpenFileCommand.ExecuteAsync(null);

        string[] expected = ["*.avif", "*.bmp", "*.gif", "*.ico", "*.jpeg", "*.jpg", "*.png", "*.wbmp", "*.webp"];
        Assert.Equal(expected, filters);
    }
}
