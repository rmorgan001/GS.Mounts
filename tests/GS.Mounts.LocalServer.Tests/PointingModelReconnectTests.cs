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
using System.Reflection;
using System.Text.Json;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A mount that connects again while the pointing model of its last connection is still at work: the worker was at a
/// long fit when the mount disconnected, and outlasted the wait for it.
/// </summary>
public sealed class PointingModelReconnectTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;
    private readonly ManualResetEventSlim _free = new();

    public PointingModelReconnectTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _free.Set();
        _lifetime.Dispose();
        _h.Dispose();
    }

    private const BindingFlags Inside = BindingFlags.NonPublic | BindingFlags.Instance;

    private string Folder => (string)typeof(SessionHarness).GetField("_folder", Inside)!.GetValue(_h)!;

    // The frame as saved. A save swaps the file in, and a worker may be saving: a read that meets that is made again,
    // and the file is opened so as not to be in the way of the swap.
    private JsonElement SavedFrame()
    {
        var path = Path.Combine(Folder, "PointingModels", "Mount1", "frame.json");
        JsonElement? read = null;
        SessionHarness.Until(() =>
        {
            try
            {
                using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                read = JsonDocument.Parse(stream).RootElement.Clone();
                return true;
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                return false;
            }
        }, "the saved frame to be read");
        return read!.Value;
    }

    [Fact]
    public async Task A_mount_connected_again_while_its_last_model_is_still_at_a_fit_has_its_files_to_itself()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = true });
        ITelescopeV4 telescope = new Telescope1(_context);
        telescope.Connected = true;
        var before = _h.Slots[1].Mount.PointingModel!;
        await before.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        // The wait of the dispose runs out at once, as it does after ten seconds of a long fit.
        typeof(PointingModelService).GetProperty("StopWait", Inside)!.SetValue(before, TimeSpan.Zero);
        using var busy = new ManualResetEventSlim();
        // The worker is held as a long fit would hold it. The hold has an end, so that a failed test leaves none held.
        before.Configure(options =>
        {
            busy.Set();
            _free.Wait(TimeSpan.FromMinutes(2));
            return options;
        });
        busy.Wait(Limit).ShouldBeTrue("the worker did not take the event that holds it");

        // The disconnect queues the save of the frame as left in order behind the fit, and does not wait for it.
        telescope.Connected = false;
        telescope.Connected = true;
        var now = _h.Slots[1].Mount.PointingModel!;
        now.ShouldNotBeSameAs(before);
        await now.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        var frame = now.Result!.FrameId;

        _free.Set();
        ((bool)typeof(PointingModelService).GetMethod("WorkerEnded", Inside)!.Invoke(before, [Limit])!)
            .ShouldBeTrue("the worker of the last connection did not end");

        // It ended at the save that was queued for it, and the log says so. Its save would have put the frame of the
        // last connection, marked as left in order, over that of the mount as connected now. The frame alone does not
        // show that: the new service saves its own again at its first read of the position.
        // As a warning: work was lost, and the frame is uncertain for it.
        _h.Monitor.Entries.Count(e => e.Message.Contains("stopped with work unsaved")
                                      && e.Type == MonitorType.Warning).ShouldBe(1);
        var saved = SavedFrame();
        saved.GetProperty("FrameId").GetGuid().ShouldBe(frame);
        saved.GetProperty("CleanExit").GetBoolean().ShouldBeFalse(
            "the worker of the last connection saved its frame over that of the present one");
        GC.KeepAlive(telescope);
    }
}
