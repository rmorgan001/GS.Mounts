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
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The dialog for an emergency all stop: it is opened by a long hold, and cancels itself.</summary>
public sealed class EmergencyPromptTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 21, 0, 0, TimeSpan.Zero));

    [Fact]
    public void It_is_shut_to_start_with_and_open_after_the_hold()
    {
        var prompt = new EmergencyPrompt(_time);
        prompt.IsOpen.ShouldBeFalse();

        prompt.Open();

        prompt.IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void It_cancels_itself_after_ten_seconds_and_not_before()
    {
        var prompt = new EmergencyPrompt(_time);
        prompt.Open();

        _time.Advance(TimeSpan.FromSeconds(9.9));
        prompt.IsOpen.ShouldBeTrue();
        _time.Advance(TimeSpan.FromSeconds(0.2));

        prompt.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void Cancel_shuts_it_and_it_can_be_opened_again()
    {
        var prompt = new EmergencyPrompt(_time);
        prompt.Open();

        prompt.Cancel();
        prompt.IsOpen.ShouldBeFalse();
        prompt.Open();

        prompt.IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void A_second_hold_while_it_is_open_starts_the_ten_seconds_again()
    {
        var prompt = new EmergencyPrompt(_time);
        prompt.Open();
        _time.Advance(TimeSpan.FromSeconds(8));

        prompt.Open();
        _time.Advance(TimeSpan.FromSeconds(8));

        prompt.IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void Confirming_shuts_it_and_says_it_was_open()
    {
        var prompt = new EmergencyPrompt(_time);

        prompt.Confirm().ShouldBeFalse();
        prompt.Open();
        prompt.Confirm().ShouldBeTrue();

        prompt.IsOpen.ShouldBeFalse();
        // A late tap on the button after the ten seconds is not a confirmation.
        prompt.Open();
        _time.Advance(TimeSpan.FromSeconds(11));
        prompt.Confirm().ShouldBeFalse();
    }

    // A finger coming down for one of its buttons just as it goes lands on the pad beneath.
    [Fact]
    public void The_pad_beneath_is_quiet_while_it_is_on_show_and_for_a_moment_after_it_has_gone_by_itself()
    {
        var prompt = new EmergencyPrompt(_time);
        prompt.PadQuiet.ShouldBeFalse();
        prompt.Open();
        prompt.PadQuiet.ShouldBeTrue();

        _time.Advance(EmergencyPrompt.Timeout + TimeSpan.FromMilliseconds(100));
        prompt.IsOpen.ShouldBeFalse();
        prompt.PadQuiet.ShouldBeTrue();
        _time.Advance(EmergencyPrompt.Quiet - TimeSpan.FromMilliseconds(50));
        prompt.PadQuiet.ShouldBeTrue();

        _time.Advance(TimeSpan.FromMilliseconds(100));
        prompt.PadQuiet.ShouldBeFalse();
    }

    [Fact]
    public void Shut_by_one_of_its_own_buttons_the_pad_is_the_pad_again_at_once()
    {
        var prompt = new EmergencyPrompt(_time);
        prompt.Open();
        prompt.Cancel();
        prompt.PadQuiet.ShouldBeFalse();

        prompt.Open();
        prompt.Confirm().ShouldBeTrue();
        prompt.PadQuiet.ShouldBeFalse();
    }

    [Fact]
    public void Opened_again_and_shut_by_its_button_an_earlier_going_by_itself_is_forgotten()
    {
        var prompt = new EmergencyPrompt(_time);
        prompt.Open();
        _time.Advance(TimeSpan.FromSeconds(11));
        prompt.PadQuiet.ShouldBeTrue();

        prompt.Open();
        prompt.Cancel();

        prompt.PadQuiet.ShouldBeFalse();
    }
}
