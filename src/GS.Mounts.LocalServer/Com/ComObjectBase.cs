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
using System.Globalization;
using GS.Mounts.Abstractions.Com;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Com;

/// <summary>
/// The base of every served object (ported from GSServer ObjectBase): counted while alive, identified by an
/// instance id, and released from its slot when COM and the collector have finished with it.
/// </summary>
public abstract class ComObjectBase : DescribedObject
{
    private readonly ComContext _context;
    // By which the log knows who asked: the kind of client and its number.
    private readonly string _caller;

    private protected ComObjectBase(ComContext context, int slot, string kind)
    {
        _context = context;
        Slot = slot;
        InstanceId = context.Lifetime.ObjectCreated();
        _caller = Text($"{kind}|{InstanceId}");
    }

    // Not visible to COM clients: the classes expose only their interfaces.
    public int Slot { get; }

    public long InstanceId { get; }

    private protected ComContext Context => _context;

    private protected T Get<T>(string property, Func<T> read) => Call(MemberKind.Get, property, "", read);

    private protected void Set<T>(string property, T value, Action write) => Call(MemberKind.Set, property,
        Text($"{value}"), () =>
        {
            write();
            return "";
        });

    private protected void Invoke(string method, string arguments, Action action) => Call(MemberKind.Method, method,
        arguments, () =>
        {
            action();
            return "";
        });

    // Every COM call: translated errors, and entries before and after it (spec section 11.7).
    private protected T Call<T>(MemberKind kind, string member, string arguments, Func<T> body)
    {
        using var _ = Caller.Named(_caller);
        var start = _context.Clock.GetTimestamp();
        // Any call by a client is a sign that it is there, and one that is still running is too.
        var clients = _context.Slots[Slot].Clients;
        clients.Enter(InstanceId, start);
        if (clients.NeedsIdentity(InstanceId)) NameCaller(clients);
        try
        {
            LogStarted(kind, member, arguments);
            var result = body();
            LogFinished(kind, member, arguments, result, start);
            return result;
        }
        catch (Exception e)
        {
            var translated = AscomErrors.Translate(e, member, kind);
            LogFailed(kind, member, arguments, translated, e, start);
            throw translated;
        }
        finally
        {
            clients.Leave(InstanceId, _context.Clock.GetTimestamp());
        }
    }

    // The program calling is looked up on a client's first call only; a failure leaves the call alone.
    private void NameCaller(ConnectionRegistry clients) => clients.SetIdentity(InstanceId, CallingProgram());

    private ProcessIdentity? _program;
    private volatile bool _programSought;

    // The program calling, looked up once for this object, or null if it cannot be told. Only on a call's own thread.
    private protected ProcessIdentity? CallingProgram()
    {
        if (_programSought) return _program;
        try
        {
            int? pid = _context.CallerPid is { } read ? read() : ClientProcesses.TryGetCallerPid(out var found) ? found : null;
            if (pid is { } id && _context.Processes is { } table) _program = table.Identify(id);
        }
        catch (Exception)
        {
            // Treated as not readable.
        }
        _programSought = true;
        return _program;
    }

    // Before the member does its work.
    private protected virtual void LogStarted(MemberKind kind, string member, string arguments)
    {
    }

    private protected virtual void LogFinished(
        MemberKind kind, string member, string arguments, object? result, long start) =>
        Log(member, arguments, result, start);

    private protected virtual void LogFailed(
        MemberKind kind, string member, string arguments, Exception translated, Exception cause, long start) =>
        Log(member, arguments, $"{translated.GetType().Name}: {translated.Message}", start);

    private void Log(string member, string arguments, object? result, long start)
    {
        if (!_context.Monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Interface, MonitorType.Debug)) return;
        var milliseconds = _context.Clock.GetElapsedTime(start, _context.Clock.GetTimestamp()).TotalMilliseconds;
        _context.Monitor.Log(MonitorDevice.Telescope, MonitorCategory.Interface, MonitorType.Debug, Slot,
            Text($"COM|{InstanceId}|{member}|{arguments}|{result}|{milliseconds:F3} ms"), member);
    }

    private protected static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    ~ComObjectBase()
    {
        // An exception here would end the process.
        try
        {
            _context.Slots[Slot].Release(InstanceId);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Releasing instance {0}: {1}", InstanceId, e.Message);
        }
        finally
        {
            _context.Lifetime.ObjectReleased();
        }
    }
}
