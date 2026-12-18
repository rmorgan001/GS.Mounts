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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using GS.Mounts.Infrastructure.Transports;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A connection is only in another mount's way while its own mount's driver uses it.</summary>
public sealed class ConnectionClashTests : IDisposable
{
    private sealed class Schema(string id, bool usesPort) : IDriverSettingsSchema
    {
        private sealed class None(string id) : IDriverSettingsDescriptor
        {
            public string DriverId => id;
            public IReadOnlyList<DriverSettingField> Fields => [];
        }

        public string DriverId => id;
        public bool UsesPort => usesPort;
        public IDriverSettingsDescriptor Settings { get; } = new None(id);
        public void Validate(SlotSettings slot) { }
    }

    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private SettingsService Open() => new(_folder.Path, [new Schema("Simulator", false), new Schema("SkyWatcher", true)]);

    private static SlotSettings On(int slot, string driver, string port) => new()
    {
        Slot = slot, DriverId = driver,
        Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = port }
    };

    [Fact]
    public void A_port_kept_by_a_mount_on_a_driver_that_uses_none_can_be_taken_and_both_are_kept()
    {
        var settings = Open();
        settings.Save(On(1, "Simulator", "COM3"));

        settings.Save(On(6, "SkyWatcher", "COM3"));

        var again = Open();
        again.GetSlot(1).Transport!.FallbackPort.ShouldBe("COM3");
        again.GetSlot(6).Transport!.FallbackPort.ShouldBe("COM3");
        again.LoadMessages.ShouldBeEmpty();
    }

    [Fact]
    public void Two_mounts_may_be_saved_on_one_port_and_the_port_is_named_in_the_warning()
    {
        var settings = Open();
        settings.Save(On(1, "Simulator", "COM3"));
        settings.Save(On(6, "SkyWatcher", "COM3"));

        Should.NotThrow(() => settings.Save(On(1, "SkyWatcher", "COM3")));
        var drivers = new[] { new Schema("Simulator", false), new Schema("SkyWatcher", true) };
        SettingsValidator.SharedConnection(settings.GetSlot(1), [settings.GetSlot(6)], drivers)
            .ShouldBe("COM3 is also used by GS Mount 6, so only one of them can connect at a time");
        SettingsValidator.SharedConnection(settings.GetSlot(1), [], drivers).ShouldBeNull();
    }

    [Fact]
    public void A_mount_on_a_driver_that_uses_no_port_may_be_saved_while_holding_one_that_is_taken()
    {
        var settings = Open();
        settings.Save(On(6, "SkyWatcher", "COM3"));

        Should.NotThrow(() => settings.Save(On(1, "Simulator", "COM3")));
    }

    [Theory]
    [InlineData("USB", "VID_1A86&PID_7523", "A10KXYZ", 0x1A86, 0x7523, "A10KXYZ")]
    [InlineData("FTDIBUS", "VID_0403+PID_6001+A10KXYZA", "0000", 0x0403, 0x6001, "A10KXYZA")]
    public void A_USB_adapter_with_a_serial_number_is_known_by_it(
        string enumerator, string device, string instance, int vid, int pid, string serial)
    {
        UsbPorts.AdapterOf(enumerator, device, instance).ShouldBe(new UsbAdapter((ushort)vid, (ushort)pid, serial));
    }

    // Windows makes up an instance name, with ampersands in it, for an adapter that has no number of its own.
    [Theory]
    [InlineData("USB", "VID_1A86&PID_7523", "5&2a1b3c&0&2")]
    [InlineData("FTDIBUS", "VID_0403+PID_6001+6&1f2e&0&3", "0000")]
    [InlineData("USB", "ROOT_HUB30", "4&aaaa&0")]
    public void An_adapter_without_a_serial_number_is_not(string enumerator, string device, string instance)
    {
        UsbPorts.AdapterOf(enumerator, device, instance).ShouldBeNull();
    }
}
