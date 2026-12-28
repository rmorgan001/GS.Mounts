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
using System.Net;
using GS.Mounts.LocalServer.Web;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A mount of the test's own, and the pages served for it. The tests that use it are in several classes because
/// xUnit runs one class's tests one at a time, and the slews here are slow.
/// </summary>
public abstract class ActionsPageTest : IDisposable
{
    private protected readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    protected MountPanel Panel() => new(_h.Slots[1], _h.Settings, new PulseHistory());

    protected async Task<T> Served<T>(Func<HttpClient, Task<T>> get)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return await get(client);
    }

    protected Task<string> Page(string path) =>
        Served(async c => WebUtility.HtmlDecode(await c.GetStringAsync(path)));
}
