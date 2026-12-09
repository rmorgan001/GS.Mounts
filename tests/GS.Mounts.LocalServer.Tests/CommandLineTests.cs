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
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Spec section 11.2.</summary>
public sealed class CommandLineTests
{
    [Fact]
    public void Started_at_sign_in_it_opens_nothing() =>
        CommandLine.Parse(["/atlogin"]).OpenNothing.ShouldBeTrue();

    [Fact]
    public void A_restart_opens_nothing() =>
        CommandLine.Parse(["/noopen"]).OpenNothing.ShouldBeTrue();

    [Fact]
    public void The_sign_in_entry_runs_the_server_quietly() =>
        WindowsStartup.Command(@"C:\Program Files\GreenSwamp Mounts\GS.Mounts.LocalServer.exe")
            .ShouldBe("\"C:\\Program Files\\GreenSwamp Mounts\\GS.Mounts.LocalServer.exe\" /atlogin");

    [Fact]
    public void Started_by_hand_it_runs()
    {
        var line = CommandLine.Parse([]);

        line.ShouldBe(new CommandLine(ServerAction.Run));
    }

    [Theory]
    [InlineData("-Embedding")]
    [InlineData("/Embedding")]
    [InlineData("/embedding")]
    public void COM_starts_it_embedded(string argument) =>
        CommandLine.Parse([argument]).ShouldBe(new CommandLine(ServerAction.Run) { Embedding = true });

    [Theory]
    [InlineData("/register", ServerAction.Register)]
    [InlineData("-regserver", ServerAction.Register)]
    [InlineData("/unregister", ServerAction.Unregister)]
    [InlineData("-UnregServer", ServerAction.Unregister)]
    [InlineData("/registeruser", ServerAction.RegisterUser)]
    [InlineData("/unregisteruser", ServerAction.UnregisterUser)]
    public void Registration_arguments(string argument, ServerAction action) =>
        CommandLine.Parse([argument]).Action.ShouldBe(action);

    [Fact]
    public void Unprofile_accompanies_unregister() =>
        CommandLine.Parse(["/unregister", "/unprofile"])
            .ShouldBe(new CommandLine(ServerAction.Unregister) { Unprofile = true });

    [Theory]
    [InlineData("/en", "en-US")]
    [InlineData("/de", "de-DE")]
    [InlineData("/fr", "fr-FR")]
    [InlineData("/it", "it-IT")]
    [InlineData("-zh", "zh-CN")]
    public void A_language_can_be_given(string argument, string language) =>
        CommandLine.Parse(["/register", argument]).Language.ShouldBe(language);

    // A mistyped switch must not start a server.
    [Theory]
    [InlineData("/regsiter")]
    [InlineData("register")]
    public void An_unknown_argument_is_refused(string argument) =>
        Should.Throw<ArgumentException>(() => CommandLine.Parse([argument])).Message.ShouldContain(argument);

    [Fact]
    public void Only_one_action_can_be_asked_for() =>
        Should.Throw<ArgumentException>(() => CommandLine.Parse(["/register", "/unregister"]));
}
