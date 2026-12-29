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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>What datadir.override asks for.</summary>
/// <param name="Path">Its first line: the support data folder, or empty.</param>
/// <param name="SimulateAll">Its second line asks for every mount to be simulated.</param>
public sealed record OverrideRequest(string Path, bool SimulateAll)
{
    /// <summary>The second line that asks for simulation.</summary>
    public const string Simulate = "simulate-all";

    /// <summary>Reads the file.</summary>
    /// <exception cref="IOException">It cannot be read.</exception>
    public static OverrideRequest Read(string file)
    {
        var lines = File.ReadLines(file).Take(2).ToArray();
        return new OverrideRequest(
            lines.Length > 0 ? lines[0].Trim() : "",
            lines.Length > 1 && lines[1].Trim().Equals(Simulate, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// A developer's choices, kept in the usual data folder and read in every mode, as settings.json may be the one
/// overridden: whether the developer options show and the recent support folders (support.json), and what the next
/// start is to use (datadir.override).
/// </summary>
/// <param name="folder">The usual data folder.</param>
public sealed class SupportChoices(string folder)
{
    /// <summary>The recent folders remembered.</summary>
    public const int RecentKept = 5;

    private const string FileName = "support.json";

    private readonly Lock _gate = new();

    private string SupportFile => Path.Combine(folder, FileName);

    private string OverridePath => Path.Combine(folder, DataLocation.OverrideFile);

    /// <summary>The developer's tools show on the settings page; off to start with.</summary>
    public bool ShowDeveloperOptions
    {
        get => Read()["showDeveloperOptions"] is JsonValue value && value.TryGetValue(out bool on) && on;
        set => Change(file => file["showDeveloperOptions"] = value);
    }

    /// <summary>The support folders last used, newest first.</summary>
    public IReadOnlyList<string> Recent =>
    [
        .. (Read()["recentSupportFolders"] as JsonArray ?? [])
            .Select(n => n is JsonValue v && v.TryGetValue(out string? path) ? path : null)
            .OfType<string>().Take(RecentKept)
    ];

    /// <summary>What the override file asks of the next start, or null without a file that can be read.</summary>
    public OverrideRequest? Requested
    {
        get
        {
            try
            {
                return File.Exists(OverridePath) ? OverrideRequest.Read(OverridePath) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Asks for a support folder from the next start. Nothing changes if it cannot be used.</summary>
    /// <exception cref="IOException">A file cannot be written.</exception>
    public FolderProblem? Use(string support)
    {
        // As copied from Explorer, perhaps in quotes. Only a full path: the server does not know where one that is not
        // was meant to start from.
        support = support.Trim().Trim('"').Trim();
        if (!Path.IsPathFullyQualified(support) || !File.Exists(Path.Combine(support, "settings.json")))
            return FolderProblem.NoSettings;
        if (DataLocation.Within(support, folder)) return FolderProblem.OwnFolder;
        var full = Path.GetFullPath(support);
        Write(new OverrideRequest(full, Requested?.SimulateAll == true));
        Change(file => file["recentSupportFolders"] = new JsonArray(
        [
            .. Recent.Where(r => !r.Equals(full, StringComparison.OrdinalIgnoreCase)).Prepend(full)
                .Take(RecentKept).Select(r => JsonValue.Create(r))
        ]));
        return null;
    }

    /// <summary>Asks for every mount to be simulated, or not, from the next start.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void SetSimulateAll(bool on)
    {
        var path = Requested?.Path ?? "";
        // With nothing left to ask for, a file would only be an override that gives no folder.
        if (!on && path.Length == 0) UseOwnData();
        else Write(new OverrideRequest(path, on));
    }

    /// <summary>Removes the override, so that the next start uses the usual data.</summary>
    /// <exception cref="IOException">The file cannot be removed.</exception>
    public void UseOwnData()
    {
        // With nothing ever chosen there is no file, and there may be no folder to look for it in.
        if (File.Exists(OverridePath)) File.Delete(OverridePath);
    }

    private void Write(OverrideRequest request)
    {
        Directory.CreateDirectory(folder);
        Replace(OverridePath, request.Path + Environment.NewLine
                                           + (request.SimulateAll ? OverrideRequest.Simulate + Environment.NewLine : ""));
    }

    // A missing or unreadable file is the same as an untouched one.
    private JsonObject Read()
    {
        try
        {
            return File.Exists(SupportFile)
                ? JsonNode.Parse(File.ReadAllText(SupportFile)) as JsonObject ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void Change(Action<JsonObject> change)
    {
        lock (_gate)
        {
            var file = Read();
            change(file);
            Directory.CreateDirectory(folder);
            Replace(SupportFile, file.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    // Whole or not at all.
    private static void Replace(string path, string text)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, path, overwrite: true);
    }
}
