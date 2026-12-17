# GS.Mounts client watchdog, Rules 1 and 2: design

Dec 16, 2026 · @rob · from the owner's spec "GS.Mounts client watchdog — spec"

## Why

At an unattended or remote scope, nobody is there when NINA or PHD2 hangs, crashes or loses its connection. A `MoveAxis` left running slews into the pier, and a mount left tracking all night is exposed. The watchdog stops the first and parks the second.

## In this build

- **Rule 1:** a `MoveAxis` whose ASCOM client makes no call for the timeout is stopped.
- **Rule 2:** an unparked mount with a client that has been quiet, and no web UI use, for the gone-time is parked, or has tracking stopped, after a warning.
- Per-slot settings and a card on the slot's Setup page, the five alert keys, a status line with **Keep going**, logging, strings in five languages, help.

## Not in this build (the owner's call, Dec 16)

- **Rule 3**, noticing a client process that has exited. Its way of getting the caller's process id from a COM call is unproven, so it is a separate feasibility step. Until it lands, a crashed client is caught by Rule 1 (after the timeout) and Rule 2 (after the gone-time).
- So `WatchProcesses`, the process id and name on the client entry, and `slot{n}.watchdog.exited` are not added now. A setting that does nothing would mislead.
- Out of scope as in the spec: GoTo slews and pulse guides, motion the mount reports as idle, Alpaca.

## How it works

**Recording activity.** The ASCOM call wrappers (`Get` and `Invoke`, in `ComObjectBase`) stamp the client. `ConnectionRegistry` keeps, per client instance id, the last call as a `Stopwatch` timestamp written with `Volatile.Write`, and a count of calls in progress. No lock and no allocation on the call path. A call still running counts as activity. Any call counts, read or write.

**Owners (Rule 1).** When a `MoveAxis(axis, rate ≠ 0)` from a client succeeds, the watchdog records that client as the axis's owner; another client's `MoveAxis` on the same axis changes it. `MoveAxis(axis, 0)`, abort, park, a limit stop or a fault clears it, and so does the owner disconnecting, which stops the axis at once. The hand control, gamepad and web UI moves are not owned and not watched.

**The watchdog.** One `ClientWatchdog` per mount session, checking once a second on its own timer, never on the mount thread and never waiting on a COM call. For each owned axis whose owner has been silent past the timeout it stops that axis through the pointing layer's command queue. The stop is re-sent up to three times, then confirmed by two position reads 500 ms apart. If the axis still moves, both axes are stopped and `slot{n}.stop.unconfirmed` is raised as today, plus `slot{n}.watchdog.failed`.

**Rule 2.** Armed only when an ASCOM client has connected and sent a command this session, the mount is unparked and tracking or moving, and no auto-home, PEC capture or spiral search is running on the slot. The timer runs from the newest of any client's last call, the web UI's last activity (if it counts) and the last unpark, and is per slot. Five minutes before acting a Warning alert says when it will; any client call or web UI action cancels it. At the gone-time the action runs: **Park** (stop any `MoveAxis`, then park at the chosen position; if that fails, stop tracking, stop both axes and raise Critical), **Stop tracking**, or **Alert only**. After acting the watchdog does nothing more on that slot until a client or the web UI commands it again.

**Time.** All timing uses a monotonic clock that the tests can replace, never the wall clock. After the computer wakes, every timer restarts from the wake time.

**Off means off.** With the watchdog off for a slot, no stamp, timer or owner is kept for it.

## Settings

A new `WatchdogSettings` record on `SlotSettings`, so an old file loads with the defaults and no version bump:

| Setting | Default | Range |
|---|---|---|
| `On` | off (the owner turns it on, Dec 16) | |
| `MoveAxisTimeoutSeconds` | 10 | 3–120 |
| `GoneMinutes` | 30 | 5–240, or null for off |
| `GoneAction` | Park | Park, Stop tracking, Alert only |
| `WarnMinutes` | 5 | 0–30, less than `GoneMinutes` |
| `UiCountsAsPresence` | on | |

The validator checks the ranges. **Park** is offered only when the slot has a park position; without one the default is **Stop tracking** and Park is greyed out. The card is "Client watchdog" on the slot's Setup page, in the usual field-help style.

## Alerts

| Key | Severity | Kind | Raised when |
|---|---|---|---|
| `slot{n}.watchdog.moveaxis` | Critical | Event | Rule 1 stopped an axis |
| `slot{n}.watchdog.warn` | Warning | Condition | Rule 2 will act soon; resolved by activity, or when it acts |
| `slot{n}.watchdog.gone` | Critical | Event | Rule 2 parked, stopped tracking, or found every client gone (Alert only) |
| `slot{n}.watchdog.failed` | Critical | Event | A watchdog park or stop did not complete |

All four are in the phone alerts' **Faults** group (my call), so they reach the phone with the owner's channels; Critical goes to every channel that is on. Messages name the client and the time: "GS Mount 1 · MoveAxis stopped: NINA made no call for 10 s (axis 1 at 2.0°/s)". The client's name is not known until Rule 3's process lookup, so until then messages say "A client" with its instance number.

**Logging:** each owner change, timer arm and disarm, warning and action goes to the mount monitor; each stamp does not.

**Status line:** on the slot's state bar, "Clients: 2 s ago, 1 s ago", and while the warning is open "Parking in 4:12" with a **Keep going** button that counts as web UI activity.

## Approaches

1. **One watchdog per session on its own timer, reading stamps the call wrappers write** (chosen; it is the owner's design). Cheap on the call path, testable with a fake clock, and a hung client cannot stall it.
2. Hook the pointing layer for ownership and stamps. Rejected: the layer does not know which client called.
3. Check inside each call. Rejected: a silent client makes no calls, so nothing would run.

## My calls, for the owner to check

- Rule 3 and `WatchProcesses` deferred, as above.
- Both `MoveAxis` entry points that carry a client instance id (the ASCOM one and the mount API's `AxisSlew`) set an owner.
- The watchdog's alerts go in the Faults phone group.
- "No setup wizard running" is dropped from the guards: the wizard only writes settings and never connects or moves a mount. The other three guards stay.
- No settings migration is added; old files load with the defaults, as with phone alerts.

## Tests

With the Simulator, a fake clock and a fake process-free client registry: a silent client's axis stops at the timeout (±1 s) while a polling client's is never stopped; another client's calls do not keep it alive; `MoveAxis(0)` or abort stops the watch; the owner disconnecting stops the axis at once; a stop that does not take is re-sent, then both axes stop and `failed` is raised; Rule 2's warning at `GoneMinutes − WarnMinutes` and action at `GoneMinutes`, cancelled by a client call or **Keep going**; never armed for a slot only the web UI used, a parked mount, or during auto-home, PEC capture or spiral search; a failed park turns tracking off and stops both axes; a call in progress counts as activity; a wake restarts timers; the stamp adds no measurable time to `PulseGuide`.

**By hand, on a Sky-Watcher mount:** manual `MoveAxis` from NINA then suspend NINA's process: the axis stops at the timeout; close NINA after a sequence leaving the mount tracking: warning at 25 min, park at 30, phone alert received; same, but touch the web UI at 27 min: no park.
