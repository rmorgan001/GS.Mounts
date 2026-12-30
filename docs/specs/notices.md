# Notices

Date: 2026-11-29. Status: approved and built.

Notices grows out of Alerts (build specification section 13.5). It replaces Alerts in what the owner sees.

## Intent

The owner wants messages better organised, so they can be reviewed in one spot, with a menu entry showing how many
are new and unread.

## Goals

- One Notices page listing everything that went wrong or needs attention, grouped by mount.
- A left-menu entry with the unread count.
- Mark read, one (by clicking it), a mount's, or all; clear what has been read and is over.
- Unread notices survive a server restart.

## Not goals

- Confirmations such as "Saved", and live status banners (position out of date, restart needed).
- Client apps' refused driver calls.
- Warnings from libraries and the trace listener.
- Choosing new monitor entries. The owner decides that later.
- A second list beside alerts.

**It fails if** the list fills with noise or repeats, so that the unread number stops meaning anything.

## Approaches

1. **Grow the alerts** (chosen). An Info level, one shared path for page failures, warnings picked one by one.
   Controlled and readable, and counts, repeats, corner messages, tray and export already work. Each source must be
   hooked up, and a future one could be missed.
2. **Build from the monitor log.** Less code, but noisy, some messages read as log lines, unlogged page failures
   still need hooking up, and it ties notices to logging.
3. **A separate notice store.** Two lists to review.

Each alert also says how it colours its mount's health: see `mount-health.md`. The catalogue of keys is
`AlertCatalog`.

## Levels

`Info`, `Warning`, `Error`, `Critical`. Advisories, heads-ups and notifications are all Info. Info is the lowest.

## What is collected

| Source | Level | Kind | Corner message / Windows |
|---|---|---|---|
| Everything that raises an alert today | unchanged | see below | unchanged |
| Every logged Error | Error | event | unchanged |
| A refused or failed action on a page or dialog | Warning | event | none: the banner is there |
| A mount connected with no site; a new site in the other hemisphere | Warning | event | as warnings |
| A client changed a mount's site, also on a mount that had its own values already (`sites.md`) | Warning | event | as warnings |
| A client gave a mount a site that is a saved one, which it now uses (`sites.md`) | Info | event | none |
| A tracking limit reached, if no alert already says so | Warning | event | as warnings |
| Voice failed | Warning | event | as warnings |
| The environment file could not be written | Warning | event | as warnings |
| Monitor entries dropped | Warning | event | as warnings |
| The computer woke and the server is reconnecting; a mount reconnected | Info | event | none |
| An auto home finished (not one stopped or failed); unread again after an earlier one was read | Info | event | none: the page that watched it shows a pop-up with the result |

- **Page failures** are the messages now shown in error banners (`ErrorMessage`, `_error`), including input the page
  rejects. A mount's slot where the page has one, otherwise Server. They are reported when the failure happens, not
  when the banner is redrawn. Live faults shown in banners are already alerts and are not reported again.
- **One event, one notice.** A failure that is also logged as an Error, or already raises an alert, appears once.
- **Repeats** of the same text for the same slot count up (`×12`), numbers in the text being ignored, as logged
  errors are treated now.

## Condition or event

- A **condition** lasts until the program sees it end: the watcher's conditions, link, faults, slew, connect,
  sleep, snapshot failure.
- An **event** is over as soon as it happens: logged errors, page failures, load warnings, unusable log folder,
  emergency stop, and the new sources above.

## Read and clear

- **Unread** is any notice not marked read, whether or not its condition has ended. "Acknowledge" is renamed
  **Mark read**.
- A repeat of an unread notice counts up, and keeps the worst level it has reached until it is read: a lower level
  would hide a failure nobody has seen, and listing it anew would end the first one while its condition goes on, which
  tells a phone that it has cleared. Once a notice is marked read, the same thing happening again is listed
  as a new, unread notice (owner, 2026-12-05).
- **Remove read** removes notices that are read and over (events, and ended conditions). A read condition still
  present stays.
