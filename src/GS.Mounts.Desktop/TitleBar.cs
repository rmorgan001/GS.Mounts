using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GS.Mounts.Desktop;

// Colours the window's title bar like the page's top bar, so that it follows the theme. Windows 11 only; on an
// older Windows the bar keeps its usual colours.
internal static partial class TitleBar
{
    private const int UseDarkMode = 20;
    private const int BorderColour = 34;
    private const int CaptionColour = 35;
    private const int TextColour = 36;

    // The colours the page's top bar is drawn in now: its background, then its text. Empty if none is found.
    public const string ReadScript =
        "(function(){var a=[document.querySelector('.shell > header'),document.body,document.documentElement];" +
        "for(var i=0;i<a.length;i++){if(!a[i])continue;var s=getComputedStyle(a[i]);" +
        "if(!/rgba\\(.*, 0\\)|transparent/.test(s.backgroundColor))return s.backgroundColor+' '+s.color;}return '';})()";

    [GeneratedRegex(@"rgba?\(\s*(\d+)[ ,]+(\d+)[ ,]+(\d+)")]
    private static partial Regex RgbPattern();

    /// <summary>The background and text colours in the script's answer, as 0xRRGGBB, or null if there are not two.</summary>
    public static (int Background, int Text)? Parse(string? answer)
    {
        if (answer is null) return null;
        var found = RgbPattern().Matches(answer);
        if (found.Count < 2) return null;
        return (Rgb(found[0]), Rgb(found[1]));

        static int Rgb(Match m) => (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) << 16) |
                                   (int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) << 8) |
                                   int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
    }

    public static void Apply(IntPtr window, int background, int text)
    {
        // A dark bar wants the window's own buttons light.
        var dark = (0.2126 * ((background >> 16) & 255) + 0.7152 * ((background >> 8) & 255) + 0.0722 * (background & 255)) / 255 < 0.5 ? 1 : 0;
        Set(window, UseDarkMode, dark);
        Set(window, CaptionColour, ColorRef(background));
        Set(window, BorderColour, ColorRef(background));
        Set(window, TextColour, ColorRef(text));
    }

    // Windows takes a colour as 0x00BBGGRR.
    private static int ColorRef(int rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);

    private static void Set(IntPtr window, int attribute, int value) => DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
