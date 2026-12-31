# Phone alerts (ntfy, Pushover, webhook)

Dec 16, 2026 · from @rob's spec, with the changes under "Changes from the spec as written".

## Purpose

GS.Mounts sends chosen alerts to the user's phone through ntfy, Pushover or a webhook, set up in Server Settings, so
that a mount left running unattended can still be heard about. It reuses the alert system (`IAlertService`,
`AlertCatalog`) and adds one subscriber beside the tray's `TrayNotices`. No driver changes; the only change to mount
code is the "park done" alert.

In scope: limit hits, link loss, faults, low voltage and park done; a cleared message when a condition
ends; a test button per channel; secrets kept out of the settings JSON.

Out of scope: email, SMS, a heartbeat to an outside monitor, replies from the phone, per-slot rules, and a link from a
notification to the dashboard (the web UI answers only on the server's own computer; LAN access is a project of its
own).

Every slot is covered at once. Each message names its mount ("GS Mount 2").

## Approaches

1. **A second subscriber to the existing alerts** (chosen). One place decides what to send; a queue and one sender per
   channel do the HTTP work. Mount code does not know phones exist.
2. Calls to a notifier from each place that detects a problem. Precise, but spreads network concerns through mount code
   and misses every alert added later.
3. A separate program that polls the server. Nothing changes in the server, but it is one more thing to install and
   run, and it dies silently.

## Alert groups

The user picks groups, not keys. The groups map to catalog keys in one place (`AlertGroups`), so a new key joins a
group by one line. Keys in no group are never sent.

| Group | Catalog keys | Severity | Default |
| --- | --- | --- | --- |
| Limit hit | `slot{n}.fault.Limit`, `slot{n}.fault.Park`, `slot{n}.stop.unconfirmed` (Critical), `slot{n}.meridian.flipOverdue` (Warning) | Critical / Warning | On; can be unticked per channel (Dec 17) |
| Faults | `slot{n}.fault.TimedOut`, `.fault.Pulse`, `.fault.Other`, `slot{n}.motion`, `slot{n}.slew`, `slot{n}.park.notsaved`; the client watchdog's `slot{n}.watchdog.moveaxis`, `.watchdog.gone`, `.watchdog.failed` (Critical), `.watchdog.warn`, `.watchdog.exitedtracking` (Warning) | Critical / Error / Warning | On |
| Link lost | `slot{n}.link`, `slot{n}.fault.Link`, `slot{n}.connect` | Error | On |
| Park done | `slot{n}.park.done` (new), Info, raised quiet when a park completes | Info | Off |
| Low voltage | `slot{n}.voltage` | Warning | On |
| Server | `server.emergencyStop`, `server.sleep`, `server.clock` | Warning | Off |

The client watchdog's keys are in Faults (docs/specs/client-watchdog.md); `slot{n}.watchdog.exited` (Info) is in no
group and is never sent.

`slot{n}.fault.Park` is raised only when a limit starts a park ("The … limit was reached; parking at …"), so it
belongs to Limit hit.

There is no "Park failed" group: nothing raises an alert for a failed park. One that fails arrives as `fault.TimedOut`,
`fault.Other` or `fault.Limit` (Critical, always sent), or as `slot{n}.slew` (Error, in Faults) when the target was
missed or unreachable.

## Sending rules

1. **News.** A new alert, one whose severity has risen, or one whose `Count` has risen (the alert service merges a
   repeat into the first alert). Quiet alerts are skipped, except Park done.
2. **Cooldown**, per key: 10 minutes after a key is sent (setting, 1–120).
   - Critical ignores it for a new alert (a new id): a limit hit again, or a link lost again, goes at once; after
     three in a cooldown, a fourth is held.
   - The warning that a program ended and left the mount tracking or moving (`slot{n}.watchdog.exitedtracking`) does
     not wait either, for each program gone: at once, three in a cooldown, a fourth held (2026-12-31).
   - Otherwise the news is held, and when the cooldown ends one message goes if the alert is still open: the alert
     itself, or "still happening, 14 times since 02:14" if it has already been sent. An event that repeated is sent the
     same way without "still happening", "2 times since 02:14" (2026-12-31), and either has the date, "12-30 18:13",
     where the first time was another day. Park done is sent as an ordinary Park done. What was held and resolved in
     the meantime is dropped.
