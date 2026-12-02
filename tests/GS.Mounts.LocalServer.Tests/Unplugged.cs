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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The simulator over a port that, once unplugged, cannot be opened again.</summary>
internal sealed class Unplugged(SessionHarness h) : IMountDriverFactory
{
    public bool Gone { get; set; }

    public string DriverId => "Simulator";

    public IDriverSettingsDescriptor Settings => h.Simulator.Settings;

    public void Validate(SlotSettings slot) => h.Simulator.Validate(slot);

    public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter)
    {
        var device = h.Simulator.Create(slot, clock, waiter);
        return device with { Transport = new Port(device.Transport!, this) };
    }

    private sealed class Port(ITransport port, Unplugged owner) : ITransport
    {
        public bool IsOpen => port.IsOpen;
        public string Description => port.Description;
        public string? ExclusiveKey => port.ExclusiveKey;
        public int BytesToRead => port.BytesToRead;

        public void Open()
        {
            if (owner.Gone) throw new IOException("The port is not there");
            port.Open();
        }

        public void Close() => port.Close();
        public void Write(ReadOnlySpan<byte> data) => port.Write(data);
        public int Read(Span<byte> buffer, TimeSpan timeout) => port.Read(buffer, timeout);
        public void DiscardInput() => port.DiscardInput();
        public void Dispose() => port.Dispose();
    }
}
