using Avalonia;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.Controls;

namespace GS.Mounts.Desktop;

// A native window around the GS.Mounts web pages. The server runs separately (GS.Mounts.LocalServer);
// this window only shows its pages, so closing it does not stop the server.
public partial class MainWindow : Window
{
    private const string DefaultAddress = "http://localhost:5050";

    private const int MaxRetries = 3;

    private readonly Uri _origin;
    private readonly DispatcherTimer _theme = new() { Interval = TimeSpan.FromSeconds(1) };
    private (int, int)? _barColours;
    private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool _loaded;
    private int _retries;
    private readonly List<NativeWebDialog> _children = [];

    // For the XAML runtime loader and the designer.
    public MainWindow() : this([])
    {
    }

    public MainWindow(string[] args)
    {
        // An address on the command line wins, for a server on another port.
        var text = args.FirstOrDefault(a => !a.StartsWith('-')) ?? DefaultAddress;
        _origin = Uri.TryCreate(text, UriKind.Absolute, out var given) && given.Scheme is "http" or "https"
            ? given
            : new Uri(DefaultAddress);

        InitializeComponent();
        Opened += (_, _) =>
        {
            Log.Write($"Window opened, loading {_origin}");
            Web.Source = _origin;
            if (TryGetPlatformHandle() is { } handle) SystemMenu.AddReload(handle.Handle, "Reload page\tF5");
            _retry.Start();
            _theme.Start();
        };
        Web.NavigationCompleted += (_, e) =>
        {
            Log.Write($"Navigated: {e.Request} success={e.IsSuccess}");
            if (e.IsSuccess) _loaded = true;
        };
        _retry.Tick += (_, _) => RetryIfNotLoaded();
        _theme.Tick += async (_, _) => await FollowThemeAsync();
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
            Log.Write("Window closing");
            CloseChildren();
        };
        Web.EnvironmentRequested += (_, e) =>
        {
            Log.Write($"Environment requested: {e.GetType().Name}");
            ConfigureEnvironment(e);
        };
        Web.NavigationStarted += (_, e) => Log.Write($"Navigation started: {e.Request}");
        Web.NavigationStarted += (_, e) => GuardNavigation(e.Request, () => e.Cancel = true);
        Web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (IsServer(e.Request)) OpenChild(e.Request!);
            else GuardNavigation(e.Request, () => { });
        };
    }

    private IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!SystemMenu.IsReload(message, wParam)) return IntPtr.Zero;
        handled = true;
        Dispatcher.UIThread.Post(Reload);
        return IntPtr.Zero;
    }

    // Loads the page again, for a window that came up blank or before the server was ready.
    private void Reload()
    {
        Log.Write("Reload");
        _loaded = false;
        Web.Navigate(_origin);
    }

    // The title bar takes the colours of the page's top bar, which change with the theme.
    private async Task FollowThemeAsync()
    {
        if (!_loaded || TryGetPlatformHandle() is not { } handle) return;
        try
        {
            var answer = await Web.InvokeScript(TitleBar.ReadScript);
            var colours = TitleBar.Parse(answer);
            if (colours != _barColours) Log.Write($"Title bar: {answer} -> {colours}");
            if (colours is null || colours == _barColours) return;
            _barColours = colours;
            TitleBar.Apply(handle.Handle, colours.Value.Background, colours.Value.Text);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException)
        {
            // The page is between loads.
        }
    }

    // A page that has not loaded after ten seconds is loaded again, up to three times.
    private void RetryIfNotLoaded()
    {
        if (_loaded || _retries >= MaxRetries)
        {
            _retry.Stop();
            return;
        }

        _retries++;
        Log.Write($"Page not loaded, retry {_retries}");
        Reload();
    }

    // Keeps web view data in a per-user folder, not beside the exe (read-only once installed).
    // Every web view must use the same options.
    private static void ConfigureEnvironment(WebViewEnvironmentRequestedEventArgs e)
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

    // Pop-out pages (charts, the 3D view) open in their own window.
    private void OpenChild(Uri uri)
    {
        var dialog = new NativeWebDialog { Title = "GreenSwamp Mounts", CanUserResize = true, Source = uri };
        dialog.EnvironmentRequested += (_, e) => ConfigureEnvironment(e);
        dialog.Resize(900, 700);
        dialog.NavigationStarted += (_, e) => GuardNavigation(e.Request, () => e.Cancel = true);
        dialog.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            GuardNavigation(e.Request, () => { });
        };
        dialog.Closing += (_, _) => _children.Remove(dialog);
        _children.Add(dialog);
        dialog.Show(this);
    }

    private void CloseChildren()
    {
        foreach (var child in _children.ToArray()) child.Close();
    }
}
