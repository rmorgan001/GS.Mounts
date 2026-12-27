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
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A mount connects where a newer version of the program has left a pointing model or a frame.</summary>
public sealed class PointingModelNewerFileTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);
    private readonly ServerLifetime _lifetime;
    private readonly ITelescopeV4 _telescope;

    public PointingModelNewerFileTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _telescope = new Telescope1(new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = true });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private string Put(string name)
    {
        var root = (string)typeof(SessionHarness)
            .GetField("_folder", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_h)!;
        var folder = Directory.CreateDirectory(Path.Combine(root, "PointingModels", "Mount1")).FullName;
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, Newer);
        return path;
    }

    private const string Newer = """{ "SchemaVersion": 2 }""";

    [Fact]
    public void A_mount_with_a_newer_frame_connects_without_a_model_and_the_frame_is_as_it_was()
    {
        var frame = Put("frame.json");

        _telescope.Connected = true;

        _telescope.Connected.ShouldBeTrue();
        const string said = "The pointing frame was written by a newer version of GS.Mounts and is left as it is";
        _h.Alerts!.All().Where(a => a.Key == AlertCatalog.PointingModelFiles(1)).ShouldHaveSingleItem().Message
            .ShouldBe(said + ". The mount is connected without its pointing model");
        _h.Monitor.Entries.Select(e => e.Message).ShouldContain("The pointing model could not start: " + said);
        _h.Slots[1].Mount.PointingModel.ShouldBeNull();
        _telescope.Connected = false;
        File.ReadAllText(frame).ShouldBe(Newer);
        Directory.GetFileSystemEntries(Path.GetDirectoryName(frame)!).ShouldBe([frame]);
    }

    [Fact]
    public void A_newer_model_file_raises_the_alert_of_the_models_files()
    {
        var model = Put("Model 1a.json");

        _telescope.Connected = true;

        _h.Slots[1].Mount.PointingModel.ShouldNotBeNull();
        _h.Alerts!.All().Where(a => a.Key == AlertCatalog.PointingModelFiles(1)).ShouldHaveSingleItem().Message
            .ShouldBe("The pointing model file Model 1a.json was written by a newer version of GS.Mounts "
                      + "and is left as it is. The pointing model in use is a new, empty one, Model 1b");
        File.ReadAllText(model).ShouldBe(Newer);
    }
}
