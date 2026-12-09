using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;

namespace GS.Mounts.Desktop;

// A page of its own (charts, the 3D view, the hand control...) in a window like the main one: the same title bar,
// the page's colours, Reload on F5, and the size and place it was closed at.
internal sealed class PopOutWindow : Window
{
    private const string PlacementFile = "popout.json";

    private readonly NativeWebView _web = new();
    private readonly TitleStrip _bar = new();
    private readonly DispatcherTimer _theme = new() { Interval = TimeSpan.FromSeconds(1) };
    private (int Background, int Text)? _colours;
    private bool _following;
    private (PixelPoint Position, Size Size)? _normal;

    /// <param name="page">The page to show.</param>
    /// <param name="guard">Decides about a link: the page is passed, and an action that blocks it.</param>
    /// <param name="others">How many pop-outs are open already, so that this one is set a little apart.</param>
    public PopOutWindow(Uri page, Action<Uri?, Action> guard, int others)
    {
        Title = " GreenSwamp Mounts";
        Width = 900;
        Height = 700;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = -1;
        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { _bar, _web }
        };
        Grid.SetRow(_web, 1);

        Restore(others);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowDecorationMarginProperty && WindowDecorationMargin.Top > 0) _bar.Height = WindowDecorationMargin.Top;
        };
        PositionChanged += (_, _) => Remember();
        Resized += (_, e) => Remember(e.ClientSize);
        _bar.ReloadRequested += () => _web.Refresh();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F5 || (e.Key == Key.R && e.KeyModifiers == KeyModifiers.Control))
            {
                e.Handled = true;
                _web.Refresh();
            }
        };
        _web.EnvironmentRequested += (_, e) => MainWindow.ConfigureEnvironment(e);
        _web.NavigationStarted += (_, e) => guard(e.Request, () => e.Cancel = true);
        _web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            guard(e.Request, () => { });
        };
        Opened += (_, _) =>
        {
            KeepOnScreen();
            if (TryGetPlatformHandle() is { } handle) TitleBar.Apply(handle.Handle, 0x1E1E1E, 0xFFFFFF);
            _web.Source = page;
            _theme.Start();
        };
        _theme.Tick += async (_, _) =>
        {
            // A tick does not wait for the one before, and an exception here would end the program.
            if (_following) return;
            _following = true;
            try
            {
                await FollowThemeAsync();
            }
            catch (Exception e)
            {
                Log.Write($"Pop-out title bar colours: {e.Message}");
            }
            finally
            {
                _following = false;
            }
        };
        Closing += (_, _) =>
        {
            _theme.Stop();
            SavePlace();
        };
    }

    private async Task FollowThemeAsync()
    {
        if (TryGetPlatformHandle() is not { } handle) return;
        try
        {
            var colours = TitleBar.Parse(await _web.InvokeScript(TitleBar.ReadScript));
            if (colours is null || _colours == colours) return;
            _colours = colours;
            TitleBar.Apply(handle.Handle, colours.Value.Background, colours.Value.Text);
            _bar.Paint(colours.Value.Text, colours.Value.Background);
            RequestedThemeVariant = TitleStrip.VariantFor(colours.Value.Background);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException)
        {
            // The page is between loads, or the window has closed.
        }
    }

    private void Remember(Size? size = null)
    {
        if (WindowState == WindowState.Normal) _normal = (Position, size ?? ClientSize);
    }

    // Opens where the last pop-out was closed, each one open already set a little down and to the right.
    private void Restore(int others)
    {
        if (WindowPlacement.Load(PlacementFile) is not { } place) return;
        Width = place.Width;
        Height = place.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(place.X + 32 * others, place.Y + 32 * others);
        _normal = (Position, new Size(place.Width, place.Height));
        if (place.Maximized && others == 0) WindowState = WindowState.Maximized;
    }

    // A place on a screen that has gone, or moved off by a change of resolution, is not used.
    private void KeepOnScreen()
    {
        if (WindowStartupLocation != WindowStartupLocation.Manual) return;
        var title = new PixelRect(Position.X, Position.Y, Math.Max(1, (int)(Bounds.Width * RenderScaling)), 40);
        if (Screens.All.Any(screen => screen.WorkingArea.Intersects(title))) return;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (Screens.Primary is not { } primary) return;
        var area = primary.WorkingArea;
        Position = new PixelPoint(area.X + Math.Max(0, (area.Width - (int)(Width * RenderScaling)) / 2),
            area.Y + Math.Max(0, (area.Height - (int)(Height * RenderScaling)) / 2));
    }

    private void SavePlace()
    {
        var (position, size) = WindowState == WindowState.Normal || _normal is null
            ? (Position, new Size(ClientSize.Width, ClientSize.Height))
            : _normal.Value;
        new WindowPlacement(position.X, position.Y, size.Width, size.Height, WindowState == WindowState.Maximized).Save(PlacementFile);
    }
}