3. **Cleared.** When a lasting condition that was sent is resolved **while its mount is connected**, one "cleared"
   message goes at the lowest priority ("GS Mount 1 · Link restored after 3 min"). Disconnecting or losing a mount
   resolves some alerts without curing them, so no message then. Nor does the
   warning that no flip was asked for (`slot{n}.meridian.flipOverdue`) get one once the mount has stopped tracking.
   Events never get one.
4. **Bursts.** ntfy, and Pushover below emergency, join alerts for one mount found within 2 s ("GS Mount 1 · 3 alerts:
   …"), at the highest priority among them. The webhook posts one body per alert, and each Pushover emergency goes by
   itself so that its receipt belongs to one alert.
5. **Critical always goes out**, whether or not its group is ticked (except Limit hit, which follows its own boxes since Dec 17), to every channel that is on. Removing the channel
   is the only way to stop it.
6. **Startup.** Alerts carried over from the last run (id ≤ `LastSaved`) are not sent.
7. **A crash.** `server.emergencyStop` raised as Critical ends the process, so it is sent on that path, waiting up to
   3 s, not left to the queue.

## Channels

Every send has a 10 s timeout. Severity is mapped to priority in the sender.

### ntfy

One POST per message to `<server>/<topic>`, the text as the body.

| Setting | Default | Notes |
| --- | --- | --- |
| Server URL | `https://ntfy.sh` | HTTPS required unless the host is on the LAN |
| Topic | none | Letters, numbers, `_`, `-`, up to 64. The UI offers a random one and warns about a short or guessable one |
| Access token | none | `Authorization: Bearer …`; a secret |

Headers: `Title` ("GS Mount 1 · Limit hit"); `Priority` Critical 5, Error 4, Warning 3, Info and cleared 2; `Tags`
`rotating_light` for Critical, `warning` for Error and Warning, `white_check_mark` for cleared and Park done. Details
are cut to keep the body under 4,096 bytes.

### Pushover

One form POST per message to `https://api.pushover.net/1/messages.json`.

| Setting | Default | Notes |
| --- | --- | --- |
| Application token | none | A secret |
| User or group key | none | A secret |
| Device | all | Optional |
| Emergency for Critical | On | Priority 2 |
| Retry every | 60 s | At least 30 s |
| Stop after | 30 min | At most 3 h |

Priority: Critical 2 (with retry and expire), or 1 with emergency off; Error 1; Warning 0; Info and cleared −1.
`title` is cut to 250 characters and `message` to 1,024; `timestamp` is the alert's `LastUtc`. When a priority-2 alert
is resolved or acknowledged in GS.Mounts, its retries are cancelled by the receipt. When `X-Limit-App-Remaining` falls
below 5% of the month's allowance, a Warning alert is raised.

### Webhook

One POST of a JSON body per message.

| Setting | Default | Notes |
| --- | --- | --- |
| URL | none | HTTPS unless on the LAN. **A secret**: a Discord or Slack address is itself a password |
| Format | GS.Mounts JSON | Or Discord, Slack-compatible |
| Signing secret | none | Sends `X-GSMounts-Signature: sha256=<HMAC of the body>`; a secret |
| Extra headers | none | Name and value pairs; values are secrets |

```json
{ "version": 1, "event": "raised", "group": "LimitHit", "key": "slot1.fault.Limit", "severity": "Critical",
  "slot": 1, "mount": "GS Mount 1", "title": "GS Mount 1 · Limit hit",
  "message": "The horizon limit was passed; the mount was stopped", "details": "…", "count": 1,
  "firstUtc": "2026-12-17T07:14:02Z", "lastUtc": "2026-12-17T07:14:02Z", "server": "OBS-PC" }
```

`event` is `raised`, `worse`, `repeated` or `cleared`. Discord and Slack get the title and message as `content` /
`text`.

## Server Settings: Phone alerts card

Beside the existing "Notify errors" setting, in the same `FieldHelp` style.

1. Master switch, "Send alerts to my phone", off by default.
2. A block per channel: its switch and fields; **Send test**, which sends "GS.Mounts test from OBS-PC" at normal
   priority directly (not through the queue or cooldown) and says in plain words what happened; a status line with the
   last send and last failure.
3. A table of groups by channels, a checkbox in each cell. Limit hit is ticked on every channel
   until the user unticks it (Dec 17; it was locked). While any channel is unticked a warning says the mount still stops
   but the phone is not told. Other Critical alerts, including those in Faults, are sent to every channel that is on
   whatever is ticked; Faults can be unticked for its Error alerts only.
4. Cooldown (10 min) and "Send a message when a condition clears" (on).

A secret shows as dots. The page is told only "set" or "not set", and sends a new value only when one is typed.

## Settings and secrets

```csharp
public sealed record PhoneAlertSettings
{
    public bool On { get; init; }
    public NtfyChannel Ntfy { get; init; } = new();
    public PushoverChannel Pushover { get; init; } = new();
    public WebhookChannel Webhook { get; init; } = new();
    public IReadOnlyDictionary<AlertGroup, ChannelSet> Groups { get; init; } = AlertGroups.Defaults;
    public int CooldownMinutes { get; init; } = 10;
    public bool SendCleared { get; init; } = true;
}
public sealed record NtfyChannel(bool On = false, string Server = "https://ntfy.sh", string Topic = "");
public sealed record PushoverChannel(bool On = false, string? Device = null, bool Emergency = true,
    int RetrySeconds = 60, int ExpireSeconds = 1800);
public sealed record WebhookChannel(bool On = false, WebhookFormat Format = WebhookFormat.GsMounts,
    IReadOnlyList<string> HeaderNames = default!);
[Flags] public enum ChannelSet { None = 0, Ntfy = 1, Pushover = 2, Webhook = 4 }
```

It is one new record in `ServerSettings`, added by a migration step with everything off.

Secrets (`ntfy.token`, `pushover.appToken`, `pushover.userKey`, `webhook.url`, `webhook.secret`,
`webhook.header.<name>`) are in `secrets.dat` beside the settings files, encrypted with DPAPI for the current user,
behind `ISecretStore` so tests use memory. The file is not part of settings export or support snapshots.

Validation: URLs, the topic's characters, retry ≥ 30, expire ≤ 10,800. Saving the card with a channel on and a needed
secret missing is refused, naming the field. A missing or unreadable `secrets.dat`, or an imported settings file, never
stops the settings loading: the channel is left unable to send and says so, on the card and as a notice.

The card saves only what was changed on it; the webhook's header names are merged one by one, so a header added in
another tab, and its saved value, survive a save from a page left open (Dec 24). A saved ntfy token is not sent to a
changed server: it is typed again, and the old one is removed before the changed server is saved, by the card or by
an import, and put back if the save is refused (Dec 24). The
topic is left out of the log and of support packages, in which the alerts are also switched off; a run with every mount
simulated, or on a support package, sends no alert but the test. File paths in an alert's text are not sent.

A support package is cleared again as it is made (Dec 24): the logs it takes may have been written by a version that
still logged the topic, so each `set_` line of a setting that holds a secret loses its value and the topic (of six
characters or more) is taken out wherever it stands; and the settings copy, which is the last one if no new copy
could be made, is cleared and switched off once more, or left out if it cannot be read.

## Failure handling and safety

No mount, poll, pulse-guide or command thread ever waits on the network.

- A bounded queue (500, oldest Info dropped first) and one sender per channel, so a slow server holds up only itself.
- Network errors, timeouts and HTTP 5xx retry after 5 s, 30 s and 2 min. After the third, a message whose alert is
  still open (Warning or worse) is tried every 2 min for the first hour and every 10 min after it, until it gets
  through; once the alert is over, Critical and Error messages are given up an hour after it ended (not an hour
  after they were queued), others at once, and no "cleared" goes for a message never sent, whether it was given up
  or refused by the service. One that is late says when it happened, and a "cleared" never goes before
  the message it clears. A message that gets through releases those waiting: up to three go separately, more go as
  one ("GS.Mounts · 39 alerts delayed"), each alert told once with its newest words on a line that starts with its
  time ("At 02:14: …"), and a "cleared" after its alert. A summary that fails and is joined to a later one counts for
  the alerts it told of. What waits with them and was never tried, such as a "cleared" kept behind its alert, is
  counted and goes in the same message; the alerts of a joined message each have their own line there (Dec 25).
  More news of an alert whose message is still waiting (a "still happening", or a rise in severity) takes that
  message's place and is not queued beside it (Dec 24); a rise in severity is tried at once, not at the old
  message's next try, and is joined or sent by itself as its new severity would be (Dec 25). Nothing queued
  survives a restart. 4xx and redirects are not retried or followed.
- A 429 stops that channel until its reset time or until **Send test** gets through; more than three messages held
  this way go as one, however lately they came (Dec 25). A Retry-After is taken for an hour at most. Pushover's `X-Limit-App-Reset` (read from Pushover
  only; a value that is no time counts as none) is the return of the month's allowance and is waited for when it is
  within 32 days, since hourly tries against a spent allowance would only be refused; one further off is taken for
  an hour. The wait is a minute at least, doubling with each 429 in a row (1, 2, 4 … 60 min) until a send or
  **Send test** gets through (Dec 24).
