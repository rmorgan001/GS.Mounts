/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System.Globalization;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The header's language menu. The language is the server's setting, taken up when a page loads.</summary>
public sealed class LanguageMenuViewModel(IServerSetup setup)
{
    public IReadOnlyList<string> Languages => SettingsValidator.Languages;

    public string Current => setup.Get().Language;

    /// <summary>The current language in two letters.</summary>
    public string ShortCode => Current[..2].ToUpperInvariant();

    /// <summary>A language's name in that language.</summary>
    public static string NameOf(string language) => CultureInfo.GetCultureInfo(language).NativeName;

    /// <summary>Saves a choice. True if the page should be loaded again to show it.</summary>
    public bool Choose(string language)
    {
        if (language == Current) return false;
        setup.Save(saved => saved with { Language = language });
        return true;
    }
}
