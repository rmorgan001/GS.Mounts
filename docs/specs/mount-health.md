# Mount health

Date: 2026-11-30. Status: approved and built. Addition of 2026-12-20, "Last Captured", is built (not yet seen on a real mount).

Sources: the owner's text for build specification sections 13.6 (Mount health, with the Overview layout of 13.1) and
13.5 "Health impact". The specification itself is not in this repository. Where this document says **(call)**, it is
the builder's proposal, not the owner's words.

## Intent

Each slot shows one health colour with a reason in words, so the owner sees at a glance which mount needs attention
and why.

## Goals

- Health per slot: the worst of a set of checks, with a dialog showing every check and how the colour was reached.
- An Overview with the new columns, and editable thresholds in a mount's Setup.
- Each alert says whether, and for how long, it colours health.

## Not goals

- Health raising alerts of its own.
- Mount-specific code in the Overview or the dialog.
- A Sky-Watcher or Celestron driver, or their checks.

## Anti-goals

It fails if colours flicker, if a mount stays coloured for something long over, if one problem is counted by two
checks, or if colour is the only sign.

## Constraints

- No hardware I/O in evaluating health. It must never delay a command, a poll or a pulse.
- The simulator is the benchmark: behaviour is proven by tests against it.
- Five languages. Theme colours only, readable in the night theme.

## Approaches

1. **Measure in the link** (chosen). The link keeps five minutes of figures and the health service reads them.
   Exact, but changes link code.
2. **Derive in the health service** from today's running totals. A five-minute p95 and longest wait cannot be got
   from totals, so ruled out.

## Colours

| Overall | When |
|---|---|
| Green | Connected, every check Ok |
| Amber | Working; at least one check Warning |
| Red | At least one check Error, or disconnected by a fault |
| Grey | No client connected by choice, or not configured. Other checks are skipped |

- Worst check wins. Unknown is ignored.
- A worse colour applies at once; a better one after it has held for 30 s. **(call)** Changes to and from Grey apply
  at once. While waiting to improve, the reason stays that of the shown colour, marked "recovering".
- **Disconnected by a fault** is: the link could not be reopened, a connection attempt failed, or reconnection after
  sleep failed. **(call)** It stays Red until a connection succeeds, the owner disconnects, or the server restarts.

## Checks

| Check | Measures | Amber | Red |
|---|---|---|---|
| Link state | Link state | Degraded | Serial fault, or disconnected by fault |
| Data freshness | Age of the latest position | > 2 x poll interval | > stale limit |
| Poll rate | Achieved / target | < 80 % | < 50 % |
| Round-trip time | p95 reply time, 5 min | > 2 x baseline | > 5 x baseline |
| Link errors | Failed requests per 100, 5 min, each counted once; fewer than 100 requests read as 100 | >= 1 | >= 5 |
| Pulse latency | Longest Express-lane wait of a pulse command | > 1 poll | > 3 polls |
| Pulse accuracy | p95 of actual - requested length, only while guiding | > 2 ms | > 10 ms |
| Alerts | Active alerts of the slot, by health impact | Amber impact | Red impact |
| Limits | Distance to horizon, meridian or axis limit | within 5 deg | reached |
| Configuration | Site, adapter, settings | a value reset to default | missing site or adapter |
| Clock | Time-sync status, server-wide | source unknown | none |
| Driver checks | From the driver | driver's | driver's |

How the figures are taken **(call)** unless stated:

- **Stale limit:** as the code has it, the longer of 5 poll intervals or 2 s.
- **Poll rate:** over the latest 20 polls, the sum of the intervals asked for divided by the time they took, so a
  change between idle and moving cannot show as a shortfall. Unknown until there are enough.
- **Baseline** (owner): median p95 over the first 10 minutes after connecting; before then the transport's expected
  round trip. The 10 minutes are sampled once a second. The baseline is never more than the expected round trip
  (2026-12-23), so that a link slow from the start is not taken as normal for itself. A link whose normal is slower
  has its round-trip factors raised in Setup.
