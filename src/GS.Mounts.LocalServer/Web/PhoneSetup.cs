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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Localization;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The phone alerts' settings and secrets, for the settings page.</summary>
public sealed class PhoneSetup(
    ISettingsService settings, ISecretStore secrets, IReadOnlyList<IAlertSender> senders,
    Func<ChannelSet, PhoneStatus> status, IMonitor? monitor = null) : IPhoneSetup
{
    private static readonly ResourceManager Words = new(typeof(Strings));

    /// <inheritdoc />
    public PhoneAlertSettings Get() => settings.Server.PhoneAlerts;

    /// <inheritdoc />
    public IReadOnlyCollection<string> SecretsSet => secrets.Names;

    /// <inheritdoc />
    // Told only while something that is on lacks what it needs.
    public string? SecretsProblem => secrets.Problem is { } problem && Lacking() ? problem : null;

    private bool Lacking()
    {
        var phone = settings.Server.PhoneAlerts;
        bool Has(string name) => secrets.Names.Contains(name);
        return (phone.Pushover.On && !(Has(SecretNames.PushoverApp) && Has(SecretNames.PushoverUser)))
               || (phone.Webhook.On && !Has(SecretNames.WebhookUrl));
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
        // Checked and saved first: a refused setting leaves the secrets as they were.
        settings.UpdateServer(settings.Server with { PhoneAlerts = phone });
        foreach (var (name, value) in typed) secrets.Set(name, value);
        foreach (var name in before.Except(phone.Webhook.HeaderNames)) secrets.Set(SecretNames.Header(name), null);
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
        var result = await senders.Single(s => s.Channel == channel).SendAsync(
            new OutgoingAlert(PhoneEvent.Test, null, AlertCatalog.Phone("test"), AlertSeverity.Info, null, null,
                "GS.Mounts", words, null, 1, now, now, 0), token).ConfigureAwait(false);
        return result.Outcome == SendOutcome.Sent ? null : result.Problem ?? result.Outcome.ToString();
    }

    /// <inheritdoc />
    public PhoneStatus Status(ChannelSet channel) => status(channel);
}
