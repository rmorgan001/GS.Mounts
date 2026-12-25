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
using System.Runtime.ExceptionServices;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary>A file held for a moment by another program, as an antivirus or a backup holds one.</summary>
public static class HeldFile
{
    /// <summary>
    /// How often a test may show that a file held for a moment is waited for. The wait under test is about a second
    /// of real time, and a busy computer can keep the test from letting go for longer than that.
    /// </summary>
    public const int Goes = 5;

    /// <summary>
    /// Runs the work on a thread of its own with the file held, and lets go when the work is seen to wait: it has
    /// found the file held and is between one try and the next. No length of time is trusted to be long enough for
    /// the work to have begun, nor short enough for it not to have given up.
    /// </summary>
    /// <returns>What the work returned. What it threw is thrown again.</returns>
    public static T LetGoOnceWaitedFor<T>(string file, FileShare share, Func<T> work)
    {
        T result = default!;
        ExceptionDispatchInfo? thrown = null;
        var worker = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception e)
            {
                thrown = ExceptionDispatchInfo.Capture(e);
            }
        });
        using (new FileStream(file, FileMode.Open, FileAccess.Read, share))
        {
            worker.Start();
            SpinWait.SpinUntil(
                () => !worker.IsAlive || (worker.ThreadState & ThreadState.WaitSleepJoin) != 0,
                TimeSpan.FromSeconds(30)).ShouldBeTrue("the work neither waited for the file nor ended");
        }

        worker.Join(TimeSpan.FromSeconds(30)).ShouldBeTrue("the work did not end once the file was let go");
        thrown?.Throw();
        return result;
    }
}
