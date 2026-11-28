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
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Every stop button but the pad's Abort asks first.</summary>
public sealed class StopConfirmTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly List<string> _asked = [];
    private bool _answer;

    public StopConfirmTests() => _lifetime = new(_h.Clock, false, () => false, () => null, () => { });

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    // ---- The pages -------------------------------------------------------------------------------------

    [Fact]
    public async Task Nothing_happens_until_the_question_is_answered_yes()
    {
        var stopped = 0;
        var view = new ConfirmViewModel(() => { stopped++; return Task.CompletedTask; });

        view.Ask();
        view.Asking.ShouldBeTrue();
        stopped.ShouldBe(0);

        await view.ConfirmAsync();

        stopped.ShouldBe(1);
        view.Asking.ShouldBeFalse();
    }

    [Fact]
    public async Task No_leaves_things_as_they_are()
    {
        var stopped = 0;
        var view = new ConfirmViewModel(() => { stopped++; return Task.CompletedTask; });
        view.Ask();

        view.Cancel();
        await view.ConfirmAsync(); // a late click on a dialog already closed

        view.Asking.ShouldBeFalse();
        stopped.ShouldBe(0);
    }

    // Two clicks before the page has caught up must not send two stops.
    [Fact]
    public async Task Yes_acts_once()
    {
        var stopped = 0;
        var release = new TaskCompletionSource();
        var view = new ConfirmViewModel(async () => { stopped++; await release.Task; });
        view.Ask();

        var first = view.ConfirmAsync();
        var second = view.ConfirmAsync();
        release.SetResult();
        await Task.WhenAll(first, second);

        stopped.ShouldBe(1);
    }

    // ---- The tray --------------------------------------------------------------------------------------

    private TrayMenu Menu() => new(_h.Slots, _lifetime, question =>
    {
        _asked.Add(question);
        return _answer;
    }, _ => { }, null);

    [Fact]
    public void The_trays_STOP_ALL_asks_and_does_nothing_if_declined()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Command(layer => layer.MoveAxis(Axis.Axis1, 1));

        Menu().StopAll();

        _asked.ShouldHaveSingleItem().ShouldBe("Stop all mounts?");
        _h.Slots[1].Mount.Layer.Slewing.ShouldBeTrue();

        _answer = true;
        Menu().StopAll();
        _h.Slots[1].Mount.Layer.Slewing.ShouldBeFalse();
    }

    // The question Exit already asks covers the stop that goes with it.
    [Fact]
    public void Exit_asks_only_once()
    {
        _h.Slots[1].Connect(1);
        _answer = true;

        Menu().Exit();

        _asked.ShouldHaveSingleItem().ShouldContain("exit", Case.Insensitive);
        _lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
    }
}
