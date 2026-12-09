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

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
