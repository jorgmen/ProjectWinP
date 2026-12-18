using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WebPViewer.Shared.ViewModels;

/// <summary>
/// ViewModel for slideshow mode.
/// Manages auto-advancing through images in a directory.
/// </summary>
public partial class SlideshowViewModel : ObservableObject
{
    [ObservableProperty]
    private int _interval = 5; // seconds

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string? _currentFile;

    [ObservableProperty]
    private int _currentIndex;

    [ObservableProperty]
    private IReadOnlyList<string> _files = Array.Empty<string>();

    [RelayCommand]
    private void Start()
    {
        if (Files.Count == 0) return;
        IsRunning = true;
    }

    [RelayCommand]
    private void Stop()
    {
        IsRunning = false;
    }

    [RelayCommand]
    private void Next()
    {
        if (Files.Count == 0) return;
        CurrentIndex = (CurrentIndex + 1) % Files.Count;
        CurrentFile = Files[CurrentIndex];
    }

    [RelayCommand]
    private void Prev()
    {
        if (Files.Count == 0) return;
        CurrentIndex = (CurrentIndex - 1 + Files.Count) % Files.Count;
        CurrentFile = Files[CurrentIndex];
    }
}
