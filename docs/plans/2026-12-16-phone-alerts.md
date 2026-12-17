# Phone Alerts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** GS.Mounts sends chosen alerts to the user's phone by ntfy, Pushover or a webhook, set up in Server Settings.

**Architecture:** A second subscriber to `IAlertService`. `PhoneRules` decides what to send (pure, clock passed in),
`PhoneOutbox` (one per channel) does joining, retries and holding, and an `IAlertSender` per channel does the HTTP.
Settings are a record in `ServerSettings`; secrets are in a DPAPI file of their own.

**Tech Stack:** .NET 10 (net10.0-windows), Blazor Server, xUnit + Shouldly, `System.Security.Cryptography.ProtectedData`.

**Spec:** `docs/specs/phone-alerts.md`

## Global Constraints

- No mount, poll, pulse-guide or command thread ever waits on the network. The one exception is the crash path, 3 s at most.
- Every HTTP call times out after 10 s.
- Secrets, the webhook URL included, never reach settings JSON, settings export, support snapshot, a log, an alert's
  text or the browser.
- Messages carry mount name, alert text and details only: no site coordinates, no file paths.
- Everything is off by default.
- Every user-facing string goes in all five resx files; every button has a `title` with a `Hint*` key; help in five languages.
- New source files carry the GPL header; public members have XML doc comments (the build fails without them).
- No commit or push unless the owner asks. Work on a branch `phone-alerts`.

## Differences from the spec

For the owner to accept or refuse when reading this plan.

1. **No settings migration and no version bump.** A new record with defaults loads from old files as it is, which is how
   other settings were added. Bumping the version would make an older build refuse the settings file.
2. **One shared `HttpClient`, not `IHttpClientFactory`:** the server is composed by hand where the senders are made.
3. **`ISecretStore` is in Abstractions**, so that the web pages' side can see it; the DPAPI store is in Infrastructure.
4. **The card has its own Save button**, and Send test saves the card first, then sends.

## Review Focus

- A flapping link (lost and restored every few seconds) with a Critical key: the phone must not get dozens of messages a
  minute. A Critical new alert ignores the cooldown, so check what flapping does and say so.
- A `secrets.dat` from another Windows user or computer: the server starts, the card says secrets cannot be read, and
  typing them again works.
- An HTTP error body or exception message that echoes a token or webhook URL: it must not reach the status line, the
  alert or the log.
- A settings file imported from another computer with channels on and no secrets: import succeeds, nothing is sent,
  one `server.phone.{channel}` alert says why.
- The server started with many old open alerts, or the master switch turned on while alerts are open: nothing is sent
  for them.

## File Structure

| File | Holds |
| --- | --- |
| `Abstractions/Settings/PhoneAlertSettings.cs` | settings records, `ChannelSet`, `WebhookFormat`, `PhoneUrl`, `SecretNames`, `ISecretStore` |
| `Abstractions/Monitoring/AlertGroups.cs` | `AlertGroup`, key patterns, defaults, locked groups |
| `Abstractions/Monitoring/PhoneMessages.cs` | `OutgoingAlert`, `PhoneEvent`, `IAlertSender`, `SendResult`, `PhoneStatus` |
| `Abstractions/Ui/IPhoneSetup.cs` | what the card reads and saves |
| `Infrastructure/Settings/DpapiSecretStore.cs` | `secrets.dat` |
| `Infrastructure/Alerts/Phone/{Ntfy,Pushover,Webhook}Sender.cs` | one channel each |
| `LocalServer/Phone/{PhoneRules,PhoneOutbox,PhoneAlerts}.cs` | deciding, delivering, wiring |
| `LocalServer/Web/PhoneSetup.cs` | `IPhoneSetup` |
| `WebUI/ViewModels/PhoneAlertsViewModel.cs`, `WebUI/Pages/PhoneAlertsCard.razor` | the card |

(All under `src/GS.Mounts.`.)

---

### Task 1: Settings, groups and catalog keys

**Files:** Create `PhoneAlertSettings.cs`, `AlertGroups.cs`; modify `ServerSettings.cs`, `SettingsValidator.cs`,
`AlertCatalog.cs`. Test `tests/GS.Mounts.Infrastructure.Tests/PhoneSettingsTests.cs`.

**Interfaces — Produces:**
- `ServerSettings.PhoneAlerts : PhoneAlertSettings` (default `new()`), the records as written in the spec, with
  `WebhookChannel.HeaderNames` defaulting to `[]` and `Groups : IReadOnlyDictionary<AlertGroup, ChannelSet>`.
