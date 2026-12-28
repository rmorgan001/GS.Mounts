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
using System.Diagnostics;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Naming a program and telling whether it is still running (docs/specs/client-watchdog.md, Rule 3).</summary>
[Trait("Category", "Slow")]
public sealed class WindowsProcessTableTests
{
    private readonly WindowsProcessTable _table = new();

    [Fact]
    public void A_program_is_named_without_its_path_or_extension()
    {
        var me = _table.Identify(Environment.ProcessId).ShouldNotBeNull();

        me.Pid.ShouldBe(Environment.ProcessId);
        me.Name.ShouldBe(Path.GetFileNameWithoutExtension(Environment.ProcessPath));
        me.Name.ShouldNotContain("\\");
        _table.IsRunning(me).ShouldBeTrue();
    }

    [Fact]
    public void An_id_that_no_process_has_is_not_identified()
    {
        using var child = Child();
        var id = child.Id;
        End(child);

        _table.Identify(id).ShouldBeNull();
    }

    [Fact]
    public void A_running_child_is_running_and_an_ended_one_is_not()
    {
        using var child = Child();
        var identity = _table.Identify(child.Id).ShouldNotBeNull();

        _table.IsRunning(identity).ShouldBeTrue();
        End(child);

        _table.IsRunning(identity).ShouldBeFalse();
    }

    [Fact]
    public void The_same_id_with_another_start_time_is_another_process()
    {
        var me = _table.Identify(Environment.ProcessId).ShouldNotBeNull();

        _table.IsRunning(me with { StartTicks = me.StartTicks + 1 }).ShouldBeFalse();
    }

    [Fact]
    public void A_program_that_ends_with_the_code_259_has_ended()
    {
        // 259 is what Windows calls "still active", so a program ending with it cannot be told by its code.
        // This one runs until it is given a line, so it is still running however long this computer takes to look.
        using var child = Process.Start(new ProcessStartInfo("cmd", "/c \"set /p line= & exit 259\"")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true
        })!;
        // Closed whatever happens, which ends the child too.
        using var input = child.StandardInput;
        var identity = _table.Identify(child.Id).ShouldNotBeNull();
        _table.IsRunning(identity).ShouldBeTrue();

        input.WriteLine();
        child.WaitForExit(TimeSpan.FromSeconds(30)).ShouldBeTrue();

        child.ExitCode.ShouldBe(259);
        _table.IsRunning(identity).ShouldBeFalse();
    }

    private static Process Child() => Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1")
    {
        CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
    })!;

    // Only the child this test started.
    private static void End(Process child)
    {
        child.Kill();
        child.WaitForExit();
    }
}
