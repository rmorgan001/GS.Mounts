using Avalonia;

namespace GS.Mounts.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Log.Write($"Start {string.Join(' ', args)}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Unhandled: {e.ExceptionObject}");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Log.Write("Exit");
        // One window only: a second launch hands its address to the first and ends.
        using var only = SingleInstance.TryStart(args.FirstOrDefault(a => !a.StartsWith('-')) ?? MainWindow.DefaultAddress);
        if (only is null)
        {
            Log.Write("Another window is running; asked it to show the page");
            return;
        }

        Instance = only;
        try
        {
            var code = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            Log.Write($"Lifetime ended with {code}");
        }
        catch (Exception e)
        {
            Log.Write($"Failed: {e}");
            throw;
        }
    }

    /// <summary>The place taken as the one window; the window listens to it for other launches.</summary>
    internal static SingleInstance? Instance { get; private set; }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
