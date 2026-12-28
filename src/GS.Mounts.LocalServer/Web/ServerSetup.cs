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
using GS.Mounts.Abstractions.Monitoring;
using System.ComponentModel;
using System.Diagnostics;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.Abstractions;
using GS.Mounts.LocalServer.Com;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The server's settings and clock, for the settings page.</summary>
/// <param name="settings">The settings.</param>
/// <param name="clock">The server's clock.</param>
/// <param name="listeningPort">The port in use since the server started.</param>
/// <param name="profile">The ASCOM Profile; the Platform's own if not given.</param>
/// <param name="check">The registration check; one of the running program against Windows if not given.</param>
/// <param name="administrator">Whether there are administrator rights; asked of Windows if not given.</param>
/// <param name="run">Starts a program, waits for it and returns its exit code; a real process if not given.</param>
/// <param name="slots">The slots, to know which mounts are connected; none are if not given.</param>
/// <param name="pin">The PIN for the hand control pages; none if not given.</param>
/// <param name="network">The server is serving the network since it started.</param>
/// <param name="removeUserRegistration">
/// Removes this user's own registration; the real one if not given and processes are real.
/// </param>
/// <param name="lanAddress">
/// This computer's address on the network, or null for none; asked of Windows if not given.
/// </param>
public sealed class ServerSetup(
    ISettingsService settings, IMountClock clock, int listeningPort, IAscomProfile? profile = null,
    RegistrationCheck? check = null, Func<bool>? administrator = null,
    Func<ProcessStartInfo, int>? run = null, SlotManager? slots = null,
    Action? removeUserRegistration = null, AccessPin? pin = null, bool network = false,
    int? httpsPort = null, bool authority = false, ISecretStore? secrets = null, IMonitor? monitor = null,
    Func<string?>? lanAddress = null) : IServerSetup
{
    public IReadOnlyList<string> ConnectedMounts =>
        slots is null ? [] : [.. slots.Sessions.Where(s => s.IsRunning).Select(s => SlotLabel.ChooserName(s.Slot))];

    // A registration changed under a connected mount could leave its applications with a driver that has moved.
    private void RequireNoneConnected()
    {
        if (ConnectedMounts is { Count: > 0 } connected)
            throw new InvalidOperationException(
                $"All mounts must be disconnected before registering: {string.Join(", ", connected)} connected");
    }

    // Windows's answer when the person says no to its question.
    private const int Cancelled = 1223;

    public string ServerProgram => Environment.ProcessPath ?? "";

    public void RegisterServer()
    {
        UiLog.Write(monitor, 0, "RegisterServer");
        RequireNoneConnected();
        var start = new ProcessStartInfo(ServerProgram, "/register") { UseShellExecute = true, Verb = "runas" };
        int code;
        try
        {
            code = (run ?? Run)(start);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == Cancelled)
        {
            throw new InvalidOperationException(
                "The server was not registered: administrator approval was not given, or was not approved in time", e);
        }
        if (code != 0)
            throw new InvalidOperationException($"The server was not registered: /register ended with exit code {code}");
        // One made for this user alone would go on being used in place of the one just made for all.
        (removeUserRegistration
         ?? (run is null ? () => ComRegistration.Unregister(machineWide: false, profile: null) : () => { }))();
    }

    private static int Run(ProcessStartInfo start)
    {
        using var process = Process.Start(start)
                            ?? throw new InvalidOperationException("The server was not registered: it did not start");
        process.WaitForExit();
        return process.ExitCode;
    }

    // As the process stands: an administrator's account that has not been elevated has none.
    public bool HasAdministratorRights => administrator?.Invoke() ?? Environment.IsPrivilegedProcess;

    public void RegisterChooserNames()
    {
        UiLog.Write(monitor, 0, "RegisterChooserNames");
        RequireNoneConnected();
        ComRegistration.RegisterProfiles(profile ?? new AscomProfile());
    }

    public RegistrationReport CheckRegistration() =>
        (check ?? new RegistrationCheck(Environment.ProcessPath ?? "", profile ?? new AscomProfile())).Run();

    public int ListeningPort => listeningPort;

    public ServerSettings Get() => settings.Server;

    public bool ListeningOnNetwork => network;

    public bool PinSet => pin?.IsSet ?? false;

    // The address a phone reaches this computer at, or null with no network to serve or none to be reached on.
    private string? LanAddress => network ? (lanAddress ?? FirstLanAddress)() : null;

    private static string? FirstLanAddress() =>
        System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                        && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                        && !a.ToString().StartsWith("169.254", StringComparison.Ordinal))
            .Select(a => a.ToString())
            .FirstOrDefault();

    public string? PhoneAddress => LanAddress is { } lan ? $"http://{lan}:{listeningPort}/hc" : null;

    public string? SecureAddress => httpsPort is { } port && LanAddress is { } lan ? $"https://{lan}:{port}/hc" : null;

    public string? AuthorityAddress =>
        authority && httpsPort is not null && LanAddress is { } lan ? $"http://{lan}:{listeningPort}/ca.crt" : null;

    public bool CertificatePasswordSet => !string.IsNullOrEmpty(secrets?.Get(SecretNames.CertificatePassword));

    public void SetCertificatePassword(string? password)
    {
        if (secrets is null) throw new NotSupportedException("This server keeps no certificate password");
        secrets.Set(SecretNames.CertificatePassword, string.IsNullOrEmpty(password) ? null : password);
        // Only that it was set or cleared.
        UiLog.Write(monitor, 0, "SetCertificatePassword", string.IsNullOrEmpty(password) ? "cleared" : "set");
    }

    public IReadOnlyList<string> LockedOut => pin?.LockedOut ?? [];

    public bool AllLockedOut => pin?.AllLockedOut ?? false;

    public void SetPin(string? value)
    {
        if (pin is null) throw new NotSupportedException("This server has no PIN");
        pin.Set(value);
        // Only that it was set or cleared.
        UiLog.Write(monitor, 0, "SetPin", string.IsNullOrEmpty(value) ? "cleared" : "set");
    }

    public void Save(ServerSettings next) => Save(_ => next);

    public bool SavesAreKept => !settings.IsReadOnly;

    public void Save(Func<ServerSettings, ServerSettings> change)
    {
        var before = settings.Server;
        var next = settings.UpdateServer(saved => change(before = saved));
        // The names of the settings that changed, not their values.
        if (UiLog.Changed(before, next) is { Length: > 0 } changed) UiLog.Write(monitor, 0, "SaveServerSettings", changed);
    }

    public ClockStatus Clock()
    {
        var utc = clock.ToUtc(clock.GetTimestamp());
        return new ClockStatus(utc, utc - DateTime.UtcNow);
    }
}
