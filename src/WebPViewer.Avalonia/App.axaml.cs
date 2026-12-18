using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using WebPViewer.Avalonia.Views;
using WebPViewer.Shared.Abstractions;
using WebPViewer.Shared.DependencyInjection;
using WebPViewer.Avalonia.Platform;

namespace WebPViewer.Avalonia;

/// <summary>
/// Avalonia application entry point (Phase 2).
/// Mirrors the DI setup from the WinUI host.
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// Gets the DI service provider for the application.
    /// </summary>
    public IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Configure DI
        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        var settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WebPViewer",
            "settings.json");

        // Register Core and Shared services
        services.AddWebPViewerCore(settingsPath);
        services.AddWebPViewerShared();

        // Register Avalonia-specific platform services
        services.AddSingleton<IFileDialogService, AvaloniaFileDialogService>();
        services.AddSingleton<INavigationService, AvaloniaNavigationService>();
    }
}
