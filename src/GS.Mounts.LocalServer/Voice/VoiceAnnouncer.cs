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
using GS.Mounts.Abstractions;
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
/// Says what the mounts that have voice turned on are doing, naming the mount, in the server's language. Nothing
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
    private readonly SlotNarrator[] _narrators =
        [.. Enumerable.Range(0, SlotSettings.SlotCount).Select(_ => new SlotNarrator())];
    private int _watching;
    // What is waiting to be said, one after another on a thread no mount waits for.
    private Task _saying = Task.CompletedTask;
    private readonly Lock _queue = new();
    private int _waiting;

    private readonly Func<string>? _language;

    /// <param name="settings">The slots' voices.</param>
    /// <param name="speech">The speakers.</param>
    /// <param name="monitor">The log.</param>
    /// <param name="language">The language the server is using; the saved one if not given.</param>
    public VoiceAnnouncer(ISettingsService settings, ISpeech speech, IMonitor monitor, Func<string>? language = null)
    {
        _language = language;
        _settings = settings;
        _speech = speech;
        _monitor = monitor;
    }

    /// <summary>Looks at the mounts from now on, until what is returned is disposed.</summary>
    public IDisposable Start(SlotManager slots) => new Timer(_ => Watch(slots), null, Every, Every);

    /// <summary>Looks at each mount once and says what is new.</summary>
    public void Watch(SlotManager slots)
    {
        // A look that runs long is not overtaken.
        if (Interlocked.Exchange(ref _watching, 1) != 0) return;
        try
        {
            for (var slot = 1; slot <= SlotSettings.SlotCount; slot++)
            {
                var narrator = _narrators[slot - 1];
                if (slots[slot].ActiveOrNull is not { } mount || !_settings.GetSlot(slot).Voice)
                {
                    narrator.Forget();
                    continue;
                }
                try
                {
                    foreach (var said in narrator.Next(mount.State.Current)) Say(slot, said);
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

    /// <summary>Says one thing about a mount, if its voice is on. Returns at once and never fails.</summary>
    public void Say(int slot, MountAnnouncement what)
    {
        try
        {
            var mount = _settings.GetSlot(slot);
            if (!mount.Voice) return;
            // After any of these, the slew under way has not completed.
            if (what is MountAnnouncement.Abort or MountAnnouncement.Stop or MountAnnouncement.Error)
                _narrators[slot - 1].Interrupted();
            var culture = CultureInfo.GetCultureInfo(_language?.Invoke() ?? _settings.Server.Language);
            var said = Word("Say" + what, culture);
            // By its name if it has one of its own, and by its number otherwise.
            var text = SlotLabel.OwnName(slot, mount.DisplayName) is { } name
                ? $"{name}, {said}"
                : string.Format(culture, Word("SayOfMount", culture), slot, said);
            Queue(slot, text, mount.VoiceName, mount.VoiceVolume);
        }
        catch (Exception e)
        {
            Log(slot, e);
        }
    }

    private void Queue(int slot, string text, string voice, int volume)
    {
        lock (_queue)
        {
            // A sound system that has stopped answering must not gather an endless backlog.
            if (_waiting >= MostWaiting) return;
            _waiting++;
            _saying = _saying.ContinueWith(_ =>
            {
                try
                {
                    _speech.Say(text, voice, volume);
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

    private void Log(int slot, Exception e) => _monitor.Log(
        MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, slot, $"Voice: {e.Message}");
}
