using Material.Icons;
using Material.Icons.WinUI3;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WebPViewer.WinUI.Converters;

/// <summary>
/// A <see cref="PathIcon"/> subclass that accepts a <see cref="MaterialIconKind"/>
/// and renders the corresponding Material Design SVG path as an <c>IconElement</c>.
/// <para>
/// <b>Task 5.1 — Icon system convention</b>: All <c>AppBarButton.Icon</c> slots use
/// <c>MaterialPathIcon</c> so the icon is a proper <c>IconElement</c> that WinUI
/// styling can size/colour automatically. <c>MaterialIcon</c> (which extends <c>Control</c>)
/// cannot be placed inside the <c>Icon</c> property.
/// </para>
/// </summary>
public sealed partial class MaterialPathIcon : PathIcon
{
    public static readonly DependencyProperty KindProperty =
        DependencyProperty.Register(
            nameof(Kind),
            typeof(MaterialIconKind),
            typeof(MaterialPathIcon),
            new PropertyMetadata(MaterialIconKind.Help, OnKindChanged));

    public MaterialIconKind Kind
    {
        get => (MaterialIconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public MaterialPathIcon()
    {
        EnsureParser();
        UpdateGeometry();
    }

    /// <summary>
    /// Factory method for code-behind use: creates a <see cref="MaterialPathIcon"/>
    /// with the specified icon kind in one call (for assigning to <c>AppBarButton.Icon</c>).
    /// </summary>
    public static MaterialPathIcon Create(MaterialIconKind kind)
        => new() { Kind = kind };

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((MaterialPathIcon)d).UpdateGeometry();

    private void UpdateGeometry()
    {
        EnsureParser();
        Data = MaterialIconDataProvider.Get<Geometry>(Kind);
    }

    private static bool _parserReady;

    private static void EnsureParser()
    {
        if (_parserReady) return;
        MaterialIconDataProvider.InitializeGeometryParser(MaterialIconParser.Parse);
        _parserReady = true;
    }
}
