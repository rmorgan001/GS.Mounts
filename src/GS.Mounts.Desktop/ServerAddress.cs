namespace GS.Mounts.Desktop;

// The server address the person chose on the "cannot reach the server" screen, kept so the next launch uses it.
// An address on the command line still wins over it.
internal static class ServerAddress
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreenSwampMounts", "server.txt");

    /// <summary>The saved address, or null if there is none or it cannot be read or is not a web address.</summary>
    public static Uri? Load()
    {
        try
        {
            var text = File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : null;
            return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save(Uri address)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, address.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The server address could not be saved: {e.Message}");
        }
    }
}
