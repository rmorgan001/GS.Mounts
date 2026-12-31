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

namespace GS.Mounts.Abstractions.Settings;

/// <summary>What the server opens: at its start, or when a mount is connected.</summary>
public enum OpenChoice
{
    /// <summary>Its own window on the desktop.</summary>
    Desktop,

    /// <summary>The pages, in a web browser.</summary>
    Browser,

    /// <summary>Nothing: the server waits in the notification area.</summary>
    None
}

/// <summary>The monitor's switches (spec section 14.2).</summary>
public sealed record MonitorSettings
{
    /// <summary>Devices shown by the running monitor.</summary>
    public IReadOnlyList<MonitorDevice> Devices { get; init; } = [MonitorDevice.Server, MonitorDevice.Telescope];

    /// <summary>Categories shown by the running monitor.</summary>
    public IReadOnlyList<MonitorCategory> Categories { get; init; } =
        [MonitorCategory.Server, MonitorCategory.Driver, MonitorCategory.Mount];

    /// <summary>Types shown by the running monitor.</summary>
    public IReadOnlyList<MonitorType> Types { get; init; } =
        [MonitorType.Information, MonitorType.Warning, MonitorType.Error];

    /// <summary>The live monitor is running.</summary>
    public bool StartMonitor { get; init; }

    /// <summary>What the ticked devices, categories and types pick out is written to the monitor log.</summary>
    public bool LogMonitor { get; init; }

    /// <summary>What the live view shows is also written to the live view log.</summary>
    public bool LiveToFile { get; init; }

    /// <summary>Information, warnings and errors are written to the session log.</summary>
    public bool LogSession { get; init; } = true;
}

/// <summary>Settings of the server itself (spec section 14.1).</summary>
public sealed record ServerSettings
{
    /// <summary>User interface language.</summary>
    public string Language { get; init; } = "en-US";

    /// <summary>Port of the web user interface.</summary>
    public int KestrelPort { get; init; } = 5050;

    /// <summary>
    /// Port of the secure (HTTPS) pages, served to the network only: a phone needs them for its screen to stay awake and for
    /// the page to be put on its home screen.
    /// </summary>
    public int HttpsPort { get; init; } = 5443;

    /// <summary>
    /// Serve the secure pages with network access. Off, phones use the plain pages, which cannot keep the screen awake or
    /// be put on the home screen.
    /// </summary>
    public bool HttpsEnabled { get; init; } = true;

    /// <summary>A certificate file (PFX) of the user's own for the secure pages, instead of the one made here.</summary>
    public string? CertificateFile { get; init; }

    /// <summary>Allow access from the local network.</summary>
    public bool LanEnabled { get; init; }

    /// <summary>Hash of the access code for network access.</summary>
    public string? AccessCodeHash { get; init; }

    /// <summary>Monitor switches.</summary>
    public MonitorSettings Logging { get; init; } = new();

    /// <summary>Warnings show as messages in the corner of the pages, as errors always do.</summary>
    public bool ToastWarnings { get; init; }

    /// <summary>
    /// A notice closed on a page is marked read. Without it, closing only takes the message off the page, and its
    /// notice stays unread.
    /// </summary>
    public bool MarkReadOnClose { get; init; } = true;

    /// <summary>
    /// The seconds after which a message on any page, in the corner or at the foot, goes by itself; 0 keeps it until it
    /// is closed. This one is for information, and for a message that something was done.
    /// </summary>
    public int CloseAfterSeconds { get; init; } = 15;

    /// <summary>The same for a critical one; it stays to start with.</summary>
    public int CloseCriticalAfterSeconds { get; init; }

    /// <summary>The same for an error; it stays to start with.</summary>
    public int CloseErrorAfterSeconds { get; init; }

    /// <summary>
    /// The same for a warning, or null for the time in <see cref="CloseAfterSeconds"/>, which was once the only one.
    /// </summary>
    public int? CloseWarningAfterSeconds { get; init; }

    /// <summary>The seconds after which a message of a level goes by itself; 0 for never.</summary>
    /// <param name="severity">The message's level.</param>
    public int ClosesAfter(AlertSeverity severity) => severity switch
    {
        AlertSeverity.Critical => CloseCriticalAfterSeconds,
        AlertSeverity.Error => CloseErrorAfterSeconds,
        AlertSeverity.Warning => CloseWarningAfterSeconds ?? CloseAfterSeconds,
        _ => CloseAfterSeconds
    };

