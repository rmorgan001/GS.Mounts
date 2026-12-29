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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>The name of who asked, held for the calls made on one thread.</summary>
public sealed class CallerTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public void With_nobody_named_it_is_the_server() => Caller.Now.ShouldBe("Server");

    [Fact]
    public void A_name_is_held_until_it_is_let_go_and_a_nested_one_comes_back_to_the_outer()
    {
        using (Caller.Named("Page"))
        {
            Caller.Now.ShouldBe("Page");
            using (Caller.Named("Spiral")) Caller.Now.ShouldBe("Spiral");
            Caller.Now.ShouldBe("Page");
        }

        Caller.Now.ShouldBe("Server");
    }

    [Fact]
    public void A_call_that_fails_lets_go_of_its_name()
    {
        Should.Throw<InvalidOperationException>(() =>
        {
            using (Caller.Named("Ascom|7")) throw new InvalidOperationException();
        });

        Caller.Now.ShouldBe("Server");
    }

    [Fact]
    public void Letting_go_twice_leaves_a_later_name_alone()
    {
        var first = Caller.Named("Ascom|1");
        first.Dispose();
        using (Caller.Named("Ascom|2"))
        {
            first.Dispose();

            Caller.Now.ShouldBe("Ascom|2");
        }
    }

    // A slew runs on a thread of its own and goes on after the call that started it.
    [Fact]
    public async Task Work_started_inside_does_not_take_the_name_with_it()
    {
        Task<string> thread, pooled;
        using (Caller.Named("Ascom|7"))
        {
            thread = Task.Factory.StartNew(() => Caller.Now, CancellationToken.None, TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            pooled = Task.Run(() => Caller.Now);
            // Not waited for here: a wait may run the work on this very thread.
            SpinWait.SpinUntil(() => thread.IsCompleted && pooled.IsCompleted, Limit).ShouldBeTrue();
            Caller.Now.ShouldBe("Ascom|7");
        }

        (await thread).ShouldBe("Server");
        (await pooled).ShouldBe("Server");
    }

    // Two threads made to take turns: each has named itself before either reads its name.
    [Fact]
    public void Two_clients_at_once_each_have_their_own_name()
    {
        const int rounds = 200;
        using var together = new Barrier(2);
        var wrong = 0;
        var threads = new[] { "Ascom|1", "Ascom|2" }.Select(name => new Thread(() =>
        {
            for (var i = 0; i < rounds; i++)
            {
                using (Caller.Named(name))
                {
                    if (!together.SignalAndWait(Limit) || Caller.Now != name) Interlocked.Increment(ref wrong);
                }
                if (!together.SignalAndWait(Limit) || Caller.Now != "Server") Interlocked.Increment(ref wrong);
            }
        })).ToArray();

        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();

        wrong.ShouldBe(0);
    }
}
