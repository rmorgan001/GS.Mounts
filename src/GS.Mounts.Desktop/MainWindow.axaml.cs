using Avalonia;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Media;

namespace GS.Mounts.Desktop;

// A native window around the GS.Mounts web pages. The server runs separately (GS.Mounts.LocalServer);
// this window only shows its pages, so closing it does not stop the server. A server that closes closes it.
public partial class MainWindow : Window
{
    internal const string DefaultAddress = "http://localhost:5050";

    private const int MaxRetries = 3;

    private Uri _origin;
    private readonly DispatcherTimer _theme = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<object, (int Background, int Text)> _barColours = [];
    private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _loaded;
    private bool _asked;
    private bool _unsaved;
    private int _inFlight;
    private bool _following;
    private int _retries;
    private readonly List<PopOutWindow> _children = [];

    // For the XAML runtime loader and the designer.
    public MainWindow() : this([])
    {
    }

    public MainWindow(string[] args)
    {
        // An address on the command line wins, for a server on another port.
        var text = args.FirstOrDefault(a => !a.StartsWith('-'));
        _origin = text is null
            ? ServerAddress.Load() ?? new Uri(DefaultAddress)
            : ServerAddress.Parse(text) ?? new Uri(DefaultAddress);

        InitializeComponent();
        DrawBar(0xFFFFFF, 0x1E1E1E);
        // The bar is as tall as the window's own buttons.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowDecorationMarginProperty && WindowDecorationMargin.Top > 0) Bar.Height = WindowDecorationMargin.Top;
        };
        Restore();
        Opened += (_, _) =>
        {
            Log.Write($"Window opened, loading {ServerAddress.Describe(_origin)}");
            KeepOnScreen();
            // Light text and buttons on the dark bar until the page's own colours are known.
            if (TryGetPlatformHandle() is { } first) TitleBar.Apply(first.Handle, 0x1E1E1E, 0xFFFFFF);
            Web.Source = _origin;
            if (TryGetPlatformHandle() is { } handle) SystemMenu.AddReload(handle.Handle, "Reload page\tF5");
            _retry.Start();
            _theme.Start();
        };
        if (Program.Instance is { } instance) instance.Requested += message => Dispatcher.UIThread.Post(() => Heard(message));
        Web.NavigationCompleted += (_, e) =>
        {
            Log.Write($"Navigated: {ServerAddress.DescribePage(e.Request)} success={e.IsSuccess}");
            var server = IsServer(e.Request);
            // Loads of the server's own pages that are still going; a load that was replaced by a newer one ends
            // before it, and is not the answer.
            var last = _inFlight <= 1;
            _inFlight = Math.Max(0, _inFlight - 1);
            if (e.IsSuccess)
            {
                _loaded = true;
                _asked = false;
                _retries = 0;
                _inFlight = 0;
                HideUnreachable();
                // An address the person typed is kept only once the server at it has shown a page.
                if (_unsaved && server)
                {
                    _unsaved = false;
                    ServerAddress.Save(_origin);
                }
            }
            else if (server && last && _asked && !(Unreachable.IsVisible && RetryButton.IsEnabled))
            {
                // (Not while the message is already up for the person to read and edit: a late failure must not
                // overwrite what they are typing.)
                // The person asked for this load (F5, the reload button). The automatic tries give up on the timer, after the last one has been shown.
                _retry.Stop();
                ShowUnreachable();
            }
        };
        RetryButton.Click += (_, _) => RetryNow();
        _retry.Tick += (_, _) => RetryIfNotLoaded();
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
                Log.Write($"Title bar colours: {e.Message}");
            }
            finally
            {
                _following = false;
            }
        };
        Bar.ReloadRequested += Reload;
        PositionChanged += (_, _) => Remember();
        Resized += (_, e) => Remember(e.ClientSize);
        Win32Properties.AddWndProcHookCallback(this, WndProc);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F5 || (e.Key == Key.R && e.KeyModifiers == KeyModifiers.Control))
            {
                e.Handled = true;
                Reload();
            }
        };
        Closing += (_, _) =>
        {
            _retry.Stop();
            _theme.Stop();
            SavePlace();
            Log.Write("Window closing");
            CloseChildren();
        };
        Web.EnvironmentRequested += (_, e) =>
        {
            Log.Write($"Environment requested: {e.GetType().Name}");
            ConfigureEnvironment(e);
        };
        Web.NavigationStarted += (_, e) =>
        {
            if (IsServer(e.Request)) _inFlight++;
        };
        Web.NavigationStarted += (_, e) => Log.Write($"Navigation started: {ServerAddress.DescribePage(e.Request)}");
        Web.NavigationStarted += (_, e) => GuardNavigation(e.Request, () => e.Cancel = true);
        FollowOnTop(this, Web);
        Web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (IsServer(e.Request)) OpenChild(e.Request!);
            else GuardNavigation(e.Request, () => { });
        };
    }

    // The page's "on top" box. A page being loaded afresh starts without it, and asks again if it was ticked. To be
    // called after the guard is on the web view: a navigation it has blocked leaves the page where it is.
    internal static void FollowOnTop(Window window, NativeWebView web)
    {
        web.WebMessageReceived += (_, e) =>
        {
            if (e.Body is "on-top:true" or "on-top:false") window.Topmost = e.Body == "on-top:true";
        };
        web.NavigationStarted += (_, e) =>
        {
            if (!e.Cancel) window.Topmost = false;
        };
    }

    // From the pipe: the server has closed, or another launch wants a page shown.
    private void Heard(string message)
    {
        if (ServerWindow.ClosedServer(message) is not { } closed)
        {
            Show(message);
            return;
        }

        if (!ServerWindow.Shows(_origin, closed)) return;
        Log.Write("The server has closed; closing the window");
        Close();
    }

    // Another launch asked for the window: bring it forward, and take it to the page asked for unless that is the
    // main page, which would only throw away where the person is.
    private void Show(string address)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (Uri.TryCreate(address, UriKind.Absolute, out var page) && IsServer(page) && page.AbsolutePath != "/")
        {
            Log.Write($"Showing {ServerAddress.DescribePage(page)}");
            Web.Navigate(page);
        }
    }

    // The last place the window had while it was neither maximised nor minimised, which is where it returns to.
    private (PixelPoint Position, Size Size)? _normal;

    private void Remember(Size? size = null)
    {
        if (WindowState != WindowState.Normal) return;
        _normal = (Position, size ?? ClientSize);
    }

    // Opens where the window was closed, if that was saved.
    private void Restore()
    {
        if (WindowPlacement.Load() is not { } place) return;
        Width = place.Width;
        Height = place.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(place.X, place.Y);
        _normal = (Position, new Size(place.Width, place.Height));
        if (place.Maximized) WindowState = WindowState.Maximized;
    }

    // A window saved on a screen that has gone, or moved off by a change of resolution, is brought back.
    private void KeepOnScreen()
    {
        var title = new PixelRect(Position.X, Position.Y, Math.Max(1, (int)(Bounds.Width * RenderScaling)), 40);
        if (Screens.All.Any(screen => screen.WorkingArea.Intersects(title))) return;
        if (Screens.Primary is not { } primary) return;
        var area = primary.WorkingArea;
        Log.Write("The saved place is off every screen; centring the window");
        Position = new PixelPoint(
            area.X + Math.Max(0, (area.Width - (int)(Width * RenderScaling)) / 2),
            area.Y + Math.Max(0, (area.Height - (int)(Height * RenderScaling)) / 2));
    }

    private void SavePlace()
    {
        // Normal: as it is now. Maximised or minimised: as it was last.
        var (position, size) = WindowState == WindowState.Normal || _normal is null
            ? (Position, new Size(ClientSize.Width, ClientSize.Height))
            : _normal.Value;
        new WindowPlacement(position.X, position.Y, size.Width, size.Height, WindowState == WindowState.Maximized).Save();
    }

    private IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!SystemMenu.IsReload(message, wParam)) return IntPtr.Zero;
        handled = true;
        Dispatcher.UIThread.Post(Reload);
        return IntPtr.Zero;
    }

    // Loads the page again, for a window that came up blank or before the server was ready.
    private void Reload() => Load(asked: true);

    // asked: the person wanted this load, so a failure of it is shown to them at once. The retry timer's own loads
    // are not, because it has its own count.
    private void Load(bool asked)
    {
        Log.Write("Reload");
        _asked = asked;
        // A page that is showing is refreshed where it is; one that never loaded is asked for again.
        var showing = _loaded;
        _loaded = false;
        if (showing) Web.Refresh();
        else Web.Navigate(_origin);
    }

    // The title bar takes the colours of the page's top bar, which change with the theme. Each pop-out follows its own.
    private async Task FollowThemeAsync()
    {
        if (_loaded && TryGetPlatformHandle() is { } handle)
            await ColourAsync(Web.InvokeScript, handle.Handle, this);
    }

    private async Task ColourAsync(Func<string, Task<string?>> script, IntPtr window, object owner)
    {
        try
        {
            var answer = await script(TitleBar.ReadScript);
            var colours = TitleBar.Parse(answer);
            if (colours is null || (_barColours.TryGetValue(owner, out var last) && last == colours)) return;
            _barColours[owner] = colours.Value;
            Log.Write($"Title bar: {answer} -> {colours}");
            TitleBar.Apply(window, colours.Value.Background, colours.Value.Text);
            if (owner == this) DrawBar(colours.Value.Text, colours.Value.Background);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException)
        {
            // The page is between loads, or the window has closed.
        }
    }

    private void ToggleMaximise() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    // Paints the title bar in the page's colours with a fine diagonal pattern across it.
    private void DrawBar(int text, int background)
    {
        Bar.Paint(text, background);
        // The window's own title text and buttons are drawn in the light or dark theme's colour; match the bar.
        RequestedThemeVariant = TitleStrip.VariantFor(background);
    }

    // A page that has not loaded after three seconds is loaded again, up to three times.
    private void RetryIfNotLoaded()
    {
        if (_loaded)
        {
            _retry.Stop();
            return;
        }

        if (_retries >= MaxRetries)
        {
            _retry.Stop();
            ShowUnreachable();
            return;
        }

        _retries++;
        Log.Write($"Page not loaded, retry {_retries}");
        ShowTrying();
        Load(asked: false);
    }

    // Tells the person the server is not answering, and how to go on, instead of leaving a blank window.
    private void ShowUnreachable()
    {
        Log.Write($"Giving up on the page; showing the unreachable message for {ServerAddress.Describe(_origin)}");
        _asked = false;
        _unsaved = false;
        _inFlight = 0;
        UnreachableTitle.Text = "Cannot reach the GreenSwamp Mounts server";
        AddressBox.IsVisible = true;
        UnreachableDetail.Text = $"Nothing answered at {_origin}. Start the GreenSwamp Mounts server, or change the address if it uses another one, then press Retry.";
        UnreachableProblem.Text = "";
        // Typing in the box again is the person's own edit; the address shown is the one that failed.
        AddressBox.Text = _origin.ToString();
        RetryButton.IsEnabled = true;
        Web.IsVisible = false;
        Unreachable.IsVisible = true;
    }

    // Shows that the address is being tried, and which try it is, so a wait is not a blank window. The first try of a
    // start is not shown (a server that answers at once would only flash it); the tries after it are.
    private void ShowTrying()
    {
        UnreachableTitle.Text = "Connecting to the GreenSwamp Mounts server";
        UnreachableDetail.Text = $"Trying {_origin}\nAttempt {_retries + 1} of {MaxRetries + 1}";
        UnreachableProblem.Text = "";
        AddressBox.IsVisible = false;
        RetryButton.IsEnabled = false;
        Web.IsVisible = false;
        Unreachable.IsVisible = true;
    }

    private void HideUnreachable()
    {
        Unreachable.IsVisible = false;
        Web.IsVisible = true;
    }

    private void RetryNow()
    {
        var text = AddressBox.Text?.Trim();
        if (ServerAddress.Parse(text) is not { } address)
        {
            UnreachableProblem.Text = $"\"{text}\" is not a web address. Use a form like {DefaultAddress}, without a user name or password.";
            return;
        }

        Log.Write($"Retry requested at {ServerAddress.Describe(address)}");
        _origin = address;
        _unsaved = true;
        _retries = 0;
        // The message stays up, and says so, until the page has loaded or the address has failed again. The web view
        // loads while hidden.
        ShowTrying();
        Load(asked: false);
        _retry.Start();
    }

    // Keeps web view data in a per-user folder, not beside the exe (read-only once installed).
    // Every web view must use the same options.
    internal static void ConfigureEnvironment(WebViewEnvironmentRequestedEventArgs e)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreenSwampMounts", "webview");
        if (e is WindowsWebView2EnvironmentRequestedEventArgs windows) windows.UserDataFolder = data;
    }

    private bool IsServer(Uri? uri) => uri is not null && uri.Scheme == _origin.Scheme && uri.Authority == _origin.Authority;

    // Pages of the server stay in the window; web links open in the system browser; everything else is blocked.
    private void GuardNavigation(Uri? target, Action block)
    {
        if (target is null || IsServer(target) || target.AbsoluteUri == "about:blank") return;
        block();
        if (target.Scheme is "http" or "https")
            _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(target);
    }

    // Pop-out pages (charts, the 3D view) open in a window of their own, like this one.
    private void OpenChild(Uri uri)
    {
        Log.Write($"Pop-out requested: {ServerAddress.DescribePage(uri)} ({_children.Count} open)");
        var window = new PopOutWindow(uri, GuardNavigation, _children.Count, FromPopOut) { Icon = Icon };
        window.Closed += (_, _) => _children.Remove(window);
        _children.Add(window);
        window.Show(this);
    }

    // A pop-out has no window that opened it, as a browser's has, so what it asks for is opened here.
    private void FromPopOut(Uri? page)
    {
        if (page is null || !IsServer(page)) GuardNavigation(page, () => { });
        else if (ServerWindow.IsNotices(page)) Show(page.AbsoluteUri);
        else OpenChild(page);
    }

    private void CloseChildren()
    {
        foreach (var child in _children.ToArray()) child.Close();
    }
}
