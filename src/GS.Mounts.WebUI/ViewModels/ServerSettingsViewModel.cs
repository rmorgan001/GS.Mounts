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
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The server's settings as a person edits them.</summary>
public sealed class ServerSettingsViewModel : ObservableObject
{
    private readonly IServerSetup _setup;
    private string? _error;

    public ServerSettingsViewModel(IServerSetup setup)
    {
        _setup = setup;
        Load();
    }

    public IReadOnlyList<string> Languages => SettingsValidator.Languages;

    public string Language { get; set; } = "";

    /// <summary>Warnings show as messages in the corner.</summary>
    public bool ToastWarnings { get; set; }

    /// <summary>A notice closed on a page is marked read.</summary>
    public bool MarkReadOnClose { get; set; } = true;

    /// <summary>
    /// The seconds after which a message of information goes by itself, as typed; 0 for never.
    /// </summary>
    public string CloseAfterSeconds { get; set; } = "";

    /// <summary>The same for a critical message.</summary>
    public string CloseCriticalAfterSeconds { get; set; } = "";

    /// <summary>The same for an error.</summary>
    public string CloseErrorAfterSeconds { get; set; } = "";

    /// <summary>The same for a warning.</summary>
    public string CloseWarningAfterSeconds { get; set; } = "";

    /// <summary>Windows is told of errors.</summary>
    public bool NotifyErrors { get; set; } = true;

    /// <summary>The program asks GitHub once a day for a newer release.</summary>
    public bool CheckUpdates { get; set; } = true;

    /// <summary>Betas and release candidates count as newer.</summary>
    public bool IncludePreReleases { get; set; }

    /// <summary>What opens when the server is started.</summary>
    public OpenChoice OpenOnStartup { get; set; } = OpenChoice.Desktop;

    /// <summary>The server starts when this person signs in.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>What opens when a mount is connected and nothing is on the pages.</summary>
    public OpenChoice OpenOnFirstConnect { get; set; } = OpenChoice.Desktop;

    public string Port { get; set; } = "";

    /// <summary>Phones and tablets on the network may use the hand control pages.</summary>
    public bool LanEnabled { get; set; }

    /// <summary>A new PIN for them, as typed; empty leaves the saved one.</summary>
    public string NewPin { get; set; } = "";

    /// <summary>What a phone opens, or null when the network is not served.</summary>
    public string? PhoneAddress => _setup.PhoneAddress;

    /// <summary>A PIN is saved.</summary>
    public bool PinSet => _setup.PinSet;

    /// <summary>The addresses shut out of the hand control pages for wrong PINs.</summary>
    public IReadOnlyList<string> LockedOut => _setup.LockedOut;

    /// <summary>No PIN is taken from any address now, for wrong PINs from all of them together.</summary>
    public bool AllLockedOut => _setup.AllLockedOut;

    /// <summary>The network switch saved is not the one in use.</summary>
    /// <summary>Whether the secure pages are served with network access.</summary>
    public bool HttpsEnabled { get; set; } = true;

    /// <summary>The port of the secure pages, as typed.</summary>
    public string HttpsPort { get; set; } = "5443";

    /// <summary>A certificate file of the user's own for the secure pages, as typed; blank for the one made here.</summary>
    public string CertificateFile { get; set; } = "";

    /// <summary>A new password for that file, as typed; blank leaves the one there is. Never shown back.</summary>
    public string NewCertificatePassword { get; set; } = "";

    /// <summary>Whether a password for the certificate file has been set.</summary>
    public bool CertificatePasswordSet => _setup.CertificatePasswordSet;

    /// <summary>What a phone opens once it trusts this computer, or null.</summary>
    public string? SecureAddress => _setup.SecureAddress;

    /// <summary>Where a phone fetches the certificate to trust, or null.</summary>
    public string? AuthorityAddress => _setup.AuthorityAddress;

    public bool NetworkRestartNeeded => _setup.Get().LanEnabled != _setup.ListeningOnNetwork;

    /// <summary>The master switch for the voice of every mount.</summary>
    public bool VoiceOn { get; set; } = true;

    /// <summary>The guided tours are offered.</summary>
    public bool GuidedTours { get; set; } = true;

