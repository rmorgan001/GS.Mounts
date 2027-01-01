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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Transports;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>What every session shares. Nothing here holds the state of a mount.</summary>
public sealed record SessionServices
{
    public required ISettingsService Settings { get; init; }
    public required Abstractions.Sites.ISiteManager Sites { get; init; }
    public required IMountClock Clock { get; init; }

    /// <summary>The same clock as <see cref="Clock"/>, for Core.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>
    /// The clock of the sites that programs push; null uses <see cref="Time"/>. A test gives its own, as the mount
    /// needs one that runs.
    /// </summary>
    public TimeProvider? SiteTime { get; init; }

    public required IHighResolutionWaiter Waiter { get; init; }
    public required ICelestialTransform Celestial { get; init; }
    public required IMonitor Monitor { get; init; }
    public required ILinkLog LinkLog { get; init; }
    public required TransportClaims Claims { get; init; }
    public required IReadOnlyList<IMountDriverFactory> Drivers { get; init; }

    /// <summary>Where conditions the owner should know of are raised; null only logs them.</summary>
    public IAlertService? Alerts { get; init; }

    /// <summary>Keeps recent guide pulses for the user interface.</summary>
    public Web.PulseHistory? Pulses { get; init; }

    /// <summary>Watches the server process for the performance figures; null leaves them at nothing.</summary>
    public Infrastructure.Diagnostics.ProcessSampler? Process { get; init; }

    /// <summary>The words of each mount's health.</summary>
    public Abstractions.Health.IHealthText HealthText { get; init; } = new Health.HealthText(() => "en-US");

    /// <summary>
    /// What each mount's health did since it was last cleared, shared by every viewer and kept in memory; null
    /// keeps no record.
    /// </summary>
    public Infrastructure.Health.HealthEpisodeLog? Episodes { get; init; }

    /// <summary>Whether the computer's clock has a source of time; null leaves it unknown.</summary>
    public Abstractions.Health.IClockSync? ClockSync { get; init; }

    /// <summary>The serial ports the computer has; null leaves adapters unchecked.</summary>
    public Func<IReadOnlyList<string>>? SerialPorts { get; init; }

    /// <summary>Finds the port a USB adapter is on now; null asks Windows.</summary>
    public Func<UsbAdapter, string?>? AdapterPort { get; init; }

    /// <summary>The serial port a connection would use: the adapter's if it is found, else the saved one.</summary>
    public string? SerialPortOf(TransportSettings transport) =>
        (transport.Usb is { } usb ? (AdapterPort ?? UsbPorts.PortOf)(usb) : null)
        ?? (transport.FallbackPort is { Length: > 0 } port ? port : null);

    /// <summary>Held while a mount is connected; null leaves the computer's sleep alone, as tests do.</summary>
    public IKeepAwake? KeepAwake { get; init; }

    /// <summary>Where each slot keeps its PEC models, in a folder of its own; null keeps them in memory only.</summary>
    public string? PecFolder { get; init; }

    /// <summary>
    /// The format the PEC engine takes as this build's own. The product leaves it be; a test sets it to stand in for a
    /// later build.
    /// </summary>
    internal int PecFormat { get; init; } = Core.Pec.PecModel.CurrentFormat;

    /// <summary>
    /// The steps that bring an older PEC curve up to date, each to the next format. There is none yet: the first is
    /// put here when the format changes.
    /// </summary>
    internal IReadOnlyList<ISettingsMigration> PecSteps { get; init; } = [];

    /// <summary>
    /// What the PEC engine does before it tries again to replace a curve's file that another program has open, or to
    /// tell the format of one; null waits a moment. A test lets go of the file here.
    /// </summary>
    internal Action? PecWait { get; init; }

    /// <summary>Where each slot keeps its pointing model, in a folder of its own; null leaves the pointing model off.</summary>
    public string? PointingModelFolder { get; init; }

    /// <summary>Where each slot's drift alignment notes what it is to put back in PHD2; null keeps it in memory only.</summary>
    public string? DriftFolder { get; init; }

    /// <summary>
    /// Where each slot's Gym keeps its cable check, its gear map and its runs; null keeps them in memory only.
    /// </summary>
    public string? GymFolder { get; init; }

    /// <summary>The times a run of Gym keeps to. A test on a busy computer gives it longer ones.</summary>
    internal GymOptions? GymTimes { get; init; }

    /// <summary>Connects a drift alignment to PHD2; null connects to PHD2's event server, as tests do not.</summary>
    public Func<Abstractions.Settings.DriftSettings, CancellationToken, Task<Infrastructure.Phd.IPhdGuide>>? ConnectPhd { get; init; }

    /// <summary>Tells whether the program of a COM client is still running (Rule 3 of the watchdog).</summary>
    public IProcessTable Processes { get; init; } = new Com.WindowsProcessTable();

    /// <summary>Says what the mounts are doing; null says nothing.</summary>
    public Voice.VoiceAnnouncer? Voice { get; init; }
}
