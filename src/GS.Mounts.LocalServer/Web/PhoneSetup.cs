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
using System.Globalization;
using System.Resources;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Localization;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The phone alerts' settings and secrets, for the settings page.</summary>
public sealed class PhoneSetup : IPhoneSetup
{
    private static readonly ResourceManager Words = new(typeof(Strings));

    private readonly ISettingsService settings;
    private readonly ISecretStore secrets;
    private readonly IReadOnlyList<IAlertSender> senders;
    private readonly Func<ChannelSet, PhoneStatus> status;
    private readonly IMonitor? monitor;
    private readonly Action<ChannelSet>? works;
    private readonly IAlertService? alerts;
    private readonly Action? tokenSaved;
    // While a save is half done, a secret may look to be missing.
    private bool _saving;

    /// <param name="settings">The settings.</param>
    /// <param name="secrets">The secrets.</param>
    /// <param name="senders">A sender for each channel.</param>
    /// <param name="status">The last of a channel's sends.</param>
    /// <param name="monitor">Takes a line for each change.</param>
    /// <param name="works">Told of a channel whose test message got through.</param>
    /// <param name="alerts">Told of a channel that is on and cannot send; null tells nothing.</param>
    /// <param name="tokenSaved">Told that the user has typed an ntfy token, or removed it, once that is saved.</param>
    public PhoneSetup(
        ISettingsService settings, ISecretStore secrets, IReadOnlyList<IAlertSender> senders,
        Func<ChannelSet, PhoneStatus> status, IMonitor? monitor = null, Action<ChannelSet>? works = null,
        IAlertService? alerts = null, Action? tokenSaved = null)
    {
        (this.settings, this.secrets, this.senders, this.status) = (settings, secrets, senders, status);
        (this.monitor, this.works, this.alerts, this.tokenSaved) = (monitor, works, alerts, tokenSaved);
        // An import, too, can leave a channel on without its secret.
        settings.ServerChanged += (_, _) =>
        {
            if (!_saving) Tell();
        };
        Tell();
    }

    // Said at once, not when the first alert is lost.
    private void Tell()
    {
        if (alerts is null || !settings.Server.PhoneAlerts.On) return;
        foreach (var channel in Lacking())
        {
            var key = AlertCatalog.Phone(channel.ToString().ToLowerInvariant());
            if (alerts.All().Any(a => a.Key == key && !a.Resolved)) continue;
            alerts.Raise(key, AlertSeverity.Warning, null, "Phone", $"Phone alerts by {channel} cannot be sent",
                "A saved secret it needs is missing: type it again in Server Settings");
        }
    }

    /// <inheritdoc />
    public PhoneAlertSettings Get() => settings.Server.PhoneAlerts;

    /// <inheritdoc />
    public IReadOnlyCollection<string> SecretsSet => secrets.Names;

    /// <inheritdoc />
    // Told only while something that is on lacks what it needs.
    public string? SecretsProblem =>
        Lacking() is { Count: > 0 } lacking
            ? secrets.Problem
              ?? $"Nothing can be sent by {string.Join(" or ", lacking)}: a saved secret it needs is missing. Type it again."
            : null;

    private List<ChannelSet> Lacking()
    {
        var phone = settings.Server.PhoneAlerts;
        bool Has(string name) => secrets.Names.Contains(name);
        List<ChannelSet> lacking = [];
        if (phone.Pushover.On && !(Has(SecretNames.PushoverApp) && Has(SecretNames.PushoverUser)))
            lacking.Add(ChannelSet.Pushover);
        if (phone.Webhook.On
            && !(Has(SecretNames.WebhookUrl) && phone.Webhook.HeaderNames.All(n => Has(SecretNames.Header(n)))))
            lacking.Add(ChannelSet.Webhook);
        return lacking;
    }