- A channel switched off drops what is waiting for it, and no "cleared" goes later for an alert dropped before
  anything was told of it, there or from a full queue (Dec 25). A clock set back does not stretch waits or
  cooldowns.
- A Pushover emergency cancel that fails is tried again for up to 3 h. At most 64 KB of any answer is read.
- A third failed retry, or a 4xx, raises `server.phone.{channel}` (new key, Warning, lasting), resolved by the next good send. That alert is
  never sent to the phone.
- On shutdown, up to 3 s for queued Critical messages: the alerts together, then any "cleared" whose alert got
  through. Sending pauses through Windows sleep; on waking, alerts older than 15 min go as one summary.
- Messages carry the mount name, alert text and details only, never the site's coordinates or file paths.

## Where the pieces go

| Piece | Where |
| --- | --- |
| `PhoneAlerts` (subscriber, queue) | `GS.Mounts.LocalServer/Hosting/`, beside `TrayAlerts.cs` |
| `AlertGroups` | `GS.Mounts.Abstractions/Monitoring/` |
| `IAlertSender`, `NtfySender`, `PushoverSender`, `WebhookSender` | `GS.Mounts.Infrastructure/Alerts/Phone/` |
| `ISecretStore`, `DpapiSecretStore` | `GS.Mounts.Infrastructure/Settings/` |
| `PhoneAlertSettings`, validator rules, migration | `GS.Mounts.Abstractions/Settings/`, `Infrastructure/Settings/` |
| Card and view model | `Pages/ServerSettings.razor`, `ServerSettingsViewModel` |
| Park done | `MountConnection` / pointing layer; catalog entry |
| Strings | `Strings.resx` and the four translations; help in the five languages |

