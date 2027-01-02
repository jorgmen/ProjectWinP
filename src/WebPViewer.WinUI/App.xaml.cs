using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using WebPViewer.Core.Services;
using WebPViewer.Shared.Abstractions;
using WebPViewer.Shared.DependencyInjection;
using WebPViewer.WinUI.Platform;
using WebPViewer.WinUI.Views;

namespace WebPViewer.WinUI;

/// <summary>
/// Application entry point for the WinUI 3 host.
/// Configures DI container and handles activation (including file association).
/// </summary>
public partial class App : Application
{
    private MainWindow? _mainWindow;

    /// <summary>
    /// Gets the DI service provider for the application.
    /// </summary>
    public IServiceProvider Services { get; private set; } = null!;

    /// <summary>
    /// Gets the current App instance.
    /// </summary>
    public static new App Current => (App)Application.Current;

    /// <summary>
    /// Gets the main application window.
    /// Used by platform services (e.g., file pickers) that require a window handle.
    /// </summary>
    public Window? MainWindow => _mainWindow;

    public App()
    {
        try
        {
            // Program.Main before InitializeComWrappers
            System.Console.WriteLine($"Process Is64Bit: {System.Environment.Is64BitProcess}");
            this.InitializeComponent();
        }
        catch (Exception ex)
        {
            // Log full exception and inner exceptions to help diagnose WinRT/COM errors during XAML initialization
            Debug.WriteLine("Exception in App.InitializeComponent(): " + ex.GetType().FullName + " - " + ex.Message);
            Debug.WriteLine(ex.StackTrace);
            var inner = ex.InnerException;
            while (inner != null)
            {
                Debug.WriteLine("Inner: " + inner.GetType().FullName + " - " + inner.Message);
                Debug.WriteLine(inner.StackTrace);
                inner = inner.InnerException;
            }

            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Configure DI
        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        // Create and activate main window
        _mainWindow = new MainWindow();
        _mainWindow.Activate();

        // Handle file activation via command-line args ("Open with" shell integration)
        HandleFileActivation();
    }

    /// <summary>
    /// Checks command-line arguments for a supported image file path and opens it.
    /// Handles the "Open with" shell verb for every format the decoders support.
    /// </summary>
    private void HandleFileActivation()
    {
        var cmdArgs = Environment.GetCommandLineArgs();
        // Args[0] is the executable path; args[1..] are actual arguments
        if (cmdArgs.Length > 1)
        {
            var filePath = cmdArgs[1];
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            var supported = Services.GetRequiredService<IImagePipeline>().GetSupportedExtensions();
            if (File.Exists(filePath) && supported.Contains(ext))
            {
                // A relative path has no folder to browse
                _ = _mainWindow!.OpenFromArgsAsync(Path.GetFullPath(filePath));
            }
        }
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

        // Register WinUI-specific platform services
        services.AddSingleton<IFileDialogService, WinUIFileDialogService>();
        services.AddSingleton<INavigationService, WinUINavigationService>();
    }
}
