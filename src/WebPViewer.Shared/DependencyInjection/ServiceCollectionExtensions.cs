using Microsoft.Extensions.DependencyInjection;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Services;
using WebPViewer.Core.Settings;
using WebPViewer.Shared.ViewModels;

namespace WebPViewer.Shared.DependencyInjection;

/// <summary>
/// Extension methods for registering WebPViewer services in the DI container.
/// Used by both WinUI and Avalonia application hosts.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all Core layer services (decoding, pipeline, conversion, settings).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="settingsFilePath">Path to the JSON settings file.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddWebPViewerCore(this IServiceCollection services, string settingsFilePath)
    {
        // Decoding — WebP (native) + Skia (PNG / JPEG / GIF / BMP / …) + Magick.NET (AVIF)
        // Register WebPDecoder as a concrete singleton and expose both interfaces
        services.AddSingleton<WebPDecoder>();
        services.AddSingleton<IWebPDecoder>(sp => sp.GetRequiredService<WebPDecoder>());
        services.AddSingleton<IImageDecoder>(sp => sp.GetRequiredService<WebPDecoder>());
        // Keep other decoder(s)
        services.AddSingleton<IImageDecoder, SkiaImageDecoder>();
        services.AddSingleton<IImageDecoder, AvifImageDecoder>();
        services.AddSingleton<FrameCache>();

        // Services
        services.AddSingleton<IImagePipeline, ImagePipeline>();
        services.AddSingleton<IFormatConverter, FormatConverter>();

        // Settings
        services.AddSingleton<ISettingsStore>(sp => new JsonSettingsStore(settingsFilePath));

        return services;
    }

    /// <summary>
    /// Registers all Shared layer services (ViewModels).
    /// Platform-specific services (IFileDialogService, INavigationService)
    /// must be registered separately by each UI host.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddWebPViewerShared(this IServiceCollection services)
    {
        // ViewModels — transient so each view gets a fresh instance
        services.AddTransient<ImageViewerViewModel>();
        services.AddTransient<SlideshowViewModel>();
        services.AddTransient<ExportViewModel>();

        return services;
    }
}
