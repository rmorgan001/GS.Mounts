using System.Text.Json;

namespace GS.Mounts.Desktop;

// Where the main window was, so that it opens there again. Size is in the window's own units, position in screen
// pixels.
internal sealed record WindowPlacement(int X, int Y, double Width, double Height, bool Maximized)
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreenSwampMounts", "window.json");

    private const double Smallest = 400;
    private const double Largest = 10000;

    /// <summary>The saved placement, or null if there is none or it cannot be read or is not sensible.</summary>
    public static WindowPlacement? Load()
    {
        try
        {
            var saved = File.Exists(FilePath) ? JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(FilePath)) : null;
            return saved is { Width: >= Smallest and <= Largest, Height: >= Smallest and <= Largest } ? saved : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The window's place could not be saved: {e.Message}");
        }
    }
}
