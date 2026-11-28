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
using GS.Mounts.Abstractions;

namespace GS.Mounts.Infrastructure.Link;

/// <summary>Stops two slots opening one device (spec section 14.1). One instance serves the process.</summary>
public sealed class TransportClaims
{
    private readonly Dictionary<string, int> _owners = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reserves a device for a slot until the result is disposed.</summary>
    /// <exception cref="InvalidOperationException">Another slot holds the device.</exception>
    public IDisposable Claim(string key, int slot)
    {
        lock (_owners)
        {
            if (_owners.TryGetValue(key, out var owner))
                throw new InvalidOperationException($"{key} is already used by {SlotLabel.ChooserName(owner)}");
            _owners.Add(key, slot);
        }
        return new Release(this, key);
    }

    private sealed class Release(TransportClaims claims, string key) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            lock (claims._owners) claims._owners.Remove(key);
        }
    }
}
