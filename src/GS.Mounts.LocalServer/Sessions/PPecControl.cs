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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// A connected mount's pPEC, as GSServer's pPEC bar runs it. While the mount trains it is asked once a second whether
/// it still is; when it has finished, a correction that is on is switched off and on again, which takes up what was
/// learned.
/// </summary>
public sealed class PPecControl : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    private readonly IPPec _driver;
    private readonly Action<string> _log;
    private readonly Action _finished;
    private readonly Action _switched;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private bool _training;
    private bool _disposed;

    /// <summary>Begins watching a mount that has pPEC.</summary>
    /// <param name="driver">The mount's.</param>
    /// <param name="log">Takes the news.</param>
    /// <param name="finished">Called when the mount ends a training by itself.</param>
    /// <param name="switched">Called once the correction has been switched, to send the tracking again.</param>
    public PPecControl(IPPec driver, Action<string> log, Action finished, Action switched)
    {
        (_driver, _log, _finished, _switched) = (driver, log, finished, switched);
        _training = driver.PPecTraining;
        _timer = new Timer(_ => Look(), null, Every, Every);
    }

    /// <summary>The correction and the training now.</summary>
    public PPecState Read() => new(_driver.PPecOn, _driver.PPecTraining);

    /// <summary>Switches the correction.</summary>
    public void SetOn(bool on)
    {
        lock (_gate) _driver.SetPPec(on);
        _log($"pPEC {(on ? "on" : "off")}");
        _switched();
    }

    /// <summary>Starts or stops training.</summary>
    public void SetTraining(bool on)
    {
        lock (_gate)
        {
            _driver.SetPPecTraining(on);
            // Stopped by request, it has not finished.
            _training = on;
        }
        _log($"pPEC training {(on ? "started" : "stopped")}");
    }

    /// <summary>Looks once at a training under way.</summary>
    public void Look()
    {
        // A look still running is not joined by another.
        if (!_gate.TryEnter()) return;
        var finished = false;
        try
        {
            if (_disposed) return;
            var now = _driver.PPecTraining && _driver.ReadPPecTraining();
            finished = _training && !now;
            _training = now;
            if (finished && _driver.PPecOn)
            {
                _driver.SetPPec(false);
                _driver.SetPPec(true);
                _switched();
            }
        }
        catch (Exception e)
        {
            _log($"pPEC: {e.Message}");
        }
        finally
        {
            _gate.Exit();
        }
        if (!finished) return;
        _log("pPEC training finished");
        _finished();
    }

    /// <summary>Stops watching. The mount goes on training by itself.</summary>
    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _timer.Dispose();
    }
}
