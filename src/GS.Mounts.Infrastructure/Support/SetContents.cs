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
using System.Text.Json.Nodes;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>What differs between two copies of the settings, and what is said of a copy in its manifest.</summary>
internal static class SetContents
{
    /// <summary>What was altered between two copies of a file.</summary>
    public enum Altered
    {
        /// <summary>Nothing.</summary>
        Nothing,

        /// <summary>Only what the server notes for itself.</summary>
        Bookkeeping,

        /// <summary>A setting.</summary>
        Settings
    }

    // What the server saves in a mount's settings for itself: whether the mount is parked, and what the PEC's step
    // count counts from. They change at every park, sync and connection, and are no setting to go back to.
    private static readonly (string Part, string[] Names)[] Bookkeeping =
    [
        ("park", ["atPark"]),
        ("pec", ["lineage", "stepOffset", "lineagesEnded"])
    ];

    /// <summary>What differs between two copies of a file, but for the version that wrote each.</summary>
    /// <param name="now">The one copy; null if there is no file.</param>
    /// <param name="before">The other; null if there is no file.</param>
    public static Altered Compare(JsonObject? now, JsonObject? before)
    {
        if (now is null || before is null) return now is null && before is null ? Altered.Nothing : Altered.Settings;
        now = (JsonObject)now.DeepClone();
        before = (JsonObject)before.DeepClone();
        now.Remove("appVersion");
        before.Remove("appVersion");
        if (JsonNode.DeepEquals(now, before)) return Altered.Nothing;
        WithoutBookkeeping(now);
        WithoutBookkeeping(before);
        return JsonNode.DeepEquals(now, before) ? Altered.Bookkeeping : Altered.Settings;
    }

    private static void WithoutBookkeeping(JsonObject root)
    {
        foreach (var slot in (root["slots"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var (part, names) in Bookkeeping)
                if (slot[part] is JsonObject held)
                    foreach (var name in names) held.Remove(name);
    }

    /// <summary>
    /// Clears a copy that may leave the computer of the access code's hash and the ntfy topic, wherever they are and
    /// however their names are typed.
    /// </summary>
    /// <param name="node">What to clear.</param>
    public static void Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var name in o.Select(p => p.Key)
                             .Where(k => k.Equals("accessCodeHash", StringComparison.OrdinalIgnoreCase)).ToList())
                    o.Remove(name);
                // Run from a copy, the alerts would go to the phone of the person it was copied from.
                foreach (var phone in o.Where(p => p.Key.Equals("phoneAlerts", StringComparison.OrdinalIgnoreCase))
                             .Select(p => p.Value).OfType<JsonObject>().ToList())
                    Quieten(phone);
                foreach (var property in o) Strip(property.Value);
                break;
            case JsonArray a:
                foreach (var item in a) Strip(item);
                break;
        }
    }

    // Switched off, and without the ntfy topic, which works as a password.
    private static void Quieten(JsonObject phone)
    {
        foreach (var name in phone.Select(p => p.Key).ToList())
            if (name.Equals("on", StringComparison.OrdinalIgnoreCase)) phone[name] = false;
            else if (name.Equals("ntfy", StringComparison.OrdinalIgnoreCase) && phone[name] is JsonObject ntfy)
                foreach (var key in ntfy.Select(p => p.Key)
                             .Where(k => k.Equals("topic", StringComparison.OrdinalIgnoreCase)).ToList())
                    ntfy[key] = "";
    }

    /// <summary>What is said of a copy: what wrote it, when and why, and on what computer.</summary>
    /// <param name="environment">The computer.</param>
    /// <param name="time">The clock.</param>
    /// <param name="trigger">Why the copy is made.</param>
    /// <param name="settings">The settings copied; null if they are not in the copy.</param>
    /// <param name="sites">The sites copied; null if they are not in the copy.</param>
    /// <param name="appVersion">The version the copy belongs to.</param>
    /// <param name="sequence">The copy's number, for one that has a number.</param>
    public static JsonObject Manifest(
        SnapshotEnvironment environment, TimeProvider time, string trigger, JsonObject? settings, JsonObject? sites,
        string appVersion, int? sequence)
    {
        var slots = new JsonArray();
        foreach (var slot in (settings?["slots"] as JsonArray ?? []).OfType<JsonObject>())
            slots.Add(new JsonObject
            {
                ["slot"] = slot["slot"]?.DeepClone(), ["driverId"] = slot["driverId"]?.DeepClone()
            });
        var manifest = new JsonObject { ["appVersion"] = appVersion };
        if (sequence is not null) manifest["sequence"] = sequence;
        manifest["settingsSchemaVersion"] = settings?["schemaVersion"]?.DeepClone();
        manifest["sitesSchemaVersion"] = sites?["schemaVersion"]?.DeepClone();
        manifest["trigger"] = trigger;
        manifest["createdUtc"] = time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        manifest["windowsVersion"] = environment.WindowsVersion;
        manifest["dotNetVersion"] = environment.DotNetVersion;
        manifest["ascomPlatformVersion"] = environment.AscomPlatformVersion();
        manifest["slots"] = slots;
        return manifest;
    }

    /// <summary>
    /// The same computer, whose ASCOM Platform counts as having no version when it cannot be asked: that is logged and
    /// holds up no copy.
    /// </summary>
    /// <param name="environment">The computer.</param>
    /// <param name="log">Takes what happened; true marks a failure.</param>
    public static SnapshotEnvironment Forgiving(SnapshotEnvironment environment, Action<bool, string> log) =>
        environment with
        {
            AscomPlatformVersion = () =>
            {
                try
                {
                    return environment.AscomPlatformVersion();
                }
                catch (Exception e)
                {
                    log(true, $"The ASCOM Platform's version could not be read: {e.Message}");
                    return null;
                }
            }
        };
}
