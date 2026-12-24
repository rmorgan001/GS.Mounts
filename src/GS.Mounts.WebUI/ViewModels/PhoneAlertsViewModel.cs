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
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One of the webhook's extra headers, as edited.</summary>
public sealed class PhoneHeader
{
    /// <summary>Its name.</summary>
    public string Name { get; set; } = "";

    /// <summary>A value newly typed; empty keeps the saved one.</summary>
    public string Value { get; set; } = "";
}

/// <summary>The phone alerts as a person edits them. It holds no saved secret, only what has just been typed.</summary>
public sealed class PhoneAlertsViewModel : ObservableObject
{
    private const string Letters = "abcdefghijklmnopqrstuvwxyz0123456789";

    private readonly IPhoneSetup _setup;
    private readonly HashSet<string> _removed = [];
    private readonly Dictionary<AlertGroup, ChannelSet> _groups = [];
    private string? _error;
    // What a save would have written when the page was last filled.
    private PhoneAlertSettings _shown = new();

    /// <summary>The page's view of the settings.</summary>
    public PhoneAlertsViewModel(IPhoneSetup setup)
    {
        _setup = setup;
        Load();
    }

    /// <summary>The master switch.</summary>
    public bool On { get; set; }

    /// <summary>ntfy is on.</summary>
    public bool NtfyOn { get; set; }

    /// <summary>ntfy's server.</summary>
    public string NtfyServer { get; set; } = "";

    /// <summary>ntfy's topic.</summary>
    public string NtfyTopic { get; set; } = "";

    /// <summary>A new ntfy access token.</summary>
    public string NtfyToken { get; set; } = "";

    /// <summary>Pushover is on.</summary>
    public bool PushoverOn { get; set; }

    /// <summary>A new Pushover application token.</summary>
    public string PushoverApp { get; set; } = "";

    /// <summary>A new Pushover user or group key.</summary>
    public string PushoverUser { get; set; } = "";

    /// <summary>One device, or empty for all.</summary>
    public string Device { get; set; } = "";

    /// <summary>Critical alerts repeat until acknowledged.</summary>
    public bool Emergency { get; set; }

    /// <summary>Seconds between repeats, as typed.</summary>
    public string Retry { get; set; } = "";

    /// <summary>Seconds until repeating stops, as typed.</summary>
    public string Expire { get; set; } = "";

    /// <summary>The webhook is on.</summary>
    public bool WebhookOn { get; set; }

    /// <summary>A new webhook address.</summary>
    public string WebhookUrl { get; set; } = "";

    /// <summary>The body's shape.</summary>
    public WebhookFormat Format { get; set; }

    /// <summary>A new signing secret.</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>The extra headers.</summary>
    public List<PhoneHeader> Headers { get; } = [];

    /// <summary>Minutes between repeats, as typed.</summary>
    public string Cooldown { get; set; } = "";

    /// <summary>A message is sent when a condition clears.</summary>
    public bool SendCleared { get; set; }

    /// <summary>The channel whose test message has just gone.</summary>
    public ChannelSet? TestSent { get; private set; }

    /// <summary>Why the last test did not go.</summary>
    public string? TestProblem { get; private set; }

    /// <summary>The channel last tested.</summary>
    public ChannelSet? Tested { get; private set; }

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    /// <summary>Why the last save was refused.</summary>
    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            SetProperty(ref _error, value);
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    /// <summary>Why the saved secrets cannot be read.</summary>
    public string? SecretsProblem => _setup.SecretsProblem;

    /// <summary>A topic short enough to be guessed, and on a public server read by whoever guesses it.</summary>
    public bool TopicIsWeak => NtfyTopic.Length is > 0 and < 12;

    /// <summary>The last of a channel's sends.</summary>
    public PhoneStatus Status(ChannelSet channel) => _setup.Status(channel);

    /// <summary>A secret is saved, and not about to be removed.</summary>
    public bool IsSet(string name) => !_removed.Contains(name) && _setup.SecretsSet.Contains(name);

    /// <summary>The secret goes at the next save.</summary>
    public void Remove(string name) => _removed.Add(name);

    /// <summary>A new topic nobody will guess.</summary>
    public void RandomTopic() => NtfyTopic = "gsm-" + RandomNumberGenerator.GetString(Letters, 20);

    /// <summary>Another header.</summary>
    public void AddHeader() => Headers.Add(new PhoneHeader());

    /// <summary>A header goes, with its value at the next save.</summary>
    public void RemoveHeader(PhoneHeader header) => Headers.Remove(header);

    /// <summary>A group is sent on a channel.</summary>
    public bool Has(AlertGroup group, ChannelSet channel) => _groups[group].HasFlag(channel);

    /// <summary>Limit hit is not sent on a channel that is on: the phone is not told of it there.</summary>
    public bool LimitHitSilenced =>
        (NtfyOn && !Has(AlertGroup.LimitHit, ChannelSet.Ntfy))
        || (PushoverOn && !Has(AlertGroup.LimitHit, ChannelSet.Pushover))
        || (WebhookOn && !Has(AlertGroup.LimitHit, ChannelSet.Webhook));

