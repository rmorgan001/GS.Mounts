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
using GS.Mounts.Abstractions.Setup;

namespace GS.Mounts.LocalServer.Web;

/// <summary>
/// Joins SetupDialog calls to the setup pages (spec section 13.3): one session a slot, ended by the page, by the
/// browser staying away, or by time.
/// </summary>
/// <param name="open">Opens the user's browser at a slot's setup page for a session.</param>
/// <param name="grace">How long a closed page may take to come back.</param>
/// <param name="time">What the time to come back in is measured by; the computer's clock if none is given.</param>
public sealed class SetupCoordinator(Action<int, Guid> open, TimeSpan grace, TimeProvider? time = null)
    : ISetupCoordinator
{
    private sealed class Session
    {
        public Guid Id { get; } = Guid.NewGuid();
        public TaskCompletionSource<SetupResult> Result { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Pages { get; set; }
        // Changes whenever a page comes or goes, so that an old grace period ends nothing.
        public int Generation { get; set; }
        public int Waiting { get; set; }
    }

    private readonly Dictionary<int, Session> _sessions = [];
    private int _gracesOver;

    /// <summary>How many times to come back in have run out, whether or not one ended a request: for a test.</summary>
    internal int GracesOver => Volatile.Read(ref _gracesOver);

    public SetupResult RequestSetup(int slot, TimeSpan timeout)
    {
        Session session;
        bool created;
        lock (_sessions)
        {
            created = !_sessions.TryGetValue(slot, out session!);
            if (created) _sessions[slot] = session = new Session();
            session.Waiting++;
        }
        try
        {
            if (created)
                try
                {
                    open(slot, session.Id);
                }
                catch
                {
                    // No page was opened: a caller that joined meanwhile is not left to wait for one.
                    session.Result.TrySetResult(SetupResult.BrowserClosed);
                    throw;
                }
            return session.Result.Task.Wait(timeout) ? session.Result.Task.Result : SetupResult.TimedOut;
        }
        finally
        {
            lock (_sessions)
            {
                // The last caller to give up ends the session.
                if (--session.Waiting == 0 && _sessions.GetValueOrDefault(slot) == session) _sessions.Remove(slot);
            }
        }
    }

    public bool Complete(int slot, Guid sessionId, SetupResult result)
    {
        lock (_sessions)
        {
            if (!_sessions.TryGetValue(slot, out var session) || session.Id != sessionId) return false;
            _sessions.Remove(slot);
            return session.Result.TrySetResult(result);
        }
    }

    public void PageOpened(int slot, Guid sessionId)
    {
        lock (_sessions)
        {
            if (!_sessions.TryGetValue(slot, out var session) || session.Id != sessionId) return;
            session.Pages++;
            session.Generation++;
        }
    }

    public void PageClosed(int slot, Guid sessionId)
    {
        int generation;
        lock (_sessions)
        {
            if (!_sessions.TryGetValue(slot, out var session) || session.Id != sessionId) return;
            session.Pages--;
            if (session.Pages > 0) return;
            generation = ++session.Generation;
        }
        _ = Task.Delay(grace, time ?? TimeProvider.System).ContinueWith(_ =>
        {
            try
            {
                lock (_sessions)
                {
                    if (!_sessions.TryGetValue(slot, out var session) || session.Id != sessionId
                        || session.Generation != generation) return;
                    _sessions.Remove(slot);
                    session.Result.TrySetResult(SetupResult.BrowserClosed);
                }
            }
            finally
            {
                Interlocked.Increment(ref _gracesOver);
            }
        }, TaskScheduler.Default);
    }
}
