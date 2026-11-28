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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Defaults and behaviour that the specification fixes on the shared contracts.</summary>
public sealed class ContractTests
{
    [Fact] // sections 10, 12 and 14.1
    public void A_new_slot_starts_unconfigured_with_the_specified_defaults()
    {
        var slot = new SlotSettings { Slot = 1 };

        slot.IsConfigured.ShouldBeFalse();
        slot.PollIntervalActiveMs.ShouldBe(50);
        slot.PollIntervalIdleMs.ShouldBe(250);
        slot.AllowRawCommands.ShouldBeFalse();
        slot.Park.AtPark.ShouldBeFalse();
        slot.Park.TrackAfterUnpark.ShouldBeTrue();
        slot.SyncLimitDegrees.ShouldBe(30);
        slot.ControlMode.ShouldBe(ControlMode.AscomOnly);
        slot.DriverSettings.Count.ShouldBe(0);
    }

    [Fact]
    public void A_slot_with_a_driver_is_configured() =>
        new SlotSettings { Slot = 2, DriverId = "Simulator" }.IsConfigured.ShouldBeTrue();

    [Fact]
    public void There_are_six_slots() => SlotSettings.SlotCount.ShouldBe(6);

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void Slot_numbers_outside_the_range_are_refused(int number) =>
        Should.Throw<ArgumentOutOfRangeException>(() => new SlotSettings { Slot = number });

    [Fact] // section 14.1: LAN access is off and polls are not logged unless chosen
    public void Server_defaults_are_local_and_quiet()
    {
        var server = new ServerSettings { KestrelPort = 5000 };

        server.Language.ShouldBe("en-US");
        server.LanEnabled.ShouldBeFalse();
        server.Logging.LogPolls.ShouldBeFalse();
        server.Logging.LogSession.ShouldBeTrue();
        server.Logging.StartMonitor.ShouldBeFalse();
    }

    [Fact] // section 7.2: the link thread must never run a waiter's continuation
    public async Task Completing_a_request_does_not_run_the_waiter_on_the_completing_thread()
    {
        var request = Request();
        var completingThread = 0;
        var waiter = Task.Run(async () =>
        {
            await request.Done.Task;
            return Environment.CurrentManagedThreadId;
        });
        var link = new Thread(() =>
        {
            completingThread = Environment.CurrentManagedThreadId;
            request.Done.SetResult(new MountResponse(request.Seq, ReplyStatus.Ok, []));
        });
        link.Start();
        link.Join();

        (await waiter).ShouldNotBe(completingThread);
        request.Done.Task.CreationOptions.ShouldBe(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [Fact]
    public void Only_a_valid_frame_counts_as_ok()
    {
        new MountResponse(1, ReplyStatus.Ok, []).IsOk.ShouldBeTrue();
        new MountResponse(1, ReplyStatus.DeviceError, []).IsOk.ShouldBeFalse();
    }

    private static MountRequest Request() => new(
        1, Lane.Normal, ":j1\r"u8.ToArray(), new ResponseSpec("=!"u8.ToArray(), (byte)'\r'),
        RetryPolicy.None, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(25), RequestKind.Poll);
}
