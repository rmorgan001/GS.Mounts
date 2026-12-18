namespace GS.Mounts.Desktop;

// The server address the person chose on the "cannot reach the server" screen, kept so the next launch uses it.
// An address on the command line still wins over it.
internal static class ServerAddress
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreenSwampMounts", "serveraddress.txt");

    /// <summary>A web address with no user name or password in it (the log would keep them), or null.</summary>
    public static Uri? Parse(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0
            ? uri
            : null;

    /// <summary>The address as the log may show it: scheme, host and port.</summary>
    public static string Describe(Uri address) => $"{address.Scheme}://{address.Host}:{address.Port}";

    /// <summary>A page as the log may show it: the address and path, without user name, query or fragment.</summary>
    public static string DescribePage(Uri? page) => page is null ? "(none)" : $"{Describe(page)}{page.AbsolutePath}";

    /// <summary>The saved address, or null if there is none or it cannot be read or is not a web address.</summary>
    public static Uri? Load()
    {
        try
        {
            var text = File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : null;
            return Parse(text);
        }
        catch (Exception e)
        {
            // Whatever is wrong with the file, the window still opens, at the default address.
            Log.Write($"The saved server address could not be read: {e.Message}");
            return null;
        }
    }

    public static void Save(Uri address)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, address.AbsoluteUri);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The server address could not be saved: {e.Message}");
        }
    }
}
