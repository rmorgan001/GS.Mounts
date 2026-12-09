namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// Opens the pages when a mount is connected and nobody is looking at them: a planetarium program connecting a
/// mount, say, with the window closed. What opens is the person's choice.
/// </summary>
/// <param name="choice">What the person chose to open.</param>
/// <param name="pagesOpen">A browser or the window is on the pages now.</param>
/// <param name="windowRunning">The desktop window is running, though its pages may not have connected yet.</param>
/// <param name="openWindow">Opens the desktop window.</param>
/// <param name="openBrowser">Opens a browser.</param>
/// <param name="time">Tells the time.</param>
public sealed class OpenOnConnect(
    Func<Abstractions.Settings.OpenChoice> choice, Func<bool> pagesOpen, Func<bool> windowRunning,
    Action openWindow, Action openBrowser, TimeProvider time)
{
    /// <summary>Time for a window just opened to reach the pages, during which another connection opens nothing.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private DateTimeOffset? _opened;

    /// <summary>A mount has been connected.</summary>
    public void MountConnected()
    {
        var chosen = choice();
        if (chosen == Abstractions.Settings.OpenChoice.None) return;
        if (pagesOpen() || windowRunning()) return;
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (_opened is { } before && now - before < Settle) return;
            _opened = now;
        }

        try
        {
            if (chosen == Abstractions.Settings.OpenChoice.Desktop) openWindow();
            else openBrowser();
        }
        catch
        {
            // Nothing opened, so the next connection may try again.
            lock (_gate) _opened = null;
            throw;
        }
    }
}
