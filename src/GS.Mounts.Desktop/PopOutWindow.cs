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
    private bool _sized;

    // How far the page's content reaches, to the right and down, in the page's own pixels: "width height".
    private const string MeasureScript =
        "(function(){var d=document.querySelector('[data-popout-size]');if(d)return d.getAttribute('data-popout-size');" +
        "var m=document.querySelector('main')||document.body,w=window.innerWidth,l=1e9,r=0,b=0,all=m.querySelectorAll('*');" +
        "for(var i=0;i<all.length;i++){var q=all[i].getBoundingClientRect();if(q.width<1||q.height<1)continue;b=Math.max(b,q.bottom);" +
        "if(q.width<w-8){l=Math.min(l,q.left);r=Math.max(r,q.right);}}" +
        "var s=getComputedStyle(m),pad=(parseFloat(s.paddingLeft)||0)+(parseFloat(s.paddingRight)||0);" +
        "return (r>l?Math.ceil(r-l+pad):0)+' '+Math.ceil(b+(parseFloat(s.paddingBottom)||0));})()";
    private (PixelPoint Position, Size Size)? _normal;

    /// <param name="page">The page to show.</param>
    /// <param name="guard">Decides about a link: the page is passed, and an action that blocks it.</param>
    /// <param name="others">How many pop-outs are open already, so that this one is set a little apart.</param>
    /// <param name="asked">Opens a page that this one asks for in a window of its own.</param>
    public PopOutWindow(Uri page, Action<Uri?, Action> guard, int others, Action<Uri?> asked)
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
        _web.NavigationStarted += (_, e) =>
        {
            Log.Write($"Pop-out navigation started: {ServerAddress.DescribePage(e.Request)}");
            guard(e.Request, () => e.Cancel = true);
        };
        // A notice can take a pop-out to a page with the "on top" box.
        MainWindow.FollowOnTop(this, _web);
        _web.NavigationCompleted += async (_, e) =>
        {
            Log.Write($"Pop-out navigated: {ServerAddress.DescribePage(e.Request)} success={e.IsSuccess}");
            if (!e.IsSuccess || _sized) return;
            _sized = true;
            try
            {
                // The page draws itself after it loads.
                await Task.Delay(800);
                await FitToContentAsync();
            }
            catch (Exception ex)
            {
                Log.Write($"Pop-out size: {ex.Message}");
            }
        };
        _web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            asked(e.Request);
        };
        Opened += (_, _) =>
        {
            KeepOnScreen();
            if (TryGetPlatformHandle() is { } handle) TitleBar.Apply(handle.Handle, 0x1E1E1E, 0xFFFFFF);
            Log.Write($"Pop-out opened, loading {ServerAddress.DescribePage(page)}");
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

    // Sizes the window to what the page shows, once, so that it opens as large as its content and no larger. The main
    // window is not touched, and the size is not kept: each page has its own.
    private async Task FitToContentAsync()
    {
        if (WindowState != WindowState.Normal) return;
        var parts = (await _web.InvokeScript(MeasureScript))?.Trim('"').Split(' ');
        if (parts is not { Length: 2 }
            || !double.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var width)
            || !double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var height))
            return;
        // A page that spreads across the window has no width of its own: it keeps the one it has.
        if (width < 1) width = ClientSize.Width;
        // The bar is drawn over the top of the client area, above the page.
        height += _bar.Height;
        var area = (Screens.ScreenFromWindow(this) ?? Screens.Primary)?.WorkingArea;
        var scale = RenderScaling;
        var largest = area is { } a ? new Size(a.Width * 0.9 / scale, a.Height * 0.9 / scale) : new Size(1600, 1000);
        Log.Write($"Pop-out content {width} x {height}");
        var size = new Size(Math.Clamp(width, 360, largest.Width), Math.Clamp(height, 240, largest.Height));
        Width = size.Width;
        Height = size.Height;
        Log.Write($"Pop-out sized to {size}; client now {ClientSize}");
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

    // Opens where the last pop-out was closed (its place only), each one open already set a little down and to the right.
    private void Restore(int others)
    {
        if (WindowPlacement.Load(PlacementFile) is not { } place) return;
        // Only the place: the size is the page's own.
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(place.X + 32 * others, place.Y + 32 * others);
        _normal = (Position, new Size(Width, Height));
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
        var position = WindowState == WindowState.Normal || _normal is null ? Position : _normal.Value.Position;
        // The file is shared in form with the main window's, whose sizes it must hold; the size here is a stand-in.
        new WindowPlacement(position.X, position.Y, 900, 700, false).Save(PlacementFile);
    }
}