    /// <summary>Ticks or unticks.</summary>
    public void Set(AlertGroup group, ChannelSet channel, bool on) =>
        _groups[group] = on ? _groups[group] | channel : _groups[group] & ~channel;

    /// <summary>Takes the saved settings again, dropping what was typed.</summary>
    public void Load()
    {
        var saved = _setup.Get();
        (On, NtfyOn, NtfyServer, NtfyTopic) = (saved.On, saved.Ntfy.On, saved.Ntfy.Server, saved.Ntfy.Topic);
        (PushoverOn, Device, Emergency) = (saved.Pushover.On, saved.Pushover.Device ?? "", saved.Pushover.Emergency);
        (Retry, Expire) = (Text(saved.Pushover.RetrySeconds), Text(saved.Pushover.ExpireSeconds));
        (WebhookOn, Format, Cooldown, SendCleared) =
            (saved.Webhook.On, saved.Webhook.Format, Text(saved.CooldownMinutes), saved.SendCleared);
        foreach (var group in Enum.GetValues<AlertGroup>()) _groups[group] = AlertGroups.Channels(saved, group);
        Headers.Clear();
        Headers.AddRange(saved.Webhook.HeaderNames.Select(name => new PhoneHeader { Name = name }));
        ClearTyped();
        ErrorMessage = null;
        _shown = Shown(saved.Pushover.RetrySeconds, saved.Pushover.ExpireSeconds, saved.CooldownMinutes);
    }

    // The settings as the page now shows them.
    private PhoneAlertSettings Shown(int retry, int expire, int cooldown) => new()
    {
        On = On,
        Ntfy = new NtfyChannel(NtfyOn, NtfyServer.Trim(), NtfyTopic.Trim()),
        Pushover = new PushoverChannel(
            PushoverOn, Device.Trim() is { Length: > 0 } device ? device : null, Emergency, retry, expire),
        Webhook = new WebhookChannel
        {
            On = WebhookOn, Format = Format,
            HeaderNames = [.. Headers.Select(h => h.Name.Trim()).Where(n => n.Length > 0).Distinct()]
        },
        Groups = new Dictionary<AlertGroup, ChannelSet>(_groups),
        CooldownMinutes = cooldown,
        SendCleared = SendCleared
    };

    /// <summary>Saves. False, with a message, if refused.</summary>
    public bool Save()
    {
        if (!Number(Retry, out var retry) || !Number(Expire, out var expire) || !Number(Cooldown, out var cooldown))
        {
            ErrorMessage = "Seconds and minutes are whole numbers";
            return false;
        }
        var typed = new Dictionary<string, string?>();
        foreach (var name in _removed) typed[name] = null;
        void Typed(string name, string value)
        {
            if (value.Trim() is { Length: > 0 } given) typed[name] = given;
        }
        Typed(SecretNames.NtfyToken, NtfyToken);
        Typed(SecretNames.PushoverApp, PushoverApp);
        Typed(SecretNames.PushoverUser, PushoverUser);
        Typed(SecretNames.WebhookUrl, WebhookUrl);
        Typed(SecretNames.WebhookSecret, WebhookSecret);
        foreach (var header in Headers.Where(h => h.Name.Trim().Length > 0))
            Typed(SecretNames.Header(header.Name.Trim()), header.Value);

        try
        {
            // Only what was changed here: another tab may have saved since this one was filled.
            var (shown, now) = (Shown(retry, expire, cooldown), _setup.Get());
            var settings = ThreeWay.Merge(_shown, shown, now);
            // A list is otherwise taken whole, which would drop a header another tab added, and its saved value.
            settings = settings with
            {
                Webhook = settings.Webhook with
                {
                    HeaderNames = ThreeWay.Elements(
                        _shown.Webhook.HeaderNames, shown.Webhook.HeaderNames, now.Webhook.HeaderNames)
                }
            };
            _setup.Save(settings, typed);
        }
        catch (Exception e) when (e is SettingsException or IOException or UnauthorizedAccessException
                                      or CryptographicException)
        {
            ErrorMessage = e.Message;
            return false;
        }
        Load();
        return true;
    }

    /// <summary>Saves what is shown, then sends a test message by one channel.</summary>
    public async Task TestAsync(ChannelSet channel)
    {
        (Tested, TestSent, TestProblem) = (channel, null, null);
        if (!Save())
        {
            // Shown where the test is, not only behind it.
            TestProblem = ErrorMessage;
            return;
        }
        TestProblem = await _setup.TestAsync(channel, CancellationToken.None);
        if (TestProblem is null) TestSent = channel;
        else PageFailures.Report(Failed, TestProblem);
    }

    private void ClearTyped()
    {
        NtfyToken = PushoverApp = PushoverUser = WebhookUrl = WebhookSecret = "";
        _removed.Clear();
    }

    private static string Text(int value) => value.ToString(CultureInfo.CurrentCulture);

    private static bool Number(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out value);
}