- **Link figures:** kept in one-second buckets for 300 s, with a request count. p95 comes from the round trips in
  that time. Existing all-time statistics are unchanged. A request that fails is one failure there however many times
  it was tried, and the late reply to a read that was given up so that a Stop need not wait is none (2026-12-24); the
  all-time statistics still count every attempt. The replies to those attempts, if they then come late, are one late
  reply there between them, wherever each is found: waiting before a later command is sent, or in front of a later
  command's own reply, which is refused for it (2026-12-25). The link takes what comes late for the request that last
  went unanswered until it has seen as many late replies as that request had attempts without one; a command refused
  for a second reply after that is counted for itself.
- **Poll** (owner, 2026-11-30, in place of "exchange"): the longest whole poll of the same five minutes, as a
  pulse waits behind a poll under way. A driver that polls nothing is counted in mean exchanges. Only the first
  command of a group counts as waiting.
- **Guiding:** a pulse in the last 60 s. Pulse accuracy covers accepted pulses of the last 5 minutes, absolute error.
- **Limits:** the least angle to any limit in force. A tracking mount has its tracking allowance past an hour angle limit. Unknown when limits are off, none applies, or the mount is parked.
  A limit reached with its action set to Nothing is said as "limit reached, tracking is not stopped there" (2026-12-24;
  it was "nothing will stop the mount", but a move by hand is stopped at a limit whatever is chosen). Past two limits it
  is said only if nothing is done at either: what one of them does is still done.
