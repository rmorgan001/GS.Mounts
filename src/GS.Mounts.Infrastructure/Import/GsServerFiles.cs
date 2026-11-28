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
using System.Xml;
using System.Xml.Linq;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.Infrastructure.Import;

/// <summary>
/// One of GSServer's .NET configuration files: settings by section name, as written by ApplicationSettingsBase.
/// Read with XML only, and never written.
/// </summary>
internal sealed class GsServerConfig
{
    private const string Prefix = "Url_";

    private GsServerConfig(
        Dictionary<string, Dictionary<string, string>> user, Dictionary<string, Dictionary<string, string>> program) =>
        (User, Program) = (user, program);

    /// <summary>The userSettings sections: setting name to value.</summary>
    public Dictionary<string, Dictionary<string, string>> User { get; }

    /// <summary>The applicationSettings sections, which only the program's own file has.</summary>
    public Dictionary<string, Dictionary<string, string>> Program { get; }

    public static GsServerConfig Empty { get; } = new([], []);

    /// <exception cref="SettingsException">The text is not such a file.</exception>
    public static GsServerConfig Parse(string name, string content)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(content);
        }
        catch (XmlException e)
        {
            throw new SettingsException($"{name} is not a readable settings file, so nothing is imported: {e.Message}");
        }
        if (document.Root is not { Name.LocalName: "configuration" } root)
            throw new SettingsException($"{name} is not a .NET settings file, so nothing is imported");
        return new GsServerConfig(Sections(root.Element("userSettings")), Sections(root.Element("applicationSettings")));
    }

    /// <exception cref="SettingsException">The file cannot be read.</exception>
    public static GsServerConfig Load(string path)
    {
        string content;
        try
        {
            content = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException($"{path} cannot be read, so nothing is imported: {e.Message}");
        }
        return Parse(path, content);
    }

    private static Dictionary<string, Dictionary<string, string>> Sections(XElement? group) =>
        (group?.Elements() ?? [])
        .GroupBy(section => section.Name.LocalName)
        .ToDictionary(
            same => same.Key,
            same => same.Elements("setting")
                .Where(s => s.Attribute("name") is not null)
                .GroupBy(s => s.Attribute("name")!.Value)
                .ToDictionary(s => s.Key, s => s.Last().Element("value")?.Value ?? ""));

    /// <summary>
    /// The newest user.config of each installation under a local application data folder: GSServer's is in
    /// company\GS.Server.exe_Url_hash\version, where the company name and hash vary.
    /// </summary>
    public static IReadOnlyList<ImportSource> Find(string localAppData) =>
    [
        .. Folders(localAppData, "*")
            .SelectMany(company => Folders(company, "GS.Server.exe_" + Prefix + "*"))
            .Select(Newest)
            .OfType<ImportSource>()
            .OrderByDescending(source => source.LastWritten)
    ];

    private static ImportSource? Newest(string installation) => Folders(installation, "*")
        .Select(folder => (Folder: folder, File: Path.Combine(folder, "user.config")))
        .Where(v => File.Exists(v.File))
        .Select(v => (v.File, Name: Path.GetFileName(v.Folder), Written: File.GetLastWriteTimeUtc(v.File)))
        .Select(v => (v.File, v.Name, v.Written, Parsed: Version.TryParse(v.Name, out var n) ? n : null))
        .Where(v => v.Parsed is not null)
        .OrderByDescending(v => v.Parsed)
        .ThenByDescending(v => v.Written)
        .Select(v => new ImportSource(v.File, v.Name, v.Written))
        .FirstOrDefault();

    // Some folders there refuse to be listed.
    private static string[] Folders(string parent, string pattern)
    {
        try
        {
            return Directory.GetDirectories(parent, pattern);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
