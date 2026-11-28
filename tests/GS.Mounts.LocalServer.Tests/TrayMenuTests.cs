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
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the tray menu does (spec sections 11.5, 13.3 and 15).</summary>
public sealed class TrayMenuTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly List<string> _asked = [];
    private bool _answer;

    public TrayMenuTests() => _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private readonly List<string> _opened = [];

    private TrayMenu Menu() => new(_h.Slots, _lifetime, question =>
    {
        _asked.Add(question);
        return _answer;
    }, _opened.Add, new Uri("http://127.0.0.1:5050/"));

    [Fact]
    public void Exit_with_nobody_connected_needs_no_confirmation()
    {
        Menu().Exit();

        _asked.ShouldBeEmpty();
        _lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
    }

    [Fact]
    public void Exit_asks_first_naming_the_connected_mounts()
    {
        _h.Configure(3);
        _h.Slots[1].Connect(1);
        _h.Slots[1].Connect(2);
        _h.Slots[3].Connect(3);

        Menu().Exit();

        var question = _asked.ShouldHaveSingleItem();
        question.ShouldContain("GS Mount 1: 2 clients");
        question.ShouldContain("GS Mount 3: 1 client");
        question.ShouldNotContain("GS Mount 2");
        _lifetime.ShutdownRequested.IsSet.ShouldBeFalse();
        _h.Slots[1].IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void A_confirmed_exit_stops_the_mounts_and_shuts_down()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Command(layer => layer.MoveAxis(Axis.Axis1, 1));
        _answer = true;

        Menu().Exit();

        _h.Slots[1].Mount.Layer.Slewing.ShouldBeFalse();
        _lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
    }

    [Fact]
    public void Open_UI_opens_the_overview()
    {
        Menu().OpenUi();

        _opened.ShouldBe(["http://127.0.0.1:5050/"]);
    }

    [Fact]
    public void Each_mounts_setup_can_be_opened()
    {
        Menu().OpenSetup(3);

        _opened.ShouldBe(["http://127.0.0.1:5050/mount/3/setup"]);
    }

    [Fact]
    public void Stop_all_stops_every_mount()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Command(layer => layer.MoveAxis(Axis.Axis1, 1));
        _answer = true;

        Menu().StopAll();

        _h.Slots[1].Mount.Layer.Slewing.ShouldBeFalse();
        _lifetime.ShutdownRequested.IsSet.ShouldBeFalse();
    }
}
