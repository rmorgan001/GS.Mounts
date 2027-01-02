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
using GS.Mounts.Core.Gym;
using Microsoft.JSInterop;

namespace GS.Mounts.WebUI;

/// <summary>
/// Stands for one browser tab to the runs of Gym that were started in it. They go on while the user is on another page
/// of the program or has another browser tab in front, and end when the browser has gone.
/// </summary>
public sealed class GymKeeper : IDisposable
{
    private readonly ConnectionWatch _browser;
    private readonly Lock _gate = new();
    private readonly List<IMountPanel> _runs = [];
    private DotNetObjectReference<GymKeeper>? _self;
    private bool _lost;

    /// <summary>Creates it.</summary>
    /// <param name="browser">Says when the browser has gone.</param>
    public GymKeeper(ConnectionWatch browser)
    {
        _browser = browser;
        browser.Lost += Lost;
        browser.Back += Back;
    }

    /// <summary>What the runs know the browser tab by.</summary>
    public Guid Page { get; } = Guid.NewGuid();

    /// <summary>What the browser calls.</summary>
    internal DotNetObjectReference<GymKeeper> Self
    {
        get
        {
            lock (_gate) return _self ??= DotNetObjectReference.Create(this);
        }
    }

    /// <summary>A run was started here. It ends at once if the browser went meanwhile.</summary>
    public void Started(IMountPanel panel)
    {
        bool lost;
        lock (_gate)
        {
            lost = _lost;
            if (!lost && !_runs.Contains(panel)) _runs.Add(panel);
        }
        if (lost) panel.GymLeft(Page);
    }

    /// <summary>The browser says that it is there, and whether it can be seen.</summary>
    /// <returns>There is a run to say so for.</returns>
    [JSInvokable]
    public bool Here(bool visible)
    {
        IMountPanel[] runs;
        lock (_gate) runs = [.. _runs];
        foreach (var panel in runs)
        {
            var goesOn = false;
            try
            {
                goesOn = panel.ReadGym() is { Phase: not GymPhase.Idle } run && run.Page == Page;
                if (goesOn) panel.GymHere(Page, visible);
            }
            catch (Exception)
            {
                // The mount has just been taken away, and its run with it.
            }
            if (goesOn) continue;
            lock (_gate) _runs.Remove(panel);
        }
        lock (_gate) return _runs.Count > 0;
    }

    private void Back()
    {
        lock (_gate) _lost = false;
    }

    private void Lost()
    {
        IMountPanel[] runs;
        lock (_gate)
        {
            _lost = true;
            runs = [.. _runs];
            _runs.Clear();
        }
        foreach (var panel in runs)
        {
            try
            {
                panel.GymLeft(Page);
            }
            catch (Exception e)
            {
                // The others are to end all the same.
                panel.NoteFailure("GymLeft", e);
            }
        }
    }

    /// <summary>The browser tab is closed for good.</summary>
    public void Dispose()
    {
        _browser.Lost -= Lost;
        _browser.Back -= Back;
        Lost();
        _self?.Dispose();
    }
}
