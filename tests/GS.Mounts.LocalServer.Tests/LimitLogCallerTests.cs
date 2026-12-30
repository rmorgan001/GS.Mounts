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
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Gamepad;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Gamepad;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The log's line on a stop at a limit names who asked for what was moving the mount.</summary>
public sealed class LimitLogCallerTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;

    public LimitLogCallerTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _h.Configure(1);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ISlotDirectory Directory => new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor);

    // The mount is told that it stands half a degree past a limit, so nothing here waits for the sky.
    private void StandPastTheWesternLimit() =>
        _h.Session().Mount.Layer.ReSyncToPark(new AxisPosition(200.5, 160));

    private void IsNamed(string caller)
    {
        SessionHarness.Until(() => _h.Monitor.Records.Any(r => r.Method == "LimitStop"), "the line on the limit");
        var line = _h.Monitor.Records.Single(r => r.Method == "LimitStop");
        (line.Type, line.Device, line.Category).ShouldBe(
            (MonitorType.Warning, MonitorDevice.Server, MonitorCategory.Server));
        line.Message.ShouldStartWith("Limit: west hour angle passed | ");
        line.Message.ShouldEndWith($" | By: Tracking | Asked: {caller} | Done: stopped");
    }

    [Theory]
    [InlineData("Page")]
    [InlineData("Phone")]
    [InlineData("Gamepad")]
    public void Tracking_switched_on_at_a_panel_names_which_it_was(string caller)
    {
        IMountPanel panel = caller switch
        {
            "Phone" => Directory.PhonePanel(1),
            "Gamepad" => Directory.GamepadPanel(1),
            _ => Directory.Panel(1)
        };
        panel.Connect();
        StandPastTheWesternLimit();

        panel.SetTracking(true);

        IsNamed(caller);
    }

    [Fact]
    public void Tracking_switched_on_by_an_ASCOM_client_names_it()
    {
        var telescope = new Telescope1(new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        ITelescopeV4 client = telescope;
        client.Connected = true;
        StandPastTheWesternLimit();

        client.Tracking = true;

        IsNamed($"Ascom|{telescope.InstanceId}");
        GC.KeepAlive(telescope);
    }

    private sealed class Pad : IGamepadDevice
    {
        public HashSet<string> Held { get; set; } = [];

        public IReadOnlyList<string> Devices() => ["Pad one"];

        public IReadOnlySet<string> Read(string? device) => new HashSet<string>(Held);
    }

    [Fact]
    public async Task The_gamepad_drives_a_panel_of_its_own()
    {
        _h.Session().Connect(1);
        StandPastTheWesternLimit();
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            GamepadOn = true, GamepadMount = 1, GamepadButtons = new() { [nameof(GamepadAction.Tracking)] = "Button 2" }
        });
        var pad = new Pad { Held = ["Button 2"] };
        using var controller = new GamepadController(_h.Settings, Directory, pad);

        await controller.PollAsync();

        IsNamed("Gamepad");
    }
}
