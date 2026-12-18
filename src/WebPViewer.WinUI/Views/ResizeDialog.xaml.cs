using Microsoft.UI.Xaml.Controls;

namespace WebPViewer.WinUI.Views;

public sealed partial class ResizeDialog : ContentDialog
{
    private double _aspectRatio;
    private bool _isUpdating;

    public int ImageWidth => (int)WidthBox.Value;
    public int ImageHeight => (int)HeightBox.Value;

    public ResizeDialog(int currentWidth, int currentHeight)
    {
        this.InitializeComponent();

        _aspectRatio = (double)currentWidth / currentHeight;
        
        _isUpdating = true;
        WidthBox.Value = currentWidth;
        HeightBox.Value = currentHeight;
        _isUpdating = false;
    }

    private void WidthBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isUpdating || !AspectLockCheckBox.IsChecked.GetValueOrDefault()) return;

        _isUpdating = true;
        HeightBox.Value = Math.Round(args.NewValue / _aspectRatio);
        _isUpdating = false;
    }

    private void HeightBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isUpdating || !AspectLockCheckBox.IsChecked.GetValueOrDefault()) return;

        _isUpdating = true;
        WidthBox.Value = Math.Round(args.NewValue * _aspectRatio);
        _isUpdating = false;
    }
}
