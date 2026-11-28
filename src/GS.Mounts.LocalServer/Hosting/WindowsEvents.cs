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

    // winuser.h
    private const int PowerSuspend = 0x4, PowerResumeSuspend = 0x7, PowerResumeAutomatic = 0x12;
    private const uint DeviceNotifyCallback = 2;

    private nint _power;
    // Held for as long as Windows may call it.
    private PowerCallback? _callback;

    public event EventHandler<string>? Ending;
    public event EventHandler? Suspending;
    public event EventHandler? Resumed;

    /// <summary>Begins listening. Attach the handlers first.</summary>
    public void Start()
    {
        ListenToPower();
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
        if (_power != 0) _ = PowerUnregisterSuspendResumeNotification(_power);
        _power = 0;
        SystemEvents.SessionEnding -= OnSessionEnding;
        AppDomain.CurrentDomain.UnhandledException -= OnCrash;
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        foreach (var signal in _signals) signal.Dispose();
        _signals.Clear();
    }

    /// <summary>
    /// Acts on a power broadcast. A computer woken with nobody there, by a timer or the network, sends only the
    /// automatic resume, which <see cref="SystemEvents"/> drops; one woken by a person sends both.
    /// </summary>
    internal static void Power(int code, Action suspend, Action resume)
    {
        if (code == PowerSuspend) suspend();
        else if (code is PowerResumeSuspend or PowerResumeAutomatic) resume();
    }

    // Windows waits for the callback before it sleeps, so the mounts are stopped by the time it returns.
    private void ListenToPower()
    {
        _callback = (_, code, _) =>
        {
            Power(code, () => Suspending?.Invoke(this, EventArgs.Empty), () => Resumed?.Invoke(this, EventArgs.Empty));
            return 0;
        };
        var recipient = new PowerRecipient { Callback = Marshal.GetFunctionPointerForDelegate(_callback) };
        var error = PowerRegisterSuspendResumeNotification(DeviceNotifyCallback, in recipient, out _power);
        if (error != 0) throw new System.ComponentModel.Win32Exception((int)error);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint PowerCallback(nint context, int type, nint setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerRecipient
    {
        public nint Callback;
        public nint Context;
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerRegisterSuspendResumeNotification(
        uint flags, in PowerRecipient recipient, out nint handle);

    [DllImport("powrprof.dll")]
    private static extern uint PowerUnregisterSuspendResumeNotification(nint handle);

    private void OnSessionEnding(object sender, SessionEndingEventArgs e) => Ending?.Invoke(this, e.Reason.ToString());

    private void OnCrash(object sender, UnhandledExceptionEventArgs e) =>
        Ending?.Invoke(this, $"unhandled exception: {(e.ExceptionObject as Exception)?.Message}");

    private void OnExit(object? sender, EventArgs e) => Ending?.Invoke(this, "process exit");
}