## Tests and acceptance

Automated (fake sender, in-memory secret store, stub HTTP handler):

- A new Critical alert sends once on each channel that is on; the same key within the cooldown sends nothing; after it,
  one "still happening" with the count.
- A Warning that becomes Critical sends again; a Critical that drops to Warning does not.
- Limit hit is sent with its group unticked; nothing is sent with the master switch off.
- A resolved lasting condition sends one cleared message; an event never does.
- A second park after the cooldown sends Park done again.
- A link lost again within the cooldown of being restored: a Critical goes at once, others when the cooldown ends.
- No "cleared" when the mount was disconnected.
- Five alerts in 1 s arrive as one message. Alerts from before startup are not sent.
- ntfy and Pushover requests are as mapped and cut to length; the webhook body has the shape above and its HMAC
  verifies.
- HTTP 500 raises `server.phone.{channel}` after three retries, a Critical message still being tried; 400 does not retry; that alert is never queued.
- A sender that never answers does not delay `IAlertService.Raise` or a mount command.
- Secrets, the webhook URL included, are absent from settings JSON, settings export and support snapshot.

By hand: ntfy on an Android and an iPhone, a Simulator limit hit arriving within 10 s; a Pushover emergency ringing
until acknowledged and stopping when resolved in GS.Mounts; a webhook into Home Assistant firing on Critical; the
network cable out during a Critical alert, which arrives with its original time once it is back.

## Changes from the spec as written

- No dashboard link: no setting, no ntfy `Click`, no Pushover `url`.
- A rise in an alert's count is news, so a second park or a repeated event is sent.
- Critical ignores the cooldown for a new alert; no "cleared" for a mount no longer connected; a crash is sent on the
  way down.
- `fault.Park` is a limit's park, so it is in Limit hit. There is no Park failed group.
- The webhook URL is a secret, not a setting.
- A missing secret refuses a save from the card only, never a load or import.
- Dec 24: after an outage what piled up goes as one message, not each by itself; a reminder replaces the waiting
  message of its alert; a 429 always holds the channel for at least a minute and backs off; a Retry-After is capped at
  an hour, and so is a Pushover reset time more than 32 days off (a nearer one is waited for); **Send test** reports a channel that faults and does not fail the page.
