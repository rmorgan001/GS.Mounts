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
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>The real events: power and session changes, unhandled exceptions, process exit and console signals.</summary>
internal sealed class WindowsEvents : ISystemEvents, IDisposable
{
    private readonly List<PosixSignalRegistration> _signals = [];

    public event EventHandler<string>? Ending;
    public event EventHandler? Suspending;
    public event EventHandler? Resumed;

    /// <summary>Begins listening. Attach the handlers first.</summary>
    public void Start()
    {
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionEnding += OnSessionEnding;
        AppDomain.CurrentDomain.UnhandledException += OnCrash;
        AppDomain.CurrentDomain.ProcessExit += OnExit;
        // Control+C, console close, and the shutdown of a console session.
        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGHUP, PosixSignal.SIGTERM })
        {
            _signals.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true; // the server shuts down in its own order
                Ending?.Invoke(this, context.Signal.ToString());
            }));
        }
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.SessionEnding -= OnSessionEnding;
        AppDomain.CurrentDomain.UnhandledException -= OnCrash;
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        foreach (var signal in _signals) signal.Dispose();
        _signals.Clear();
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Suspending?.Invoke(this, EventArgs.Empty);
        else if (e.Mode == PowerModes.Resume) Resumed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e) => Ending?.Invoke(this, e.Reason.ToString());

    private void OnCrash(object sender, UnhandledExceptionEventArgs e) =>
        Ending?.Invoke(this, $"unhandled exception: {(e.ExceptionObject as Exception)?.Message}");

    private void OnExit(object? sender, EventArgs e) => Ending?.Invoke(this, "process exit");
}
