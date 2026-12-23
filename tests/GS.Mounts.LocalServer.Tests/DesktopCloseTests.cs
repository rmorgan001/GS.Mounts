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
using System.IO.Pipes;
using System.Text;
using GS.Mounts.Desktop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A server that closes takes the desktop window showing its pages with it.</summary>
public sealed class DesktopCloseTests
{
    private static readonly Uri Server = new("http://localhost:5050/");

    [Fact]
    public async Task The_window_is_told_over_the_pipe_it_listens_on()
    {
        // A name of its own: a window really running on this computer must not hear the test.
        var name = "gs-test-" + Guid.NewGuid().ToString("N");
        await using var window = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var heard = Task.Run(async () =>
        {
            await window.WaitForConnectionAsync();
            using var reader = new StreamReader(window, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        });

        ServerWindow.Tell(Server, name);

        ServerWindow.ClosedServer(await heard.WaitAsync(TimeSpan.FromSeconds(10))).ShouldBe(Server);
    }

    [Fact]
    public void With_no_window_there_is_nothing_to_tell_and_nothing_to_wait_for()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();

        ServerWindow.Tell(Server, "gs-test-" + Guid.NewGuid().ToString("N"));

        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(3));
    }

    // What a second launch sends is an address, and is not to close anything.
    [Fact]
    public void An_address_to_show_is_not_news_of_a_closing()
    {
        ServerWindow.ClosedServer("http://localhost:5050/mount/1").ShouldBeNull();
        ServerWindow.ClosedServer("").ShouldBeNull();
    }

    [Theory]
    [InlineData("http://localhost:5050", true)]
    [InlineData("http://127.0.0.1:5050", true)]
    [InlineData("http://[::1]:5050", true)]
    [InlineData("http://localhost:5051", false)]
    [InlineData("http://otherpc:5050", false)]
    [InlineData("http://192.0.2.7:5050", false)]
    public void Only_a_window_showing_this_computers_server_on_that_port_closes(string showing, bool closes) =>
        ServerWindow.Shows(new Uri(showing), Server).ShouldBe(closes);

    [Fact]
    public void This_computers_name_is_this_computer() =>
        ServerWindow.Shows(new Uri($"http://{Environment.MachineName}:5050"), Server).ShouldBeTrue();

    [Fact]
    public void The_server_tells_the_window_as_it_ends_but_not_when_it_is_to_start_again()
    {
        // Only once the web server has stopped: a window that closed while it was stopping left a page to be drawn by a
        // server already taken apart, which was logged as an error.
        var server = Source("GS.Mounts.LocalServer", "Hosting", "Server.cs");
        var stopped = server.IndexOf("ui?.DisposeAsync()", StringComparison.Ordinal);
        stopped.ShouldBeGreaterThan(0);
        server.IndexOf("if (ui is not null && !lifetime.RestartRequested) ServerWindow.Tell(ui.Address);", StringComparison.Ordinal)
            .ShouldBeGreaterThan(stopped);
        Source("GS.Mounts.Desktop", "MainWindow.axaml.cs").ShouldContain("ServerWindow.ClosedServer(");
        Source("GS.Mounts.Desktop", "SingleInstance.cs").ShouldContain("ServerWindow.PipeName");
    }

    // The server project has parts for Debug builds only; a release build needs this file just as much.
    [Fact]
    public void The_shared_file_is_compiled_into_the_server_in_every_configuration()
    {
        var shared = System.Xml.Linq.XDocument.Parse(Source("GS.Mounts.LocalServer", "GS.Mounts.LocalServer.csproj"))
            .Descendants("Compile").Single(c => c.Attribute("Include")!.Value.EndsWith("ServerWindow.cs", StringComparison.Ordinal));

        shared.AncestorsAndSelf().Select(e => e.Attribute("Condition")?.Value).ShouldAllBe(c => c == null);
    }

    private static string Source(params string[] path)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine([root, "src", .. path]));
    }
}