- **Mark all read** takes what the tab's filters show, past the first page too, and leaves what the search box or the
  severity list hides (2026-12-24). It takes what they showed when the list was last drawn: a notice that comes between
  the drawing and the click is left unread, and still gets its corner message.
- Opening the page marks nothing read.

## Screens

Menu, just above Logs: `Notices (3)`. No number when nothing is unread. The number takes the colour of the most
serious unread notice (see **Colours of the levels** below).

```
Notices                    [Mark all read] [Remove read] [Export]
[Unread (3)] [Read (5)]    Mount: All v    Level: All v

Mount 1                                             [Mark read]
  Error    22:14  Slew timed out
  Warning  21:50  Position is out of date     x4
Server                                              [Mark read]
  Info     20:02  The computer woke; reconnecting
```

- Route `/notices`; `/alerts` redirects to it.
- Opens on **Unread**. These two tabs replace the state filter.
- Groups: mounts by number, then Server; empty groups are hidden. Newest first within a group.
- Each row keeps the go-to-mount and go-to-logs links, details, count, and an ended mark.
- **Tabs** (owner, 2026-12-21): the Notices page has one tab for each mount and one for the server, in place of the
  mount filter and the groups. A tab shows one circle with how many unread notices it holds, in the colour of the most
  serious (owner, 2026-12-24; before, a red and an amber count), and the page opens on the tab with the most critical
  notices, then errors, then warnings, then information, else on Mount 1 (or on the mount the address names; an
  address whose `slot` is not a mount or the server names none, here and on the Logs page). Mark all read,
  Remove read, the Unread and Read tabs, the severity filter and Export CSV all act on the tab you are on, and the
  export file is named for it. The header badge (and the "more" button of the corner messages) goes to the Notices
  page (owner, 2026-12-21); the slide-over panel is gone.
- **No "Go to" link, and the logs link opens the session log** (owner, 2026-12-21): a notice no longer links to its
  mount. "Session log at that time" opens the Logs page on the newest session log that holds that time, five minutes
  either side; if no session log does (the session log is off), it opens the live monitor as before.
- **A click marks a notice read** (owner, 2026-12-21); a notice has no Mark read button of its own. An unread notice
  says so when pointed at, and can be marked from the keyboard with Enter or Space. A click on one of its links marks
  it too. **(call)** The buttons at the head of a group and "Mark all read" stay.
- **Unread and Read** (owner, 2026-12-27): the two buttons are **Unread (N)** and **Read (N)**, in place of Unread
  and All. A notice is on one list or the other: Unread holds only those not yet read, and Read only those read, one
  whose message was closed on a page among them. A notice marked read goes to Read at once. This withdraws the rule
  of 2026-12-21, under which one marked read on the page stayed on the Unread list, dimmed, until Remove read: the
  owner found the button saying "Unread (0)" over a list of dimmed notices. The order, the search and the severity
  list apply to both lists (owner, 2026-12-27), and each button's number is what its list holds as the search and the
  severity list narrow it. **(call)** A read notice that colours its mount again is on Unread, where a click quietens
  it; Mark all read is disabled on Read; Export CSV writes both lists, narrowed alike, since neither list now holds
  everything; a row is no longer dimmed for being read, only for having ended.
- **Messages at the foot of a page** (owner's report, 2026-12-27): the strip that holds them has the page's colour
  for its own, so that the page does not show through the gaps between several messages, and it ends beside the
  messages in the corner with the bar that scrolls it at its own edge. The developer's Make test notices button adds
  one more message at the foot with each press, so that many can be had at once.
- **Colours of the levels** (owner, 2026-12-28; before, errors and critical notices shared one red): in the Day and
  Dark themes critical is red, errors orange, warnings yellow, information blue, and any other message green. Dusk,
  Night and Custom keep to their theme's colours (Night is red only, to keep night vision; each notice names its
  level). The colours are one set of names in the style sheet (`--level-critical`, `--level-error` and so on), used by
  the Notices rows, the messages at the foot of a page, the pop-up messages, every count, and the dot beside a mount.
  The tray picture's spot is red, orange or gold for the worst thing still so. The mounts' health colours are a
  different thing and are unchanged.