    /// <summary>The setup wizard shows what to do on each step.</summary>
    public bool WizardGuide { get; set; } = true;

    /// <summary>The pointing model records and fits every connected mount's syncs (off by default).</summary>
    public bool PointingModel { get; set; }

    /// <summary>The voice that reads the tours aloud; empty is the computer's usual one.</summary>
    public string TourVoice { get; set; } = "";

    /// <summary>A beep is sounded when a slew is complete.</summary>
    public bool AllowBeeps { get; set; }

    /// <summary>The beep's pitch in hertz, as typed.</summary>
    public string BeepFrequency { get; set; } = "800";

    /// <summary>The beep's length in milliseconds, as typed.</summary>
    public string BeepDuration { get; set; } = "200";

    /// <summary>The days logs are kept, as typed.</summary>
    public string LogRetentionDays { get; set; } = "7";

    // The boxes of the menu's items that have been changed since the page was loaded, and whether each is ticked now.
    private readonly Dictionary<string, bool> _menuChanges = [];

    /// <summary>
    /// The box of an item of the left menu is ticked: the item is to be shown. The name is one of
    /// <see cref="MenuItems.All"/>.
    /// </summary>
    public bool ShowsMenuItem(string name) => _menuChanges.GetValueOrDefault(name, ShownAsLoaded(name));

    /// <summary>Ticks the box of an item of the left menu, or takes its tick away. Nothing is saved yet.</summary>
    public void ShowMenuItem(string name, bool shown)
    {
        if (shown == ShownAsLoaded(name)) _menuChanges.Remove(name);
        else _menuChanges[name] = shown;
    }

    private bool ShownAsLoaded(string name) => !MenuItems.IsHidden(_loaded?.HiddenMenuItems ?? [], name);

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            SetProperty(ref _error, value);
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    /// <summary>The saved port is not the one in use.</summary>
    public bool RestartNeeded => _setup.Get().KestrelPort != _setup.ListeningPort;

    public ClockStatus Clock => _setup.Clock();

    /// <summary>
    /// Gives the ASCOM Chooser the mounts' names again, for when it shows them wrongly or not at all. False, with a
    /// message, if it could not be done.
    /// </summary>
    public bool RegisterChooserNames()
    {
        try
        {
            _setup.RegisterChooserNames();
            ErrorMessage = null;
            // So that what is shown is what is there now.
            CheckRegistration();
            return true;
        }
        catch (Exception e)
        {
            // The Platform's component throws many types; the message is for the person who asked.
            ErrorMessage = (e.InnerException ?? e).Message;
            return false;
        }
    }

    /// <summary>The server has no administrator rights, which limits what it can register.</summary>
    public bool WithoutAdministratorRights => !_setup.HasAdministratorRights;

    /// <summary>The program that registering the server would register.</summary>
    public string ServerProgram => _setup.ServerProgram;

    /// <summary>
    /// Registers the server for all users, then checks. False, with a message, if it was refused or failed.
    /// </summary>
    public bool RegisterServer()
    {
        try
        {
            _setup.RegisterServer();
            CheckRegistration();
            return true;
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
            return false;
        }
    }

    /// <summary>What the last check of the registration found, or null before one.</summary>
    public RegistrationReport? Registration { get; private set; }

    /// <summary>The dialog that asks what to register is showing.</summary>
    public bool RegisterOpen { get; private set; }

    /// <summary>The mounts connected, which must be none before anything is registered.</summary>
    public IReadOnlyList<string> ConnectedMounts => _setup.ConnectedMounts;

    /// <summary>What the check found needs registering.</summary>
    public RegistrationNeed Recommended { get; private set; }

    /// <summary>What the person has chosen to register; what is needed to start with.</summary>
    public RegistrationNeed Chosen { get; set; }

    /// <summary>
    /// Checks, then opens the dialog with what is needed chosen. False, with a message, if it cannot be checked.
    /// </summary>
    public bool OpenRegistration()
    {
        if (ConnectedMounts is { Count: > 0 } connected)
        {
            ErrorMessage = $"All mounts must be disconnected before registering: {string.Join(", ", connected)} connected";
            return false;
        }
        if (!CheckRegistration()) return false;
        Chosen = Recommended = Registration!.Needed;
        RegisterOpen = true;
        return true;
    }

