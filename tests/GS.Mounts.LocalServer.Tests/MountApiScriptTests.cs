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
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The mount API as a script reaches it, from another process: Windows PowerShell and VBScript are handed the object
/// through the table of running objects, so nothing is registered and no server is started.
/// </summary>
public sealed class MountApiScriptTests : IDisposable
{
    // Far more than a script host needs to start and finish on a busy computer.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-script-" + Guid.NewGuid().ToString("N"));
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public MountApiScriptTests()
    {
        Directory.CreateDirectory(_folder);
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Windows_PowerShell_reads_sets_and_calls_what_the_mount_API_hands_out()
    {
        var api = new MountApi1(_context);
        var refusal = Should.Throw<Exception>(() =>
        {
            api.Connect();
            api.GetAxisPosition(3);
        }).Message;
        api.Disconnect();
        using var mount = new Running(_folder, api);
        using var actions = new Running(_folder, new DispatchArrayList("first", "second"));

        var said = PowerShell($$"""
            $ErrorActionPreference = 'Stop'
            $m = [Runtime.InteropServices.Marshal]::BindToMoniker('{{mount.Name}}')
            $m.Connect()
            "connected=$($m.IsConnected) slot=$($m.Slot)"
            $g = $m.GetGotoSide(5.5, 20)
            "goto=$($g.Side -is [int]),$($g.Reason -is [string]),$($g.Guarded -is [bool]),$($g.Problem -is [string])"
            "canPark=$($m.Capabilities.CanPark)"
            "snapshot=$($m.GetSnapshot().Axis1Degrees -is [double])"
            "positions=$($m.GetPositionsAndTime().SampleUtc -is [datetime])"
            "timeouts=$($m.GetLinkStatistics().Express.Timeouts -is [int])"
            $e = $m.Extension
            $e.LatencyMilliseconds = 2
            "latency=$($e.LatencyMilliseconds)"
            try { $m.GetAxisPosition(3) }
            catch { "refused=$($_.Exception.Message.Contains('{{refusal.Replace("'", "''")}}'))" }
            $m.Disconnect()
            "connected=$($m.IsConnected)"
            $a = [Runtime.InteropServices.Marshal]::BindToMoniker('{{actions.Name}}')
            "actions=$($a.Count):$(@($a) -join ',')"
            """);

        said.ShouldBe(
        [
            "connected=True slot=1", "goto=True,True,True,True", "canPark=True", "snapshot=True", "positions=True",
            "timeouts=True", "latency=2", "refused=True", "connected=False", "actions=2:first,second"
        ]);
    }

    [Fact]
    public void VBScript_goes_on_working()
    {
        using var mount = new Running(_folder, new MountApi1(_context));

        var said = VbScript($"""
            Set m = GetObject("{mount.Name}")
            m.Connect
            Set g = m.GetGotoSide(5.5, 20)
            WScript.Echo "goto=" & TypeName(g.Side) & "," & TypeName(g.Reason) & "," & TypeName(g.Guarded)
            WScript.Echo "canPark=" & CInt(m.Capabilities.CanPark)
            Set e = m.Extension
            e.LatencyMilliseconds = 2
            WScript.Echo "latency=" & e.LatencyMilliseconds
            m.Disconnect
            WScript.Echo "connected=" & CInt(m.IsConnected)
            """);

        said.ShouldBe(["goto=Long,String,Boolean", "canPark=-1", "latency=2", "connected=0"]);
    }

    private static string[] PowerShell(string script) => Run("powershell.exe",
        "-NoProfile -NonInteractive -OutputFormat Text -EncodedCommand "
        + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));

    private string[] VbScript(string script)
    {
        var file = Path.Combine(_folder, "script.vbs");
        File.WriteAllText(file, script);
        return Run("cscript.exe", $"//nologo \"{file}\"");
    }

    // What the script wrote, a line each. What went wrong is the failure's message.
    private static string[] Run(string program, string arguments)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Limit))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} did not finish");
        }
        var said = output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        process.ExitCode.ShouldBe(0, errors.Result + output.Result);
        return said;
    }

    // An object in the table of running objects, under a name of its own, for as long as this lives.
    private sealed class Running : IDisposable
    {
        private readonly IRunningObjectTable _table;
        private readonly int _cookie;

        public Running(string folder, object served)
        {
            Name = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".running");
            File.WriteAllText(Name, "");
            Marshal.ThrowExceptionForHR(GetRunningObjectTable(0, out _table));
            Marshal.ThrowExceptionForHR(CreateFileMoniker(Name, out var moniker));
            const int KeepsItAlive = 1;
            _cookie = _table.Register(KeepsItAlive, served, moniker);
        }

        public string Name { get; }

        public void Dispose() => _table.Revoke(_cookie);

        [DllImport("ole32.dll")]
        private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable table);

        [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
        private static extern int CreateFileMoniker(string path, out IMoniker moniker);
    }
}