- `enum AlertGroup { LimitHit, Faults, LinkLost, ParkDone, LowVoltage, Server }`
- `static AlertGroup? AlertGroups.Of(string key)`; `AlertGroups.Defaults` (every channel for LimitHit, Faults,
  LinkLost, LowVoltage; `None` for ParkDone, Server); `static ChannelSet AlertGroups.Channels(PhoneAlertSettings s,
  AlertGroup g)` (the dictionary's value, else the default; `LimitHit` is always all three).
- `AlertCatalog.ParkDone(int slot)` = `slot{n}.park.done` (Info, Event, no health);
  `AlertCatalog.Phone(string name)` = `server.phone.{name}` (pattern `server.phone.*`, Warning, Condition).
- `static string? PhoneUrl.Problem(string url)`: null if usable. HTTPS, or HTTP to localhost, a single-label or
  `.local` name, or a private or link-local address.

- [ ] **Step 1: Failing tests** `Each_catalog_key_of_the_spec_falls_in_its_group` (the spec's table, one `InlineData`
  per key, with `slot2.link.degraded`, `server.phone.ntfy` and `slot1.phd` expecting null);
  `Limit_hit_goes_to_every_channel_even_if_unticked`; `An_old_settings_file_loads_with_phone_alerts_off`;
  `Settings_survive_saving_and_loading` (a changed Groups entry included);
  `Plain_http_is_refused_away_from_the_local_network` (`http://ntfy.sh` refused; `http://192.168.1.5`,
  `http://nas.local`, `https://ntfy.sh` accepted); `Bad_values_are_refused` (topic `a b` and 65 characters, retry 29,
  expire 10801, cooldown 0 and 121).
- [ ] **Step 2:** `dotnet test tests/GS.Mounts.Infrastructure.Tests --filter PhoneSettings` → FAIL (does not compile).
- [ ] **Step 3:** Implement. Validator paths are `phoneAlerts.ntfy.topic` and so on. A null `PhoneAlerts` or channel is a
  problem, not an exception. An empty topic is accepted here.
- [ ] **Step 4:** Same command → PASS; `--filter AlertCatalog` on LocalServer.Tests → PASS.

### Task 2: Secret store

**Files:** Create `DpapiSecretStore.cs`; modify `Infrastructure.csproj`, `Directory.Packages.props`.
Test `PhoneSecretsTests.cs` (Infrastructure.Tests).

**Interfaces — Produces:**
- `interface ISecretStore { string? Get(string name); void Set(string name, string? value); IReadOnlyCollection<string>
  Names { get; } string? Problem { get; } }` (null or empty value removes).
- `SecretNames.NtfyToken = "ntfy.token"`, `PushoverApp = "pushover.appToken"`, `PushoverUser = "pushover.userKey"`,
  `WebhookUrl = "webhook.url"`, `WebhookSecret = "webhook.secret"`, `Header(name) = "webhook.header." + name`.
- `DpapiSecretStore(string? folder)`: whole file encrypted, `DataProtectionScope.CurrentUser`, written as the other
  stores are (temp file, then replace); `folder == null` keeps in memory.

- [ ] **Step 1: Failing tests** `A_secret_is_read_back_by_a_new_store`; `The_file_does_not_hold_the_secret_as_text`;
  `An_unreadable_file_is_a_problem_and_can_be_written_over` (garbage bytes: `Problem` not null, `Get` null, after `Set`
  `Problem` null); `Secrets_are_in_neither_export_nor_snapshot` (`SettingsFiles.ExportServer()` and every file of a
  `SnapshotService` snapshot: no file named `secrets.dat`, no secret's text).
- [ ] **Step 2:** `--filter PhoneSecrets` → FAIL. **Step 3:** Implement. **Step 4:** → PASS.

### Task 3: Senders

**Files:** Create `PhoneMessages.cs` and the three senders. Test `PhoneSenderTests.cs` (Infrastructure.Tests) with a
stub `HttpMessageHandler`.

**Interfaces — Produces:**
```csharp
public enum PhoneEvent { Raised, Worse, Repeated, Cleared, Test }
public sealed record OutgoingAlert(PhoneEvent Event, AlertGroup? Group, string Key, AlertSeverity Severity, int? Slot,
    string? Mount, string Title, string Message, string? Details, int Count, DateTime FirstUtc, DateTime LastUtc,
    long AlertId);
public enum SendOutcome { Sent, Retry, Refused, RateLimited }
public sealed record PhoneStatus(DateTime? LastSentUtc, string? LastFailure);
public sealed record SendResult(SendOutcome Outcome, string? Problem = null, string? Receipt = null,
    DateTime? NotBeforeUtc = null, bool QuotaLow = false);
public interface IAlertSender
{
    ChannelSet Channel { get; }
    Task<SendResult> SendAsync(OutgoingAlert alert, CancellationToken token);
    Task CancelAsync(string receipt, CancellationToken token) => Task.CompletedTask;
}
```
Each sender's constructor: `(HttpClient http, Func<PhoneAlertSettings> settings, ISecretStore secrets)`; it reads both
at each send. Timeouts, `HttpRequestException` and 5xx are `Retry`; 4xx is `Refused`; 429 is `RateLimited` with the
reset time; a missing secret is `Refused` naming it. `Problem` is made by the sender from the status and, for Pushover,
its `errors` array: never from a URL or an exception's text.

- [ ] **Step 1: Failing tests**
  `Ntfy_request_has_url_title_priority_tags_and_bearer` (Critical → `Priority: 5`, `Tags: rotating_light`; cleared → `2`,
  `white_check_mark`; a title with `·` arrives intact — send non-ASCII headers RFC 2047 encoded);
  `Ntfy_body_is_cut_under_4096_bytes`;
  `Pushover_critical_is_priority_2_with_retry_and_expire`; `Pushover_priorities_follow_severity` (Error 1, Warning 0,
  Info and cleared −1, Critical with emergency off 1); `Pushover_cuts_title_to_250_and_message_to_1024`;
  `Pushover_cancel_posts_the_receipt`; `Pushover_quota_below_5_percent_is_flagged` (`X-Limit-App-Limit`/`-Remaining`);
  `Webhook_body_has_the_shape_of_the_spec` (every property name and `event` value); `Webhook_signature_verifies`;
  `Discord_sends_content_and_Slack_sends_text`; `Extra_headers_are_sent`;
  `Status_codes_map_to_outcomes` (500 Retry, 400 Refused, 429 RateLimited); `No_problem_text_holds_a_secret` (a handler
  whose response and exception text contain the token and URL).
- [ ] **Step 2:** `--filter PhoneSender` → FAIL. **Step 3:** Implement. **Step 4:** → PASS.

### Task 4: The rules

**Files:** Create `LocalServer/Phone/PhoneRules.cs`. Test `tests/GS.Mounts.LocalServer.Tests/PhoneRulesTests.cs`.

**Interfaces — Consumes:** Tasks 1 and 3. **Produces:**
```csharp
public sealed record PhoneSend(ChannelSet To, OutgoingAlert Alert);
public sealed class PhoneRules(Func<PhoneAlertSettings> settings, Func<int, bool> connected,
    Func<AlertGroup, string> groupTitle, long after)
{
    public IReadOnlyList<PhoneSend> Pass(IReadOnlyList<Alert> alerts, DateTime nowUtc);
}
```
`To` is the channels that are on and ticked for the group, or all that are on for Critical. `after` is `LastSaved`.
Alerts seen while the master switch is off are remembered, not sent later. Keys in no group, and `server.phone.*`, are
never returned. Title is `"GS Mount 2 · Limit hit"`, without the mount for server alerts. "Still happening" message:
`"still happening, 14 times since 02:14"` (local time).

- [ ] **Step 1: Failing tests**, one each for the spec's sending rules 1–3, 5, 6:
  `A_new_critical_goes_to_every_channel_that_is_on`; `A_repeat_within_the_cooldown_is_held_then_sent_once_with_the_count`;
  `A_critical_new_alert_ignores_the_cooldown`; `A_warning_that_becomes_critical_goes_at_once`;
  `A_critical_that_drops_to_warning_sends_nothing`; `Held_news_that_resolves_is_dropped`;
  `Limit_hit_goes_with_its_group_unticked`; `Nothing_goes_with_the_master_switch_off_nor_after_it_is_turned_on`;
  `A_resolved_condition_sends_one_cleared`; `An_event_never_sends_cleared`; `No_cleared_for_a_mount_not_connected`;
  `A_second_park_is_news_after_the_cooldown`; `Quiet_alerts_are_not_sent_except_park_done`;
  `Alerts_saved_by_the_last_run_are_not_sent`; `An_error_logged_alert_is_in_no_group`.
- [ ] **Step 2:** `--filter PhoneRules` → FAIL. **Step 3:** Implement: state per alert id (count and severity seen,
  whether sent) and per key (last sent). `Pass` is also what releases held news, so it is called on a timer.
- [ ] **Step 4:** → PASS.

### Task 5: Delivery

**Files:** Create `LocalServer/Phone/PhoneOutbox.cs`. Test `PhoneOutboxTests.cs` (LocalServer.Tests) with a fake sender
and `FakeTimeProvider` (or the test project's existing manual clock).

**Interfaces — Produces:**
```csharp
public sealed class PhoneOutbox(IAlertSender sender, IAlertService alerts, TimeProvider time) : IAsyncDisposable
{
    public void Post(OutgoingAlert alert);          // never blocks
    public void Over(long alertId);                 // resolved or acknowledged: cancels an emergency's receipt
    public void Pause();  public void Resume();     // Windows sleep
    public Task StopAsync(TimeSpan wait);           // waits for queued Critical only
    public PhoneStatus Status { get; }
}
```
Queue of 500, the oldest Info dropped first. ntfy, and Pushover below emergency, join messages for one mount arriving
within 2 s (`"GS Mount 1 · 3 alerts: …"`, highest severity); webhook and emergencies go singly. `Retry`: after 5 s,
30 s, 2 min; then raise `AlertCatalog.Phone(channel)`, and Critical and Error go on every 2 min until 1 h old, others
are dropped. `Refused`: raise it, drop. `RateLimited`: nothing sent before `NotBeforeUtc`. `QuotaLow`: raise
`server.phone.quota`. A `Sent` resolves the channel's alert. After `Resume`, those older than 15 min go as one summary.

- [ ] **Step 1: Failing tests** `Five_alerts_in_a_second_arrive_as_one`; `The_webhook_and_emergencies_are_not_joined`;
  `Server_errors_retry_three_times_then_raise_the_channel_alert`; `A_critical_is_still_tried_for_an_hour`;
  `A_refused_message_is_not_retried`; `A_good_send_resolves_the_channel_alert`;
  `A_sender_that_never_answers_delays_neither_Post_nor_Raise` (under 100 ms);
  `Old_messages_after_sleep_become_one_summary`; `A_resolved_emergency_is_cancelled`;
  `Stop_waits_for_critical_only`; `A_full_queue_drops_info_first`.
- [ ] **Step 2:** `--filter PhoneOutbox` → FAIL. **Step 3:** Implement over one background loop per outbox.
- [ ] **Step 4:** → PASS.

### Task 6: Wiring, park done and the crash path

**Files:** Create `LocalServer/Phone/PhoneAlerts.cs`; modify `Hosting/Server.cs`, `Hosting/SafetyHandlers.cs`,
`Sessions/MountConnection.cs` (the `ParkedChanged` handler, about line 217). Tests `PhoneAlertsTests.cs`.

**Interfaces — Produces:**
```csharp
public sealed class PhoneAlerts : IDisposable
{
    public PhoneAlerts(IAlertService alerts, PhoneRules rules, IReadOnlyList<IAlertSender> senders, TimeProvider time,
        ISystemEvents? events = null);
    public void SendNow(Alert alert, TimeSpan wait);   // the crash path
    public PhoneStatus Status(ChannelSet channel);
}
```
It subscribes to `Changed`, runs `rules.Pass(alerts.All(), now)` on each change and each second, posts to the outboxes,
and tells them of resolved or acknowledged ids. An exception in a pass is traced and the next pass runs.
`SafetyHandlers` takes an optional `Action<Alert>? crashed`, called with a Critical `server.emergencyStop` after the
mounts are stopped and the notices saved. A successful park notes
`alerts.Note(AlertCatalog.ParkDone(slot), AlertSeverity.Info, slot, "Park", $"Parked at {name}", quiet: true)`.
`Server.cs` builds the store (`location.DataFolder`, memory when simulating all), one `HttpClient`, the senders and
`PhoneAlerts`, and disposes it (3 s) before the alert service.

- [ ] **Step 1: Failing tests** `A_raised_alert_reaches_the_sender`; `A_crash_is_sent_before_the_process_ends`
  (`SafetyHandlers` with a fake event: the fake sender has the message when `OnEnding` returns, and it returns within
  3 s with a sender that never answers); `A_park_notes_park_done` (Simulator slot in `SessionHarness`);
  `Mount_commands_do_not_wait_for_a_stuck_sender`.
- [ ] **Step 2:** `--filter PhoneAlerts` → FAIL. **Step 3:** Implement. **Step 4:** → PASS; then `--filter Safety` → PASS.

### Task 7: What the card reads and saves

**Files:** Create `IPhoneSetup.cs`, `LocalServer/Web/PhoneSetup.cs`, `PhoneAlertsViewModel.cs`; modify `WebUiHost.cs`
(optional `IPhoneSetup`), `Server.cs`. Tests `PhoneSetupTests.cs`.

**Interfaces — Produces:**
```csharp
public interface IPhoneSetup
{
    PhoneAlertSettings Get();
    IReadOnlyCollection<string> SecretsSet { get; }
    string? SecretsProblem { get; }
    void Save(PhoneAlertSettings settings, IReadOnlyDictionary<string, string?> secrets); // absent name: kept
    Task<string?> TestAsync(ChannelSet channel, CancellationToken token);                  // null: sent
    PhoneStatus Status(ChannelSet channel);
}
```
`Save` refuses, naming the field, a channel that is on without its secret (ntfy needs none; Pushover both keys;
webhook its URL), and a webhook URL `PhoneUrl.Problem` rejects; then saves settings and secrets together. The view
model holds no secret it was not typed into, and clears typed ones after saving. It offers `RandomTopic()`
(`gsm-` + 20 random letters and digits) and `TopicIsWeak` (under 12 characters).

- [ ] **Step 1: Failing tests** `A_channel_on_without_its_secret_is_refused_and_named`; `An_untyped_secret_is_kept`;
  `A_typed_secret_is_cleared_from_the_view_after_saving`; `Test_sends_at_once_and_says_what_went_wrong`;
  `An_imported_file_with_a_channel_on_loads_without_secrets`.
- [ ] **Step 2:** `--filter PhoneSetup` → FAIL. **Step 3:** Implement. **Step 4:** → PASS.

### Task 8: The card

**Files:** Create `PhoneAlertsCard.razor`; modify `Pages/ServerSettings.razor` (a `data-card="phone"` section after
`alerts`), `app.css`, the five resx files. Tests `PhonePageTests.cs`.

**Interfaces — Consumes:** Task 7's view model.

Contents as the spec's "Server Settings: Phone alerts card". Secrets are `type="password"` boxes, empty, with "set" or
"not set" beside them; a button removes a set one. Keys start `Phone`; tips `HintPhone*`. Group titles
(`PhoneGroup{name}`) are also the message titles, taken in the server's language.

- [ ] **Step 1: Failing tests** `The_page_has_the_phone_card`; `A_saved_secret_is_not_in_the_page`;
  `Limit_hit_is_ticked_and_locked`; `Faults_can_be_unticked`; `Every_phone_string_is_in_all_five_languages`.
- [ ] **Step 2:** `--filter PhonePage` → FAIL. **Step 3:** Implement.
- [ ] **Step 4:** `--filter "PhonePage|ButtonTip|Localiz"` → PASS.

### Task 9: Help, the whole suite, and a look

**Files:** `Help/Help{En,De,Fr,It,Zh}.razor` (section `phone` after `settings`, in the contents list too), this plan.

- [ ] **Step 1:** Write the help: each channel's setup, the groups, that Critical always sends, and that a public ntfy
  topic can be read by anyone who knows it. `--filter Help` → PASS.
- [ ] **Step 2:** Run all four test projects → all pass.
- [ ] **Step 3:** Run a server with its own `-datadir` and `-simulate-all`, point a webhook at a local listener, raise a
  Simulator limit hit, and check the body arrives and the card's status line shows it.
- [ ] **Step 4:** Record departures from this plan at its end. Tell the owner the four manual checks in the spec.

## Differences from this plan (recorded while building)

- Each channel's settings (and its Send test) are in a dialog opened from a short row on the card, at the owner's request; the card holds the master switch, the three rows, the groups table, the wait and Save.
- `AlertGroups.cs` is exempt from the "no caller writes a key of its own" test, as it lists patterns like the catalog does.
- Pushover Critical messages are never joined into one, whether or not emergency is on: the outbox does not read that setting.
- Senders share a small `HttpSender` base (timeout, outcomes) in `Infrastructure/Alerts/Phone`.
- Added `PhoneText` (group names in the server's language) and `PhoneAlertsViewModel.Headers`; `Send test` uses `AlertCatalog.Phone("test")` as its key.
- Not done live: a limit hit and a park on a configured simulator (the walk's slots were not set up). Both are covered by unit tests; a real "could not connect" alert was seen reaching a local webhook with the right body and a valid signature.