- **A message and its notice have one colour** (owner's report, 2026-12-28): a message box at the foot of a page has
  the colour of the notice that tells of it: what the page told of its own failure, or an alert in just the same words,
  as a mount's fault is. Closing such a box marks that notice read. A box that no notice tells of has the level the
  page gives it: a mount's failure an error, its fault critical, a stale position and other cautions a warning, a
  refusal or failure a warning, and a hint none (green). A success stays green.
- The header badge and its panel stay (separate windows rely on them), grouped the same way. The badge shows
  unread, with a count of its own for critical, errors, warnings and information (owner, 2026-12-28; four fit the
  header of a 900-pixel window). Its total equals the menu's. A pop-out window has no header, and the counts float
  in its corner: at 360 pixels wide or less (the hand control, actions and gauges windows) four would cover the
  mount's name, so only the critical and error counts show where there are any (owner: "if not just show errors and
  critical"). The button's tip still tells all four.
- Menu dots and the tray picture mean "something needs attention now" (owner, 2026-11-30). They count unread
  conditions not yet ended, Warning or worse, and this run's unread events that are Error or Critical, such as
  logged errors and the emergency stop. Warning events, page failures, Info and anything saved by an earlier run
  never do.
- The tray menu entry reads Notices, with the unread count.

## On a mount's pages

Owner, 2026-12-24. Each mount has a tick for each level, on its Setup tab. On that mount's pages and pop-out windows
the badge and the corner messages show only the ticked levels, for notices from any mount and the server. Critical and
Error are ticked to start with. The ticks only hide: warnings still pop up only with the server setting on, and Info
never pops up. The Notices page, the menu count, the menu dots and the tray are unchanged, so on a mount's page the
badge's total can be less than the menu's.

One notice is outside these choices (2026-12-26): that of a change of version
([settings-backups.md](settings-backups.md)). Its message shows on every page on the computer, whatever is
ticked and though warnings do not pop up, until it is closed or marked read. Closing it marks it read. The badge
follows the ticks as before. The phone hand control (`/hc`) shows no notices, this one included, as before.

While Critical is unticked the card says so (2026-12-24): that mount's pages and pop-outs will show no badge and no
corner message for a safety stop or a mount that may still be moving, and the Notices page and the menu still show
them. The tick is still the owner's to take off.

## Saving

- `notices.json` in the data folder, holding the same limit: for each mount, and for the server, the last 99 Error or
  Critical, the last 99 Warning and the last 99 Info (owner, 2026-12-21). As a new notice is added the oldest of its
  group goes first (first in, first out), read or not.
  A condition that has not ended is passed over (2026-12-24): it may be colouring its mount's health, and nothing would
  raise it again. So a group holding 99 conditions that are all still present grows past 99 until they end.
- Saved shortly after a change and at shutdown. Not written under `/simulate-all` or a bad data folder override.
- A save that fails, as when another program has the file open, is tried again every 10 s until it is made, and one
  warning is logged. The save at shutdown is tried five times in all, half a second apart, and one warning is logged
  if the last of them fails.
- A damaged or unreadable file starts an empty list and raises one warning; it never stops the server.
- At startup, saved conditions are marked ended; any still present is raised afresh. Numbering continues.
- Saved notices produce no corner message or Windows notification at startup. The notice of a change of version is
  raised afresh at each start until it is read, and does have a message.
- Included in support packages.

## Monitor log

Existing alerts log as now. The new sources add no log entry beyond what they already write.

## Also changes

- Wording in all five languages, the help sections, and the settings labels that say alerts.
- `docs/PROGRESS.md`. Build specification section 13.5 needs updating to match.

## Constraints

- Reporting a notice must never fail or delay the command that raised it.
- The simulator is the benchmark: behaviour is proven by tests against it.

## Left to the builder

- Code names (`Alert`, `IAlertService`) may stay; only what the owner sees must say Notices.
- Where the shared page-failure path lives (view models or the banner component), provided the rules above hold.
- Save timing and file format.