    /// <inheritdoc />
    public void Save(PhoneAlertSettings phone, IReadOnlyDictionary<string, string?> typed)
    {
        // As it would be once saved.
        string? After(string name) => typed.TryGetValue(name, out var value) ? value : secrets.Get(name);
        void Need(string name, string what)
        {
            if (string.IsNullOrEmpty(After(name))) throw new SettingsException($"The {what} is missing");
        }

        if (phone.Ntfy.On && phone.Ntfy.Topic.Trim().Length == 0) throw new SettingsException("The ntfy topic is missing");
        if (phone.Pushover.On)
        {
            Need(SecretNames.PushoverApp, "Pushover application token");
            Need(SecretNames.PushoverUser, "Pushover user key");
        }
        if (phone.Webhook.On)
        {
            Need(SecretNames.WebhookUrl, "webhook address");
            foreach (var name in phone.Webhook.HeaderNames)
                Need(SecretNames.Header(name), $"value of the header {name}");
        }
        if (After(SecretNames.WebhookUrl) is { Length: > 0 } url && PhoneUrl.Problem(url) is { } problem)
            throw new SettingsException(problem);

        var oldPhone = settings.Server.PhoneAlerts;
        var before = oldPhone.Webhook.HeaderNames;
        // A token is for the server it was made on, and is not to be given to another.
        static string Server(PhoneAlertSettings of) => of.Ntfy.Server.Trim().TrimEnd('/');
        var moved = !Server(oldPhone).Equals(Server(phone), StringComparison.OrdinalIgnoreCase);
        if (moved && secrets.Names.Contains(SecretNames.NtfyToken) && !typed.ContainsKey(SecretNames.NtfyToken))
            throw new SettingsException(
                "The ntfy server has changed: type the access token for it, or remove the saved one");

        var lacked = Lacking();
        _saving = true;
        try
        {
            // The old server's token goes before the new server is saved: a message sent between the two would
            // otherwise carry it there. Its place is taken below by the one typed, or by none.
            var old = moved ? secrets.Get(SecretNames.NtfyToken) : null;
            if (old is not null) secrets.Set(SecretNames.NtfyToken, null);
            try
            {
                // Checked and saved before the rest: a refused setting leaves the secrets as they were.
                settings.UpdateServer(s => s with { PhoneAlerts = phone });
            }
            catch when (old is not null)
            {
                secrets.Set(SecretNames.NtfyToken, old);
                throw;
            }
            foreach (var (name, value) in typed) secrets.Set(name, value);
            if (typed.ContainsKey(SecretNames.NtfyToken)) tokenSaved?.Invoke();
            foreach (var name in before.Except(phone.Webhook.HeaderNames)) secrets.Set(SecretNames.Header(name), null);
        }
        finally
        {
            _saving = false;
        }
        foreach (var channel in lacked.Except(Lacking()))
            alerts?.Resolve(AlertCatalog.Phone(channel.ToString().ToLowerInvariant()));
        // The settings and which secrets were typed, by name: a secret's value is never logged.
        var changed = UiLog.Changed(oldPhone, phone);
        var typedNames = string.Join(',', typed.Keys.Order());
        if (changed.Length > 0 || typedNames.Length > 0)
            UiLog.Write(monitor, 0, "SavePhoneAlerts", typedNames.Length == 0 ? changed : $"{changed}|secrets:{typedNames}");
    }

    /// <inheritdoc />
    public async Task<string?> TestAsync(ChannelSet channel, CancellationToken token)
    {
        UiLog.Write(monitor, 0, "TestPhoneAlert", channel.ToString());
        var now = DateTime.UtcNow;
        var words = Words.GetString("PhoneTestMessage", CultureInfo.CurrentUICulture) ?? "Phone alerts work";
        SendResult result;
        try
        {
            result = await senders.Single(s => s.Channel == channel).SendAsync(
                new OutgoingAlert(PhoneEvent.Test, null, AlertCatalog.Phone("test"), AlertSeverity.Info, null, null,
                    "GS.Mounts", words, null, 1, now, now, 0), token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Said on the card, as the queue says it; the exception's text may hold an address with a token in it.
            Trace.TraceError("Phone test to {0} failed: {1}", channel, e.GetType().Name);
            result = new SendResult(SendOutcome.Retry, $"{channel} could not be used");
        }
        if (result.Outcome != SendOutcome.Sent) return result.Problem ?? result.Outcome.ToString();
        works?.Invoke(channel);
        return null;
    }

    /// <inheritdoc />
    public PhoneStatus Status(ChannelSet channel) => status(channel);
}