    /// <summary>The dialog was closed without registering.</summary>
    public void CancelRegistration() => RegisterOpen = false;

    /// <summary>
    /// Does what is chosen, once, and closes the dialog. With nothing chosen the dialog stays. False, with a
    /// message, if registering failed.
    /// </summary>
    public bool Register() => Run(TakeChoice());

    /// <summary>
    /// Takes the choice and closes the dialog, once. Nothing, with the dialog left as it is, if it is closed or
    /// nothing is chosen.
    /// </summary>
    public RegistrationNeed TakeChoice()
    {
        if (!RegisterOpen || Chosen == RegistrationNeed.Nothing) return RegistrationNeed.Nothing;
        RegisterOpen = false;
        return Chosen;
    }

    /// <summary>Registers what was taken. False if there was nothing to do or, with a message, if it failed.</summary>
    public bool Run(RegistrationNeed what) => what switch
    {
        RegistrationNeed.Names => RegisterChooserNames(),
        RegistrationNeed.Server => RegisterServer(),
        _ => false
    };

    /// <summary>The dialog showing what ASCOM and Windows have recorded is open.</summary>
    public bool ReportShown { get; private set; }

    /// <summary>Checks and shows what was found. False, with a message, if it cannot be checked.</summary>
    public bool ShowRegistration() => ReportShown = CheckRegistration();

    public void CloseRegistration() => ReportShown = false;

    /// <summary>Compares Windows and ASCOM with the server. False, with a message, if they cannot be read.</summary>
    public bool CheckRegistration()
    {
        try
        {
            Registration = _setup.CheckRegistration();
            ErrorMessage = null;
            return true;
        }
        catch (Exception e)
        {
            (Registration, ErrorMessage) = (null, e.Message);
            return false;
        }
    }

    /// <summary>Reads the saved settings, discarding edits.</summary>
    public void Load()
    {
        var saved = _setup.Get();
        Language = saved.Language;
        (ToastWarnings, NotifyErrors) = (saved.ToastWarnings, saved.NotifyErrors);
        MarkReadOnClose = saved.MarkReadOnClose;
        string Closes(AlertSeverity level) => saved.ClosesAfter(level).ToString(CultureInfo.CurrentCulture);
        (CloseCriticalAfterSeconds, CloseErrorAfterSeconds) = (Closes(AlertSeverity.Critical), Closes(AlertSeverity.Error));
        (CloseWarningAfterSeconds, CloseAfterSeconds) = (Closes(AlertSeverity.Warning), Closes(AlertSeverity.Info));
        (CheckUpdates, IncludePreReleases) = (saved.Updates.CheckDaily, saved.Updates.IncludePreReleases);
        OpenOnStartup = saved.OpenOnStartup;
        StartWithWindows = saved.StartWithWindows;
        OpenOnFirstConnect = saved.OpenOnFirstConnect;
        Port = saved.KestrelPort.ToString(CultureInfo.CurrentCulture);
        LanEnabled = saved.LanEnabled;
        NewPin = "";
        HttpsEnabled = saved.HttpsEnabled;
        HttpsPort = saved.HttpsPort.ToString(CultureInfo.CurrentCulture);
        CertificateFile = saved.CertificateFile ?? "";
        NewCertificatePassword = "";
        VoiceOn = saved.VoiceOn;
        GuidedTours = saved.GuidedTours;
        TourVoice = saved.TourVoice;
        WizardGuide = saved.WizardGuide;
        PointingModel = saved.PointingModel;
        AllowBeeps = saved.AllowBeeps;
        BeepFrequency = saved.BeepFrequency.ToString(CultureInfo.CurrentCulture);
        BeepDuration = saved.BeepDuration.ToString(CultureInfo.CurrentCulture);
        LogRetentionDays = saved.LogRetentionDays.ToString(CultureInfo.CurrentCulture);
        ErrorMessage = null;
        _menuChanges.Clear();
        _loaded = saved;
        _asShown = Typed(saved);
    }

