using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Controls.Shapes;
using Avalonia.Styling;

namespace GS.Mounts.Desktop;

// The title bar of a window of the pages, drawn by the window so that it can carry a pattern in the page's colours;
// Windows still draws its own icon, title and buttons over it. Dragging it moves the window and a double-click
// maximises it; right-click offers to reload the page. Used by the main window and each pop-out.
internal sealed class TitleStrip : Panel
{
    private readonly Rectangle _pattern = new() { IsHitTestVisible = false };

    public TitleStrip()
    {
        Height = 32;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));

        var reload = new MenuItem { Header = "Reload page    F5" };
        reload.Click += (_, _) => ReloadRequested?.Invoke();
        var drag = new Panel { Background = Brushes.Transparent, ContextMenu = new ContextMenu { Items = { reload } } };
        drag.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed || TopLevel.GetTopLevel(this) is not Window window) return;
            if (e.ClickCount == 2)
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                window.BeginMoveDrag(e);
        };

        var icon = new Image
        {
            Width = 14, Height = 14, Margin = new Thickness(2, 0, 0, 0), IsHitTestVisible = false,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://GS.Mounts.Desktop/greenswamp.ico")))
        };
        Children.Add(drag);
        Children.Add(_pattern);
        Children.Add(icon);
        Paint(0xFFFFFF, 0x1E1E1E);
    }

    /// <summary>The person asked to reload the page.</summary>
    public event Action? ReloadRequested;

    /// <summary>Paints the bar in a background colour with a fine diagonal pattern in a text colour, both 0xRRGGBB.</summary>
    public void Paint(int text, int background)
    {
        var ink = new SolidColorBrush(Of(text));
        Background = new SolidColorBrush(Of(background));
        var stripe = new GeometryDrawing { Pen = new Pen(ink, 1), Geometry = Geometry.Parse("M-1,9 L9,-1 M-1,1 L1,-1 M7,9 L9,7") };
        _pattern.Fill = new DrawingBrush(stripe)
        {
            TileMode = TileMode.Tile,
            DestinationRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
            Opacity = 0.18
        };
    }

    /// <summary>
    /// The window's own title text and buttons are drawn in the light or dark theme's colour; this is the one that
    /// shows on a bar of this background.
    /// </summary>
    public static ThemeVariant VariantFor(int background)
    {
        var luminance = (0.2126 * ((background >> 16) & 255) + 0.7152 * ((background >> 8) & 255) + 0.0722 * (background & 255)) / 255;
        return luminance < 0.5 ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    private static Color Of(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