- **Configuration:** adapter means the saved serial port is present on the computer. A reset value is remembered
  against its slot from loading until that slot is next saved by someone: what the server notes of a slot by itself
  as it starts (the hemisphere, a fork's latitude; sites.md) does not count (added 2026-12-25, from the review).
  Invalid settings are Red.
- **Clock:** unknown when the Windows Time service is stopped or set not to synchronise. Read every 60 s, off the
  health thread.

## Alerts and health

Each alert gains `HealthImpact` (None, Amber, Red) and `Kind` (Condition, Event). `Kind` replaces `Lasting`.
`AlertCatalog` defines every key once, with severity, kind and impact. A test fails if a raised key is not in it.
The Alerts check uses only these, not severity.

Rules (owner):

1. Slot alerts only. Server-wide alerts never colour a mount.
2. Alerts for what another check measures have no impact.
3. A Condition colours until resolved; an Event for 1 minute after it last happened (owner, 2026-12-21; it was 10 minutes); a Critical event
   until acknowledged. A Critical condition is no exception to the first rule (owner, 2026-12-31; it stayed Red until
   acknowledged, even once resolved), but one the server closed on before its end was seen stays Red until acknowledged.
   Disconnecting ends nothing, but a stop that was not confirmed is over once the mount has been connected again, as
   connecting stops both axes and waits until they are at rest.
4. Acknowledging removes an Event's colour, not an unresolved Condition's.
5. **(call, 2026-12-30)** A client's change of the site colours for as long as it stands and is unread, not for 1 minute;
   once it has ended it colours no more, and stays in the list as unread as it was. It ends only within the same run of
   the server: after a restart no push stands, so an unread one can still colour until it is read, also if the site is
   then changed on a page.

**(call)** "Acknowledge" is Mark read. An Event or Critical that happens again after being read colours again, without
becoming unread. Saved notices keep their effect across a restart; one saved by an older version takes its impact from
the catalog.

| Alert (key) | Impact | Kind |
|---|---|---|
| Limit fault, park at limit (`fault.Limit`, `fault.Park`) | Red | Critical |
| Slew or stop timed out (`fault.TimedOut`) | Red | Critical |
| Pulse restore failed (`fault.Pulse`) | Red | Critical |
| **(call)** Any other mount fault (`fault.Other`) | Red | Critical (raised as Error today) |
| **(call)** Slew missed or unreachable (`slew`) | Amber | Event |
| Pulse rejected (new) | Amber | Event |
| Repeated `!n` device errors (nothing raises it yet) | Amber | Event |
| Logged Error of the slot (`log.*`) | Amber | Event |
| Site changed by a client, raised by every push (`site.changed`) | Amber | Event, until acknowledged or, within the same run of the server, ended: matched to a saved site, gone back from, or the site changed on a page (2026-12-30; it was until acknowledged only) |
| Site changed by a client to a saved one, which the mount now uses (`site.matched`) | None | Event |
| **(call)** PHD2 not connected, snap port failure | Amber | Condition |
| Link lost, degraded, connect failed | None | Condition |
| Serial fault (`fault.Link`): stays, after the link is back, until the mount is tracking again or parked, as the other faults do. A hand move alone does not end it: the mount is still stopped (2026-12-24). A mount that was not tracking when the fault came lost nothing by it: for that mount it ends once the link is back and the mount's own fault is cleared, by a hand move or any other command (2026-12-25) | Amber | Condition |
| Low supply voltage, an axis moving or not as the mount says (`voltage`, `motion`). The voltage's ends when the supply next reads 11.0 V or more (`mount-gauges.md`), not at disconnecting only | Amber | Condition |
| **(call)** Position out of date | None | Condition |
| Late replies, resyncs, timeouts (nothing raises it yet) | None | Event |
| Poll rate below target, adapter not found (nothing raises them yet) | None | Condition |
| Missing site, setting reset | None | Condition |
| **(call)** Voice, page failures, site hemisphere, auto home, woke | None | Event |
| Clock source unknown (new), server-wide | None | Condition |
| Settings corrupt, recovered, migration failed, newer version | None | server-wide |
| Support data override | None | server-wide |
| **Emergency stop and STOP ALL** | **None** (owner, 2026-11-30) | server-wide, as now |

A mount's own Stop button changes no colour either.

## Types and parts

In `GS.Mounts.Abstractions`, as the owner gave them: `HealthStatus`, `OverallHealth`, `HealthCheckResult`,
`MountHealth`, `IMountHealthService`, `IHealthCheckProvider`.

- **(call)** `SlotContext` carries the slot number, its settings, the latest snapshot (or none) and link statistics.
  A provider must answer from what the driver already holds.
- One health service per mount session, implemented in `GS.Mounts.Infrastructure`, evaluating once a second. A
  provider that throws gives one Unknown check and never stops the others.
- One hour of overall changes, one entry per change, kept in memory.
- **(call)** `Name` is a stable key. `Reason` and `Explanation` are written in the server's language.

## Overview

Replaces the present table. One row per slot, 1 to 6.

| Column | Content |
|---|---|
| Health | Dot and reason ("OK · 3 clients", "Amber: poll rate 62% of target", "Red: serial fault, reconnecting", "Not connected", "Not configured"), and `⚠ N` for open alerts of Warning or worse. The cell opens the dialog; `⚠ N` opens Notices for that mount |
| Mount | Chooser name with ProgID beneath (copy button kept, **call**). Opens `/mount/{slot}` |
| Mount · driver · port | For example "EQ6-R · Sky-Watcher · COM5"; "—" if not configured |
| Clients | Connected COM clients, telescope and API; the pages' own is not counted |
| Poll (actual / target) | "81 / 50 ms", coloured by the poll rate check; "—" when not connected |
| Last Captured | **(call, 2026-12-20)** A button such as "Red ×1" or "Amber ×3", after Health, that opens the list of each Amber or Red run; empty when there were none |

Link, Fault, Control and Polls/s columns go. `⚠ N` counts open (unread, unresolved) alerts, so it can be non-zero on
a Green mount.

## Last Captured

Added 2026-12-20. The Overview shows only the colour now, so a mount that went Red at 2 am and recovered by 3 am looks
the same as one that never had a problem. Each slot also keeps a short record of what happened since the owner last
cleared it.

Owner's decisions: the record is **not** kept across a server restart, and clearing is **per server**, not per
browser, so one viewer clearing it clears it for all.

- **Episode:** a run of Amber or Red as shown (after the 30 s anti-flicker: a worse colour shows at once, so even a short
  blip is shown, and counted, for the whole wait before it clears), from the change away from Green until the
  change back to Green or to Grey. **(call)** Amber turning to Red inside a run is the same episode, and raises its
  worst colour. A run in progress when the owner clears is not counted again; the next run is a new episode.
- **Per slot, in memory:** episode count, worst colour reached, seconds spent Amber and seconds spent Red, and one
  entry for each episode: its start, worst colour, seconds Amber and Red, and whether it is still going. **(call)**
  The latest 100 episodes are listed; older ones still count in the totals. Counting seconds uses the clock the
  service already has, and a gap with no evaluations is not counted, as in the history.
- **Cell:** the column is headed "Last Captured" and holds one button, narrow on purpose: the worst colour and the
  count, for example "Red ×1" or "Amber ×3". Empty when there were none, so a quiet row means a quiet night. A dot and
  the word carry it, not colour alone.
- **Dialog:** the button opens a list, newest first: when each began (the time of day in the server's local time, with
  the date when not today), its worst colour, the time spent Amber and Red, and "Still going" for one that has not
  ended. Above it, the totals. The dialog holds the **Clear** button, which empties that slot's record for everyone
  and closes the dialog. **(call)** There is no "Clear all".
- **Not an alert:** it is a record kept from the overall changes. It never raises an alert, a sound or a notice, and
  it never changes a colour.
- A server restart clears every record. That includes the evidence of a Red disconnect, which a restart already ends.
- The per-check seconds and the one-hour timeline of the dialog are unchanged.

Not in this addition: the browser tab badge, and a 12 to 24 hour colour strip. Both were proposed and are left for
later.

## Health dialog

1. Headline, for example "Amber because poll rate is 62% of the 50 ms target".
2. All checks, worst first: dot, name, value and unit, thresholds, time in this state, explanation. Link state always
   shows.
3. Timeline of the last hour.
4. Links: this mount's Notices, Logs, Plot (the charts window), and Adjust thresholds
   (`/mount/{slot}/setup`, health section).
5. "How health is calculated": worst check wins, Unknown ignored, recovery after 30 s.

`MountHealthViewModel`, updating at most once a second.

## Setup

A "Health thresholds" section with defaults and Reset to defaults. Red must be worse than amber. **(call)** Editable:
freshness, poll rate, round trip, link errors, pulse latency, pulse accuracy, limits (amber only). Link state, alerts,
configuration, clock and driver checks are fixed. Stored in the slot's `health` object; settings schema 3, with a
migration from 2. An older server will treat the file as newer than it understands.

## Tests

- Worst-of; Unknown ignored.
- Grey for not connected and not configured; Red for a disconnect by fault.
- Anti-flicker with `FakeTimeProvider`.
- Every default threshold at its amber and red boundary.
- Round-trip baseline.
- Driver checks included and sorted worst first.
- Health never raises alerts.
- Overview: reason text in every state; `⚠` count matches; Poll colour matches its check.
- Alerts: server-wide and None ignored; Condition until resolved; 1 minute window; Critical events until acknowledged;
  acknowledging clears an Event, not an unresolved Condition; every raised key is in the catalog.
- Episodes: Green throughout is empty; Amber then Green is one Amber episode; Amber then Red then Green is one Red
  episode; two runs are two episodes; Grey ends a run; a flicker that returns inside the 30 s wait is one episode, not two, and a short blip counts for the whole wait;
  seconds Amber and Red are kept apart; a gap with no evaluations adds nothing; clearing empties one slot only and
  not a run in progress; a second viewer sees the same record; a new server starts empty; nothing is raised.

## Order of work

1. Alert catalogue and health impact.
2. Measurements: link figures, poll rate, limit distances, configuration, clock, rejected pulses.
3. Health service, thresholds and settings.
4. Overview, dialog, Setup, languages, help, `notices.md`, `PROGRESS.md`.
5. (2026-12-20) Episode record and the Overview cell.

## Left to the builder

Code names beyond those given, bucket storage, how distances to limits are computed, and page styling.
