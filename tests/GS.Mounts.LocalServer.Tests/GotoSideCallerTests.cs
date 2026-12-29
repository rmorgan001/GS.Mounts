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
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Api.Contracts;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The session log names who asked for each GoTo, flip and question (docs/specs/goto-side.md).</summary>
public sealed class GotoSideCallerTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;

    public GotoSideCallerTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        // A quick simulator, so that the slews take little time.
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 }
        });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ComContext Context(IMonitor? monitor = null) =>
        new(_lifetime, _h.Slots, monitor ?? _h.Monitor, _h.Settings, _h.Clock);

    private PointingLayer Layer => _h.Session().Mount.Layer;

    // Short of the meridian with the counterweight down, tracking: a flip is allowed there.
    private EquatorialCoordinates StandNearTheMeridian()
    {
        Layer.Tracking = true;
        Layer.ReSyncToPark(new AxisGeometry(Layer.Options.Geometry).PrimaryFromHourAngle(-0.5, 40));
        return new(Angles.Normalize24(Layer.SiderealTimeHours + 0.4), 40);
    }

    private void Arrived() => SessionHarness.Until(() => !Layer.Slewing, "the slew to end", 90);

    private string[] Lines()
    {
        var lines = _h.Monitor.Records.Where(record => record.Method == "GotoSideDecision").ToArray();
        // Where the session log takes them from.
        lines.ShouldAllBe(line => line.Type == MonitorType.Information && line.Device == MonitorDevice.Server);
        return [.. lines.Select(line => line.Message)];
    }

    // The kind of a line and who asked. A caller may be of two parts.
    private static (string Kind, string Caller) Who(string line)
    {
        string Between(string from, string to)
        {
            var start = line.IndexOf(from, StringComparison.Ordinal) + from.Length;
            return line[start..line.IndexOf(to, start, StringComparison.Ordinal)];
        }

        return (Between("|Kind|", "|"), Between("|Caller|", "|Asked|"));
    }

    [Fact]
    public void Each_ASCOM_client_is_named_by_its_instance_number()
    {
        var context = Context();
        var (one, two) = (new Telescope1(context), new Telescope1(context));
        ITelescopeV4 first = one, second = two;
        first.Connected = second.Connected = true;
        var target = StandNearTheMeridian();

        first.DestinationSideOfPier(target.RightAscensionHours, target.DeclinationDegrees);
        second.SlewToCoordinatesAsync(target.RightAscensionHours, target.DeclinationDegrees);
        Arrived();
        first.SideOfPier = first.SideOfPier == ASCOM.DeviceInterface.PierSide.pierEast
            ? ASCOM.DeviceInterface.PierSide.pierWest
            : ASCOM.DeviceInterface.PierSide.pierEast;
        Arrived();

        one.InstanceId.ShouldNotBe(two.InstanceId);
        Lines().Select(Who).ShouldBe(
        [
            ("Question", $"Ascom|{one.InstanceId}"), ("GoTo", $"Ascom|{two.InstanceId}"),
            ("Flip", $"Ascom|{one.InstanceId}")
        ]);
        Caller.Now.ShouldBe("Server");
        GC.KeepAlive(one);
        GC.KeepAlive(two);
    }

    [Fact]
    public void The_page_and_its_spiral_are_named_apart()
    {
        var panel = new SlotDirectory(_h.Slots, _h.Settings).Panel(1);
        panel.Connect();
        var target = StandNearTheMeridian();

        panel.WouldFlip(target).ShouldBeFalse();
        panel.Slew(target);
        Arrived();
        panel.SlewKeepingSide(target);
        Arrived();
        panel.FlipSideOfPier();
        Arrived();

        Lines().Select(Who).ShouldBe([("GoTo", "Page"), ("GoTo", "Spiral"), ("Flip", "Page")]);
        Lines().Select(line => line.EndsWith("|Flags|SpiralKeepSide", StringComparison.Ordinal))
            .ShouldBe([false, true, false]);
        Caller.Now.ShouldBe("Server");
    }

    [Fact]
    public async Task The_drift_alignment_is_named()
    {
        _h.Session().Connect(1);
        var target = StandNearTheMeridian();

        await new SessionDriftMount(_h.Session(), _ => 0).SlewTo(target).WaitAsync(TimeSpan.FromSeconds(60));

        Who(Lines().ShouldHaveSingleItem()).ShouldBe(("GoTo", "Drift"));
        Caller.Now.ShouldBe("Server");
    }

    // The mount API has no GoTo or flip. What it does is done under its name all the same.
    [Fact]
    public void A_client_of_the_mount_API_is_named_as_one()
    {
        var monitor = new NamingMonitor();
        var api = new MountApi1(Context(monitor));

        ((IMountApi)api).Connect();

        monitor.Callers.ShouldNotBeEmpty();
        monitor.Callers.ShouldAllBe(caller => caller == $"Api|{api.InstanceId}");
        Caller.Now.ShouldBe("Server");
        GC.KeepAlive(api);
    }

    // Who is named as the calls of a client are logged.
    private sealed class NamingMonitor : IMonitor
    {
        public ConcurrentQueue<string> Callers { get; } = new();

        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => true;

        public void Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            [CallerMemberName] string method = "") => Callers.Enqueue(Caller.Now);

        public void Pulse(PulseEntry pulse)
        {
        }

        public void Chart(int slot, string chart, IReadOnlyList<string> lines)
        {
        }
    }
}
