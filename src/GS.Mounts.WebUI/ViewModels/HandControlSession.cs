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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// One phone's hand control. A move by hand goes on only while the server keeps hearing that a finger is on the
/// button: the page sends a heartbeat for each held axis, and an axis that has been quiet for 300 ms is let go, so
/// that a phone that sleeps, drops its Wi-Fi or is put in a pocket cannot leave the mount running.
/// </summary>
public sealed class HandControlSession : IDisposable
{
    /// <summary>How long a held axis may go without a heartbeat.</summary>
    public static readonly TimeSpan DeadMan = TimeSpan.FromMilliseconds(300);

    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(50);

    private readonly MountDashboardViewModel _view;
    private readonly IMountPanel _panel;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<Axis, long> _beat = [];
    private readonly Timer? _timer;
    private bool _disposed;

    /// <summary>Starts a session over a mount's dashboard.</summary>
    /// <param name="view">The dashboard that moves the mount.</param>
    /// <param name="panel">The mount's panel, for the log.</param>
    /// <param name="time">The clock; the system's if not given.</param>
    /// <param name="sweep">Whether the session looks for quiet axes itself, every 50 ms.</param>
    public HandControlSession(
        MountDashboardViewModel view, IMountPanel panel, TimeProvider? time = null, bool sweep = true)
    {
        (_view, _panel, _time) = (view, panel, time ?? TimeProvider.System);
        _view.LettersFollowSky = true;
        if (sweep) _timer = new Timer(_ => Sweep(), null, Every, Every);
    }

    /// <summary>Raised, from the timer's thread, when an axis was let go for want of a heartbeat.</summary>
    public event EventHandler<Axis>? HeartbeatLost;

    /// <summary>
    /// A direction button has gone down: the axis moves at the chosen rate, the way of the button's letter on the sky.
    /// It goes on that way until it is let go, though the side of the pier may change on the way.
    /// </summary>
    /// <param name="axis">Axis 1 for W and E, axis 2 for N and S.</param>
    /// <param name="sign">+1 for W and N, -1 for E and S, turned by the page's own Reverse.</param>
    public Task Hold(Axis axis, int sign)
    {
        lock (_gate)
        {
            if (_disposed) return Task.CompletedTask;
            _beat[axis] = _time.GetTimestamp();
        }
        return _view.Press([(axis, Math.Sign(sign))]);
    }

    /// <summary>The page says that a finger is still on an axis's button. An axis not held is not started by it.</summary>
    public void Heartbeat(Axis axis)
    {
        lock (_gate)
        {
            if (_beat.ContainsKey(axis)) _beat[axis] = _time.GetTimestamp();
        }
    }

    /// <summary>The button has come up, or the pointer has left it.</summary>
    public Task Release(Axis axis)
    {
        lock (_gate) _beat.Remove(axis);
        return _view.StopMove(axis);
    }

    /// <summary>Lets go of everything this phone holds.</summary>
    public Task ReleaseAll()
    {
        lock (_gate) _beat.Clear();
        return _view.ReleaseMoves();
    }

    /// <summary>Halts every motion of the mount, whoever began it: tracking is left as it was.</summary>
    /// <summary>The emergency stop has been done and tracking has not been turned on since.</summary>
    public bool Emergency { get; private set; }

    private bool _sawStopped;
    private bool _goTo;

    /// <summary>
    /// The emergency all stop: the normal stop first, then the mount's own emergency stop (tracking off, any pulse
    /// not yet sent given up), and every move this page holds let go. Nothing starts again by itself.
    /// </summary>
    /// <param name="who">The device and address that asked, for the log.</param>
    public Task EmergencyStop(string who)
    {
        lock (_gate)
        {
            _beat.Clear();
            Emergency = true;
            _sawStopped = false;
        }
        _panel.NoteHandEmergency(who);
        _view.AbortCommand.Execute(null);
        _panel.EmergencyStop();
        return _view.ReleaseMoves();
    }

    /// <summary>Told what the mount is doing now: the emergency is over once tracking has come back on.</summary>
    public void Update(GS.Mounts.Core.Domain.MountSnapshot? snapshot)
    {
        if (snapshot is null) return;
        lock (_gate)
        {
            // A GoTo ends a move by hand, so an axis gone quiet under one is nothing lost. It stays watched all the same:
            // the reading may be of a GoTo already ending, with a newer press about to move the axis.
            _goTo = HandStatus.IsGoTo(snapshot.Slew);
            if (!Emergency) return;
            if (!snapshot.Tracking) _sawStopped = true;
            else if (_sawStopped) Emergency = false;
        }
    }

    public Task Stop()
    {
        lock (_gate) _beat.Clear();
        _view.AbortCommand.Execute(null);
        return _view.ReleaseMoves();
    }

    /// <summary>Lets go of each axis that has been quiet for too long.</summary>
    public void Sweep()
    {
        List<Axis> quiet = [];
        bool goTo;
        lock (_gate)
        {
            goTo = _goTo;
            var now = _time.GetTimestamp();
            foreach (var (axis, at) in _beat)
                if (_time.GetElapsedTime(at, now) > DeadMan) quiet.Add(axis);
            foreach (var axis in quiet) _beat.Remove(axis);
        }
        foreach (var axis in quiet)
        {
            if (!goTo)
            {
                _panel.NoteHandLost(axis);
                HeartbeatLost?.Invoke(this, axis);
            }
            _ = _view.StopMove(axis);
        }
    }

    /// <summary>The page is gone: whatever it held is let go.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _beat.Clear();
        }
        _timer?.Dispose();
        _view.ReleaseMoves().Wait(TimeSpan.FromSeconds(15));
    }
}
