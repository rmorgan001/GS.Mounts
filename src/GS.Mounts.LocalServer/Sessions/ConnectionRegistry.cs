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
namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// Which clients of one slot are connected, by instance id (spec section 11.6). The hardware is wanted while
/// there is at least one.
/// </summary>
public sealed class ConnectionRegistry
{
    private readonly HashSet<long> _clients = [];

    public int Count
    {
        get { lock (_clients) return _clients.Count; }
    }

    /// <summary>Clients with a COM instance id.</summary>
    public int ComCount
    {
        get { lock (_clients) return _clients.Count(id => id > 0); }
    }

    public bool Contains(long client)
    {
        lock (_clients) return _clients.Contains(client);
    }

    public void Add(long client)
    {
        lock (_clients) _clients.Add(client);
    }

    public void Remove(long client)
    {
        lock (_clients) _clients.Remove(client);
    }

    public void Clear()
    {
        lock (_clients) _clients.Clear();
    }
}