    // The saved settings, which hold more than this page edits, with the page's boxes laid over them.
    private ServerSettings Typed(ServerSettings on)
    {
        static int Whole(string text, string what) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var value)
                ? value
                : throw new FormatException($"{what} must be a whole number");
        var port = Whole(Port, "The web port");
        var pitch = Whole(BeepFrequency, "The beep's pitch");
        var length = Whole(BeepDuration, "The beep's length");
        var days = Whole(LogRetentionDays, "The days logs are kept");
        var httpsPort = Whole(HttpsPort, "The secure port");
        var closeCritical = Whole(CloseCriticalAfterSeconds, "The seconds before a message closes");
        var closeError = Whole(CloseErrorAfterSeconds, "The seconds before a message closes");
        var closeWarning = Whole(CloseWarningAfterSeconds, "The seconds before a message closes");
        var closeAfter = Whole(CloseAfterSeconds, "The seconds before a message closes");
        var pin = NewPin.Trim();
        return on with
        {
            LanEnabled = LanEnabled,
            // What the validator asks for: that a PIN has been set. The PIN itself is kept with the secrets.
            AccessCodeHash = pin.Length > 0
                ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pin)))
                : on.AccessCodeHash ?? (_setup.PinSet ? "set" : null),
            Language = Language,
            ToastWarnings = ToastWarnings,
            MarkReadOnClose = MarkReadOnClose,
            CloseCriticalAfterSeconds = closeCritical,
            CloseErrorAfterSeconds = closeError,
            CloseWarningAfterSeconds = closeWarning,
            CloseAfterSeconds = closeAfter,
            NotifyErrors = NotifyErrors,
            Updates = on.Updates with { CheckDaily = CheckUpdates, IncludePreReleases = IncludePreReleases },
            OpenOnStartup = OpenOnStartup,
            StartWithWindows = StartWithWindows,
            OpenOnFirstConnect = OpenOnFirstConnect,
            KestrelPort = port,
            HttpsEnabled = HttpsEnabled,
            HttpsPort = httpsPort,
            CertificateFile = string.IsNullOrWhiteSpace(CertificateFile) ? null : CertificateFile.Trim(),
            VoiceOn = VoiceOn,
            GuidedTours = GuidedTours,
            TourVoice = TourVoice ?? "",
            WizardGuide = WizardGuide,
            PointingModel = PointingModel,
            AllowBeeps = AllowBeeps,
            BeepFrequency = pitch,
            BeepDuration = length,
            LogRetentionDays = days
        };
    }

    // Only the boxes changed on this page, over the list saved now: what another page hid or showed meanwhile stays,
    // and so do names this version does not know.
    private ServerSettings WithMenuChanges(ServerSettings on) => on with
    {
        HiddenMenuItems = _menuChanges.Aggregate(
            on.HiddenMenuItems, (hidden, change) => MenuItems.With(hidden, change.Key, change.Value))
    };

    // The settings as they were read, and what saving the page untouched would have made of them.
    private ServerSettings? _loaded, _asShown;

    /// <summary>Saves them. False, with a message, if a value cannot be used.</summary>
    public bool Save()
    {
        try
        {
            _ = Typed(_setup.Get());
        }
        catch (FormatException e)
        {
            ErrorMessage = e.Message;
            return false;
        }
        var pin = NewPin.Trim();
        if (pin.Length > 0 && !SettingsValidator.IsPin(pin))
        {
            ErrorMessage = "The PIN is three digits";
            return false;
        }
        if (LanEnabled && pin.Length == 0 && !_setup.PinSet)
        {
            ErrorMessage = "Network access needs a PIN";
            return false;
        }
        try
        {
            // Laid over the saved settings, which hold more than this page edits.
            _setup.Save(latest => WithMenuChanges(ThreeWay.Same(latest, _loaded) || _asShown is null
                ? Typed(latest)
                : ThreeWay.Merge(_asShown, Typed(_loaded!), latest)));
            // After the save, which may be refused: a new PIN is in force at once and sends every phone away.
            if (pin.Length > 0) _setup.SetPin(pin);
            if (NewCertificatePassword.Length > 0) _setup.SetCertificatePassword(NewCertificatePassword);
            Load();
            if (!_setup.SavesAreKept)
                ErrorMessage = "This is not written to disk and is lost when the server closes: see the warning on " +
                               "the Overview page";
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the settings, the message is for the person who typed them.
            ErrorMessage = e.Message;
            return false;
        }
    }
}
