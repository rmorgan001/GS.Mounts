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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// A page's save laid over what is saved now: only what was changed on the page is written, so that a page opened
/// before another change does not put back what that change replaced.
/// </summary>
internal static class ThreeWay
{
    /// <summary>Whether two values hold the same.</summary>
    public static bool Same<T>(T one, T other) =>
        JsonNode.DeepEquals(JsonSerializer.SerializeToNode(one), JsonSerializer.SerializeToNode(other));

    /// <summary>
    /// <paramref name="now"/> with what differs between <paramref name="shown"/>, the page as it was loaded, and
    /// <paramref name="typed"/>, the page as it is saved.
    /// </summary>
    /// <param name="shown">What a save of the page would have given when it was loaded.</param>
    /// <param name="typed">What a save of the page gives now, from the same settings.</param>
    /// <param name="now">What is saved now.</param>
    /// <param name="whole">Properties that are taken whole, their parts meaning nothing apart.</param>
    public static T Merge<T>(T shown, T typed, T now, params string[] whole) =>
        Merged(JsonSerializer.SerializeToNode(shown), JsonSerializer.SerializeToNode(typed),
            JsonSerializer.SerializeToNode(now), whole).Deserialize<T>()!;

    /// <summary>
    /// A list merged by what it holds: <paramref name="now"/> without what was taken off the page since it was
    /// loaded, and with what was added to it.
    /// </summary>
    public static IReadOnlyList<T> Elements<T>(IReadOnlyList<T> shown, IReadOnlyList<T> typed, IReadOnlyList<T> now) =>
        [.. now.Except(shown.Except(typed)), .. typed.Except(shown).Except(now)];

    private static JsonNode? Merged(JsonNode? shown, JsonNode? typed, JsonNode? now, string[] whole)
    {
        if (JsonNode.DeepEquals(shown, typed)) return now?.DeepClone();
        if (shown is not JsonObject was || typed is not JsonObject page || now is not JsonObject saved)
            return typed?.DeepClone();
        var result = new JsonObject();
        foreach (var name in page.Select(p => p.Key).Union(saved.Select(p => p.Key)).ToList())
        {
            var (before, here, there) = (was.ContainsKey(name), page.ContainsKey(name), saved.ContainsKey(name));
            if (before == here && JsonNode.DeepEquals(was[name], page[name]))
            {
                if (there) result[name] = saved[name]?.DeepClone();
            }
            else if (here)
            {
                result[name] = whole.Contains(name)
                    ? page[name]?.DeepClone()
                    : Merged(was[name], page[name], saved[name], whole);
            }
        }
        return result;
    }
}
