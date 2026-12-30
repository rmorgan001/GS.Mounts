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
using System.Resources;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.Localization;

namespace GS.Mounts.LocalServer.Voice;

/// <summary>
/// Says what the mounts that have voice turned on are doing, giving the mount's number, in the server's language. Nothing
/// here may fail or hold up a mount.
/// </summary>
public sealed class VoiceAnnouncer
{
    /// <summary>How often the mounts are looked at.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMilliseconds(250);

    private const int MostWaiting = 12;

    private static readonly ResourceManager Words = new(typeof(Strings));

    private readonly ISettingsService _settings;
    private readonly ISpeech _speech;
    private readonly IMonitor _monitor;
    private readonly IAlertService? _alerts;
    private readonly SlotNarrator[] _narrators =
        [.. Enumerable.Range(0, SlotSettings.SlotCount).Select(_ => new SlotNarrator())];
    private int _watching;
    // What is waiting to be said, one after another on a thread no mount waits for.
    private Task _saying = Task.CompletedTask;
    private readonly Lock _queue = new();
    private int _waiting;

    private readonly Func<string>? _language;
    private readonly IBeeper? _beeper;

    /// <param name="settings">The slots' voices.</param>
    /// <param name="speech">The speakers.</param>
    /// <param name="monitor">The log.</param>
    /// <param name="language">The language the server is using; the saved one if not given.</param>
    /// <param name="alerts">Where a failure is noted.</param>
    /// <param name="beeper">What sounds the beep for a completed slew, where beeps are allowed.</param>
    public VoiceAnnouncer(ISettingsService settings, ISpeech speech, IMonitor monitor, Func<string>? language = null,
        IAlertService? alerts = null, IBeeper? beeper = null)
    {
        _beeper = beeper;
        _alerts = alerts;
        _language = language;
        _settings = settings;
        _speech = speech;
        _monitor = monitor;
    }

    /// <summary>Looks at the mounts from now on, until what is returned is disposed.</summary>
    public IDisposable Start(SlotManager slots)
    {
        _slots = slots;
        return new Timer(_ => Watch(slots), null, Every, Every);
    }

    private SlotManager? _slots;

    // Only the phone has the mount open: what it does is not for the server's computer to announce unless that is wanted.
    // Opening and closing are said as the mount is opened or closed, before or after the client is counted: for those, whose doing it is.
    private bool PhoneOnly(int slot, MountAnnouncement what) => _slots?[slot] is { } s
        && !s.IsConnected(Web.MountPanel.Client)
        && (s.IsConnected(Web.MountPanel.PhoneClient)
            || what is MountAnnouncement.Connected or MountAnnouncement.Disconnected && s.ActingClient == Web.MountPanel.PhoneClient);

    /// <summary>Looks at each mount once and says what is new.</summary>
    public void Watch(SlotManager slots)
    {
        _slots = slots;
        // A look that runs long is not overtaken.
        if (Interlocked.Exchange(ref _watching, 1) != 0) return;
        try
        {
            for (var slot = 1; slot <= SlotSettings.SlotCount; slot++)
            {
                var narrator = _narrators[slot - 1];
                var beeping = _beeper is not null && _settings.Server.AllowBeeps;
                if (slots[slot].ActiveOrNull is not { } mount || !(_settings.GetSlot(slot).Voice || beeping))
                {
                    narrator.Forget();
                    continue;
                }
                try
                {
                    foreach (var said in narrator.Next(mount.State.Current))
                    {
                        Say(slot, said);
                        if (said == MountAnnouncement.SlewComplete) Beep();
                    }
                }
                catch (PositionStaleException)
                {
                    // Nothing is known of it yet.
                }
            }
        }
        catch (Exception e)
        {
            Log(0, e);
        }
        finally
        {
            Volatile.Write(ref _watching, 0);
        }
    }

    /// <summary>
    /// Says one thing about a mount, if its voice is on and the thing's area is not turned off. Returns at once and
    /// never fails.
    /// </summary>
    /// <param name="slot">The slot.</param>
    /// <param name="what">What to say.</param>
    /// <param name="detail">
    /// A name or figure the words have a place for. For a park it may be left out: it is the position the mount
    /// parked at, and none is named where no name stands for that place. With no mount connected it is the one chosen.
    /// </param>
    public void Say(int slot, MountAnnouncement what, string? detail = null)
    {
        try
        {
            var mount = _settings.GetSlot(slot);
            // After any of these, the slew under way has not completed, spoken of or not.
            if (what is MountAnnouncement.Abort or MountAnnouncement.Stop or MountAnnouncement.Error
                or MountAnnouncement.LimitReached)
                _narrators[slot - 1].Interrupted();
            if (!_settings.Server.VoiceOn || !mount.Voice) return;
            if (mount.VoiceMuted.Contains(what.Area())) return;
            var phoneOnly = PhoneOnly(slot, what);
            if (!mount.VoiceWhenPhoneOnly && phoneOnly)
            {
                _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, slot,
                    $"Voice: {what} not said, the phone is in use");
                return;
            }
            _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, slot,
                $"Voice: {what} said (phone only: {phoneOnly}, speak with phone: {mount.VoiceWhenPhoneOnly})");
            var culture = CultureInfo.GetCultureInfo(_language?.Invoke() ?? _settings.Server.Language);
            if (what == MountAnnouncement.Parked)
                detail ??= _slots?[slot].ActiveOrNull is { } active ? active.ParkedAt : DefaultPark.NameOf(mount.Park);
            var said = Word(what == MountAnnouncement.Parked && detail is null ? "SayParkedUnnamed" : "Say" + what,
                culture);
            if (detail is not null) said = string.Format(culture, said, detail);
            // The mount's prefix, its number unless changed; a blank one leaves the words alone.
            var prefix = (mount.VoicePrefix ?? slot.ToString(culture)).Trim();
            var text = prefix.Length == 0 ? said : string.Format(culture, Word("SayOfMount", culture), prefix, said);
            var urgent = what is MountAnnouncement.Error or MountAnnouncement.Stop or MountAnnouncement.Abort
                or MountAnnouncement.LimitReached;
            Queue(slot, text, mount.VoiceName, mount.VoiceVolume, urgent);
        }
        catch (Exception e)
        {
            Log(slot, e);
        }
    }

    private void Beep()
    {
        try
        {
            var server = _settings.Server;
            if (server.AllowBeeps) _beeper?.Beep(server.BeepFrequency, server.BeepDuration);
        }
        catch (Exception e)
        {
            Log(0, e);
        }
    }

    private void Queue(int slot, string text, string voice, int volume, bool urgent)
    {
        lock (_queue)
        {
            // A sound system that has stopped answering must not gather an endless backlog. A fault or a stop has
            // room of its own, so that a run of button presses cannot crowd it out.
            if (_waiting >= (urgent ? MostWaiting * 2 : MostWaiting)) return;
            _waiting++;
            _saying = _saying.ContinueWith(_ =>
            {
                try
                {
                    if (urgent) _speech.SayUrgent(text, voice, volume);
                    else _speech.Say(text, voice, volume);
                }
                catch (Exception e)
                {
                    Log(slot, e);
                }
                finally
                {
                    lock (_queue) _waiting--;
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private static string Word(string key, CultureInfo culture) => Words.GetString(key, culture) ?? key;

    private void Log(int slot, Exception e)
    {
        var message = $"Voice: {e.Message}";
        _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, slot, message);
        _alerts?.Note(AlertCatalog.Voice(slot), AlertSeverity.Warning, slot == 0 ? null : slot, "Voice", message);
    }
}
