using Avalonia.Platform;
using Avalonia.Controls;

namespace GS.Mounts.Desktop;

// A native window around the GS.Mounts web pages. The server runs separately (GS.Mounts.LocalServer);
// this window only shows its pages, so closing it does not stop the server.
public partial class MainWindow : Window
{
    private const string DefaultAddress = "http://localhost:5050";

    private readonly Uri _origin;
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
        Opened += (_, _) => Web.Source = _origin;
        Closing += (_, _) => CloseChildren();
        Web.EnvironmentRequested += (_, e) => ConfigureEnvironment(e);
        Web.NavigationStarted += (_, e) => GuardNavigation(e.Request, () => e.Cancel = true);
        Web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (IsServer(e.Request)) OpenChild(e.Request!);
            else GuardNavigation(e.Request, () => { });
        };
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
