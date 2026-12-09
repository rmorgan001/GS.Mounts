using System.Text.Json;

namespace GS.Mounts.Desktop;

// Where the main window was, so that it opens there again. Size is in the window's own units, position in screen
// pixels.
internal sealed record WindowPlacement(int X, int Y, double Width, double Height, bool Maximized)
{
    private static string FilePath(string file) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreenSwampMounts", file);

    private const double Smallest = 400;
    private const double Largest = 10000;

    /// <summary>The saved placement, or null if there is none or it cannot be read or is not sensible.</summary>
    public static WindowPlacement? Load(string file = "window.json")
    {
        try
        {
            var path = FilePath(file);
            var saved = File.Exists(path) ? JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(path)) : null;
            return saved is { Width: >= Smallest and <= Largest, Height: >= Smallest and <= Largest } ? saved : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(string file = "window.json")
    {
        try
        {
            var path = FilePath(file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The window's place could not be saved: {e.Message}");
        }
    }
}
