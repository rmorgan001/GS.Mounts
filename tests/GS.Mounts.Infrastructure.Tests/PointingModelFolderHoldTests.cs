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
using GS.Mounts.Infrastructure.PointingModel;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Which service may read and write a mount's folder of pointing model files. No file is touched.</summary>
public sealed class PointingModelFolderHoldTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    // A folder of this test alone: the holds of a folder are shared by everything in the process that names it.
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pmh-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Only_the_one_that_took_the_folder_last_may_use_it()
    {
        var first = new PointingModelFolderHold(_folder);
        var second = new PointingModelFolderHold(_folder);
        Should.Throw<PointingModelFolderTakenException>(() => first.Enter());

        first.Take(Limit).ShouldBeTrue();
        first.Enter().Dispose();
        first.Lost.ShouldBeFalse();
        second.Lost.ShouldBeFalse();

        second.Take(Limit).ShouldBeTrue();
        second.Enter().Dispose();
        first.Lost.ShouldBeTrue();
        Should.Throw<PointingModelFolderTakenException>(() => first.Enter());

        // The first does not get the folder back when the second has done with it.
        second.Release();
        first.Lost.ShouldBeTrue();
        Should.Throw<PointingModelFolderTakenException>(() => first.Enter());
    }

    [Fact]
    public void The_same_folder_named_another_way_is_the_same_folder()
    {
        var first = new PointingModelFolderHold(_folder);
        var second = new PointingModelFolderHold(Path.Combine(_folder, "deleted", "..") + Path.DirectorySeparatorChar);
        var other = new PointingModelFolderHold(_folder + "-other");
        first.Take(Limit).ShouldBeTrue();

        other.Take(Limit).ShouldBeTrue();
        first.Lost.ShouldBeFalse();
        second.Take(Limit).ShouldBeTrue();
        first.Lost.ShouldBeTrue();
    }

    [Fact]
    public void A_folder_is_not_taken_in_the_middle_of_a_write()
    {
        var first = new PointingModelFolderHold(_folder);
        var second = new PointingModelFolderHold(_folder);
        first.Take(Limit).ShouldBeTrue();
        using var inWrite = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        var ended = false;
        var taken = false;
        var endedWhenTaken = false;
        var writer = new Thread(() =>
        {
            using (first.Enter())
            using (first.Enter()) // a run of writes has the single ones inside it
            {
                inWrite.Set();
                free.Wait(TimeSpan.FromSeconds(60));
                Volatile.Write(ref ended, true);
            }
        }) { IsBackground = true };
        var taker = new Thread(() =>
        {
            Volatile.Write(ref taken, second.Take(TimeSpan.FromMinutes(5)));
            Volatile.Write(ref endedWhenTaken, Volatile.Read(ref ended));
        }) { IsBackground = true };
        writer.Start();
        inWrite.Wait(Limit).ShouldBeTrue("the write did not begin");

        taker.Start();
        // Either it waits for the write, or it did not wait and has the folder.
        SpinWait.SpinUntil(() => second.Awaited || !taker.IsAlive, Limit)
            .ShouldBeTrue("the taker did not come to the folder");
        first.Lost.ShouldBeFalse();
        free.Set();
        taker.Join(Limit).ShouldBeTrue("the folder was not taken once the write had ended");
        writer.Join(Limit).ShouldBeTrue();

        Volatile.Read(ref taken).ShouldBeTrue();
        Volatile.Read(ref endedWhenTaken).ShouldBeTrue("the folder was taken with a write under way");
        first.Lost.ShouldBeTrue();
        second.Awaited.ShouldBeFalse();
    }

    [Fact]
    public void A_folder_whose_write_does_not_end_in_the_wait_is_not_taken()
    {
        var first = new PointingModelFolderHold(_folder);
        var second = new PointingModelFolderHold(_folder);
        first.Take(Limit).ShouldBeTrue();
        using var inWrite = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        var writer = new Thread(() =>
        {
            using (first.Enter())
            {
                inWrite.Set();
                free.Wait(TimeSpan.FromSeconds(60));
            }
        }) { IsBackground = true };
        writer.Start();
        inWrite.Wait(Limit).ShouldBeTrue("the write did not begin");

        try
        {
            second.Take(TimeSpan.Zero).ShouldBeFalse();
            first.Lost.ShouldBeFalse();
            second.Lost.ShouldBeFalse();
        }
        finally
        {
            free.Set();
            writer.Join(Limit);
        }

        first.Enter().Dispose();
        Should.Throw<PointingModelFolderTakenException>(() => second.Enter());
    }
}