    /// <summary>
    /// The master switch for the voice: off, no mount speaks, whatever its own voice setting says. Beeps are not
    /// affected.
    /// </summary>
    public bool VoiceOn { get; init; } = true;

    /// <summary>
    /// The guided tours: a Tour button in the top bar, and the offer of a tour the first time a page is opened. Off,
    /// neither is there, and no tour can start.
    /// </summary>
    public bool GuidedTours { get; init; } = true;

    /// <summary>
    /// The setup wizard shows a card on each step saying what to do there. Only while <see cref="GuidedTours"/> is on.
    /// </summary>
    public bool WizardGuide { get; init; } = true;

    /// <summary>
    /// The pointing model (docs/specs/pointing-model.md, section 12.4): every connected mount records its syncs and fits the
    /// mount's own pointing errors. Off, nothing is recorded, no thread runs and the <c>gs.pointingmodel</c> action is not
    /// listed. It never moves a mount.
    /// </summary>
    public bool PointingModel { get; init; }

    /// <summary>The name of the installed voice that reads the guided tours aloud, or empty for the computer's usual one.</summary>
    public string TourVoice { get; init; } = "";

    /// <summary>A beep is sounded when a slew is complete, whether or not the voice is on.</summary>
    public bool AllowBeeps { get; init; }

    /// <summary>The beep's pitch in hertz.</summary>
    public int BeepFrequency { get; init; } = 800;

    /// <summary>The beep's length in milliseconds.</summary>
    public int BeepDuration { get; init; } = 200;

    /// <summary>The gamepad drives the mount in <see cref="GamepadMount"/>.</summary>
    public bool GamepadOn { get; init; }

    /// <summary>The mount the gamepad drives, 1 to 6; 0 is none. A pad cannot be shared, so it is one at a time.</summary>
    public int GamepadMount { get; init; }

    /// <summary>The pad to read; null is the first.</summary>
    public string? GamepadDevice { get; init; }

    /// <summary>The button of each action, for every mount: action name to button name.</summary>
    public Dictionary<string, string> GamepadButtons { get; init; } = Gamepad.GamepadDefaults.Buttons();

    /// <summary>The address Cartes du Ciel is reached at.</summary>
    public string CdcAddress { get; init; } = "127.0.0.1";

    /// <summary>The port Cartes du Ciel's server listens on.</summary>
    public int CdcPort { get; init; } = 3292;

    /// <summary>The serial port the GPS dialog read last; null before it has read.</summary>
    public string? GpsPort { get; init; }

    /// <summary>The speed the GPS dialog read at last.</summary>
    public int GpsBaud { get; init; } = 4800;

    /// <summary>The seconds the GPS dialog waits for a position, as it was last set.</summary>
    public int GpsTimeout { get; init; } = 20;

    /// <summary>The days a log file is kept after it is made. Older ones are deleted when the server starts.</summary>
    public int LogRetentionDays { get; init; } = 7;

    /// <summary>Windows is told of errors, as it always is of critical alerts.</summary>
    public bool NotifyErrors { get; init; } = true;

    /// <summary>What opens when the server is started by a person; a client starting it over COM opens nothing.</summary>
    public OpenChoice OpenOnStartup { get; init; } = OpenChoice.Desktop;

    /// <summary>The server is started when this person signs in to Windows.</summary>
    public bool StartWithWindows { get; init; }

    /// <summary>What opens when a mount is connected and no window or browser is on the pages.</summary>
    public OpenChoice OpenOnFirstConnect { get; init; } = OpenChoice.Desktop;

    /// <summary>Alerts sent to the user's phone; the secrets they need are kept apart.</summary>
    public PhoneAlertSettings PhoneAlerts { get; init; } = new();

    /// <summary>The daily check for a newer release.</summary>
    public UpdateSettings Updates { get; init; } = new();

    /// <summary>
    /// The items of the left menu that are hidden; empty, as it is by default, shows them all. The names are those in
    /// <see cref="Ui.MenuItems"/>. A name not known, and "settings", hide nothing and are kept, so that a name from a
    /// newer version is not lost by an older one.
    /// </summary>
    public IReadOnlyList<string> HiddenMenuItems { get; init; } = [];
}
