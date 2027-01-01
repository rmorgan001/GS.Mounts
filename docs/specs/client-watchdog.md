# GS.Mounts client watchdog, Rules 1, 2 and 3: design

Dec 16, 2026 · @rob · from the owner's spec "GS.Mounts client watchdog — spec". Rules 1 and 2 are built (`229ae6f`); Rule 3 is added below (Dec 16, after the feasibility spike).

## Why

At an unattended or remote scope, nobody is there when NINA or PHD2 hangs, crashes or loses its connection. A `MoveAxis` left running slews into the pier, and a mount left tracking all night is exposed. The watchdog stops the first and parks the second.

## In this build

- **Rule 1:** a `MoveAxis` whose ASCOM client makes no call for the timeout is stopped.
- **Rule 2:** an unparked mount with a client that has been quiet, and no web UI use, for the gone-time is parked, or has tracking stopped, after a warning.
- Per-slot settings and a card on the slot's Setup page, the five alert keys, a status line with **Keep going**, logging, strings in five languages, help.

## Rule 3: a client process that has exited (added Dec 16)

**Spike result.** A COM call into the server can be traced to its calling program: `I_RpcBindingInqLocalClientPID` (called with a null binding inside a served call) returned the PowerShell client's process id on every call, on the server's MTA thread. Tried with PowerShell only; NINA and other clients are checked by hand. `ClientProcesses.TryGetCallerPid` already holds that call.

**Behavior.** With `WatchProcesses` on, a client whose program has exited is treated as gone within about a second, not after the MoveAxis timeout or the gone-time:

- If it owned a moving axis, that axis is stopped at once, as when an owner disconnects, raising `slot{n}.watchdog.moveaxis` (Critical) worded "NINA exited".
- Its entry is dropped, so a call that was in progress when it died no longer counts as activity. The wait still runs from the last call it made, and the log names the program as that last sign.
- An Info alert `slot{n}.watchdog.exited` names the program.
- If the mount is left tracking or moving (not parked), a Warning `slot{n}.watchdog.exitedtracking` also says so, in the **Faults** phone group (the owner's choice, Dec 22). Rule 2 counts any client's call, so another program that keeps calling would hide this one; nothing is done to the mount, since that program may be at work.
- It is **not** a disconnect: a mount left tracking is kept open and Rule 2 still parks it after the gone-time. Since 2026-12-30 the client is dropped from the count at once, as one whose object Windows has given up (below), rather than minutes later: **Disconnect** had left the mount connected for a program that was not there. So it is also dropped with the card off, and a mount with nothing left to wait for closes then. Not while its axis is still being stopped, and not with the card on and `WatchProcesses` off.
- Windows may release a dead program's object before the next one-second check, and the client is then no longer there for the check to find. So a client that is released without a disconnect is asked about at that moment: if its program has exited, the same `exited` alert is raised, and its axis is stopped as "exited". `exitedtracking` follows if the mount stays open and going: another client is still connected, or it was the last and the mount is kept for Rule 2. It is not raised when the session is about to close the mount. A program's exit is told of once, whichever finds it first, and however many clients it had (added Dec 24). A program with several clients has them all dropped, so where the mount would close once they had gone, no warning of one left tracking is raised (2026-12-30; until then the warning was owed to whichever client was released later).
- A program that is closed in the normal way disconnects and then exits. The check reads the connected clients first and asks about their programs afterwards, so when it finds a program gone it reads again whether each of its clients is still connected: one that has disconnected left, and is dropped without a word (added Dec 24).

**Identifying the program.** The first call from a client instance reads the caller's process id once and stores it on the entry, with the process's name and start time (read through a limited-query handle). Later calls only read the stored value, so the call path gains no system call. The start time guards against a reused process id. A process id that cannot be read (the caller is not on this computer, or Windows does not say) or a process that cannot be opened (an elevated client under a non-elevated server) is logged once for that instance and left unwatched; Rules 1 and 2 still cover it. Several instances in one program share one id and go together.

**Names everywhere.** Alert messages and the state line show the program name where Rules 1 and 2 said "A client": "Clients: NINA 2 s ago, PHD2 1 s ago". The name is the program's file name without a path or an extension.

**Setting.** `WatchProcesses`, on by default (only has an effect when the watchdog is on), a checkbox on the card with a tip in five languages. An old file loads with it on.

## A lost client does not close the mount (added Dec 17)

When a client's COM object is released without a disconnect (its program crashed or was killed, and Windows has run it down), the last such client no longer closes the mount if Rule 2 has something to do: the watchdog is on, the gone-time is set, and the mount is unparked and tracking or moving. The mount stays open and Rule 2 parks it (or stops tracking) after the gone-time. A client's own disconnect still closes the mount, and so does a lost client when the mount is parked or idle, the watchdog is off, or the gone-time is off. When Rule 2 has parked the mount, or stopped its tracking, and no client is connected (the web pages count as one while they are connected), the watchdog then closes the mount, as the last disconnect would, so that the serial port is free. A mount left open for a lost client is not held for ever: as soon as Rule 2 has nothing left to do (it has acted, the mount stopped tracking or parked, or the watchdog or the gone-time was turned off) and no client is connected, the watchdog closes it, whatever the action was; this also covers a failed park and the alert-only action. A server that COM started does not end while a mount is open, so it cannot exit under a mount kept for Rule 2. A hold (auto home, PEC capture, drift alignment, a run of Gym) delays Rule 2 but does not let the mount be closed: it may be left going when the hold ends.

## A normal disconnect does not park (decided Dec 23)

When the last client disconnects in the normal way, as NINA does when it is closed, the mount is closed and stops moving, but is **not** parked: the owner's choice. Rule 2 parks only a mount that is still open.

## Not in the watchdog

- Out of scope as in the spec: GoTo slews and pulse guides, motion the mount reports as idle, Alpaca.
- Server shutdown needs no rule: the server stops both axes itself as it ends. A server that crashes cannot be covered from inside it.
- A slew, park or move begun after the watchdog's stop of an axis ends the retries of that stop: it is not halted. That includes a move of an axis to an angle (the mount API's `AxisGoTo` and `AxisMoveSteps`), which has no rate (added Dec 24).

## How it works

**Recording activity.** The ASCOM call wrappers (`Get` and `Invoke`, in `ComObjectBase`) stamp the client. `ConnectionRegistry` keeps, per client instance id, the last call as a `Stopwatch` timestamp written with `Volatile.Write`, and a count of calls in progress. No lock and no allocation on the call path. A call still running counts as activity. Any call counts, read or write.

**Owners (Rule 1).** When a `MoveAxis(axis, rate ≠ 0)` from a client succeeds, the watchdog records that client as the axis's owner; another client's `MoveAxis` on the same axis changes it. `MoveAxis(axis, 0)`, abort, park, a limit stop or a fault clears it, and so does the owner disconnecting, which stops the axis at once. The hand control, gamepad and web UI moves are not owned and not watched.

**The watchdog.** One `ClientWatchdog` per mount session, checking once a second on its own timer, never on the mount thread and never waiting on a COM call. For each owned axis whose owner has been silent past the timeout it stops that axis through the pointing layer's command queue. The stop is re-sent up to three times, then confirmed by two position reads 500 ms apart. An axis whose move has ended goes back to tracking, which is not always slow (rate offsets for a comet or a satellite, or an altazimuth mount near the zenith, where the azimuth axis turns at many times the sidereal rate): so the reads are compared with where tracking alone would have taken the axis, within 0.02°, not with standing still, and a mount that is tracking is not taken to be still moving and given the harder stop, which turns tracking off (changed Dec 24). The time the axis had is the time between the two positions as the mount measured them, not as the watchdog's thread timed its reads: a busy computer holds the thread up beside a read, and at a fast tracking rate a tenth of a second is more travel than is allowed (changed Dec 25). If the axis still moves, both axes are stopped and `slot{n}.stop.unconfirmed` is raised as today, plus `slot{n}.watchdog.failed`.

**Rule 2.** Armed only when an ASCOM client has connected and sent a command this session, the mount is unparked and tracking or moving, and no auto-home, PEC capture or run of Gym is running on the slot and no drift alignment is running by itself (one waiting for a person does not count; a spiral search is stepped by hand, so there is nothing running to guard). The timer runs from the newest of any client's last call, the web UI's last activity (if it counts) and the last unpark, and is per slot. Five minutes before acting a Warning alert says when it will; any client call or web UI action cancels it. The whole warning is always given first: when a hold ends or the gone-time is shortened after it has already passed, the warning is raised then and the action comes a warn-time later. **Keep going** counts even when using the web UI does not. A page that is only open counts for nothing, the phone's hand control included: it shows the warning with its own **Keep going**. What a page does by itself is not a use of it: its reads of the mount, and the phone's setting again of the move rate it shows as it opens and at each read (only a rate someone picks is noted as chosen; changed Dec 24). At the gone-time the action runs: **Park** (stop any `MoveAxis`, then park at the chosen position; if that fails, stop tracking, stop both axes and raise Critical; a park that somebody stops is not a failure: nothing more is done, a Warning `gone` says the mount is not parked, and the wait starts again), **Stop tracking**, or **Alert only**. After acting the watchdog does nothing more on that slot until a client or the web UI commands it again. When using the web UI does not count, that is a command from the pages that sets the mount going: tracking turned on, a GoTo or other slew, a move of an axis, an unpark (added Dec 24). Like **Keep going** it is the owner's plain wish, so it arms the watchdog again, and the wait runs in full from that command, with the warning before anything is done; it does not act at once because the client's last call is long past. Each further such command starts the wait again, until a client calls, **Keep going** is pressed or the computer wakes; from then on the pages do not count again. An unpark does not end it (changed Dec 25, by the owner's decision): after the watchdog's own park the owner unparks from the pages, and tracking turned on from them later starts the whole wait, where before it brought the warning at once. An unpark by a program is a call of that program, and ends it as any call does. Any other use of the pages, a page that is open, and such a command before the watchdog has acted, still count for nothing when the box is unticked. A wait that the pages started again while they counted is kept when the box is then unticked. The state bar says what the watchdog did only until it is armed again; then it says armed, with the time it will act.

**While it acts (added Dec 24).** A park takes minutes. For as long as the watchdog's own park (or stop of tracking) is under way the state is *acting*, not armed: the bar says "Watchdog is parking the mount", with no time, no countdown and no **Keep going** button, and the warning stays open until the action is done. Only Stop (or a client's abort, or a new slew) ends the park, as above. A **Keep going**, or a use of the pages, that comes while it acts is too late: it does not end the action, the log says so, and it is taken as acted for, so that the bar goes on saying the watchdog is parking and afterwards that it parked the mount. Someone who comes after the action is done counts as before.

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
| `WatchProcesses` | on | |

The validator checks the ranges. **Park** can always be picked on the card, and the list of where to park then shows: the selected park position, Default with its degrees, then the saved ones. The card says that tracking is stopped instead only while the first of them is picked and no position is saved (changed Dec 29). What a slot set to Park does goes by the position picked for the watchdog (`ParkName`):

| `ParkName` | Saved by the user | What it does |
|---|---|---|
| none: the mount's own park position | none | stops tracking instead, with the reason in the warning, the alert and the log |
| none: the mount's own park position | one or more | parks at the mount's chosen position, the built-in Default included |
| Default | none, or any | parks at Default |
| a saved position | that one | parks there |

A name that is neither Default nor saved is a failed park, not a park somewhere else; with nothing saved at all, tracking is stopped, as in the first row. The card is "Client watchdog" on the slot's Setup page, in the usual field-help style.

## Alerts

| Key | Severity | Kind | Raised when |
|---|---|---|---|
| `slot{n}.watchdog.moveaxis` | Critical | Event | Rule 1 stopped an axis |
| `slot{n}.watchdog.warn` | Warning | Condition | Rule 2 will act soon; resolved by activity, or when it acts |
| `slot{n}.watchdog.gone` | Critical | Event | Rule 2 parked, stopped tracking, or found every client gone (Alert only) |
| `slot{n}.watchdog.failed` | Critical | Event | A watchdog park or stop did not complete |
| `slot{n}.watchdog.exited` | Info | Event | Rule 3: a client's program exited (names it, and whether an axis was stopped) |
| `slot{n}.watchdog.exitedtracking` | Warning | Event | Rule 3: a client's program exited and the mount is still tracking or moving |

The first four are in the phone alerts' **Faults** group (my call), so they reach the phone with the owner's channels; Critical goes to every channel that is on. `exited` is in no phone group: a program closing normally would be noise on the phone, and a stopped axis already raises `moveaxis`. Messages name the client and the time: "GS Mount 1 · MoveAxis stopped: NINA made no call for 10 s (axis 1 at 2.0°/s)". A client whose program is not known (process lookup off or failed) is named "A client" with its instance number.

**Logging** (mount session log, lines starting `Watchdog:`): the settings in force, and every change of them; each change between armed, not armed, held off and off, with the reason and the last sign of anyone; a client's program name when first known; each watched move, how it ended, and a stop before it is confirmed; **Keep going**; the warning and why it cleared; what it is about to do and what came of it; why the mount of a lost client was kept open or closed. Each stamp is not logged.

**Health:** `moveaxis`, `warn`, `gone` and `exitedtracking` colour the mount amber and `failed` red; `exited` colours nothing. The Critical ones colour until read.

**Status line:** on the slot's state bar, the clients ("Clients: 2 s ago, 1 s ago") and what the watchdog is doing: armed with what it will do and after how long, what it is doing while its own park or stop is under way, held off and by what, why it is not armed, or what it did and how long ago. Armed, it is an amber shield with the computer's time it will act ("Watchdog armed · parks at 20:27"), or, while a program has called in the last 10 seconds, how long a quiet it waits for; the same shield is on the phone's hand control and beside the mount on the Overview (the owner's choice, Dec 23). While the warning is open it is "Parking in 4:12" with a **Keep going** button that counts as web UI activity.

**Button on the Actions card (added Jan 1, 2027, the owner's wish):** **Watchdog on** / **Watchdog off**, below PEC, shown whenever the mount is connected. It changes `On` itself, so it and the box in Setup always agree, and it asks nothing first. A switch for the session alone was not taken: Setup would say on while the watchdog was off. Turned on, nothing is armed until a program calls; turned off during its own park, the park goes on. The phone's Actions page does not have it.

## Approaches

1. **One watchdog per session on its own timer, reading stamps the call wrappers write** (chosen; it is the owner's design). Cheap on the call path, testable with a fake clock, and a hung client cannot stall it.
2. Hook the pointing layer for ownership and stamps. Rejected: the layer does not know which client called.
3. Check inside each call. Rejected: a silent client makes no calls, so nothing would run.

## My calls, for the owner to check

- Rule 3 is built on the spike's result. A client's exit is not a disconnect, and it does not shorten Rule 2's gone-time.
- `exited` is Info and in no phone group.
- Both `MoveAxis` entry points that carry a client instance id (the ASCOM one and the mount API's `AxisSlew`) set an owner.
- The watchdog's alerts go in the Faults phone group.
- "No setup wizard running" is dropped from the guards: the wizard only writes settings and never connects or moves a mount. The other three guards stay.
- No settings migration is added; old files load with the defaults, as with phone alerts.

## Tests

With the Simulator, a fake clock and a fake process-free client registry: a silent client's axis stops at the timeout (±1 s) while a polling client's is never stopped; another client's calls do not keep it alive; `MoveAxis(0)` or abort stops the watch; the owner disconnecting stops the axis at once; a stop that does not take is re-sent, then both axes stop and `failed` is raised; a park, a move at a rate or a move to an angle begun just after the stop is not halted by the re-sent stop; Rule 2's warning at `GoneMinutes − WarnMinutes` and action at `GoneMinutes`, cancelled by a client call or **Keep going**; while its park runs the state is acting, and a **Keep going** or page use then neither ends the park nor hides afterwards that the watchdog parked the mount; with page use not counting, armed again after it has acted by a page command that sets the mount going (warning, then the action a second time), not by other page use, and still armed when the box is unticked afterwards; never armed for a slot only the web UI used, a parked mount, or during auto-home, a PEC capture or a drift alignment running by itself (each also on the simulator with the real target: the last client is lost during it, nothing is done while it lasts, and when it ends the whole warning comes, tracking is stopped and the mount is let go); the stop of a `MoveAxis` leaves a mount tracking with a large rate offset, or an altazimuth one near the zenith, tracking, and so it does with the watchdog's thread held up beside either of its two reads; everything the phone's pages do by themselves leaves the watchdog's stamp of page use untouched, and their timers do nothing else; a failed park turns tracking off and stops both axes; a call in progress counts as activity; a wake restarts timers; the stamp adds no measurable time to `PulseGuide`.

Rule 3, with a fake process table (no real processes): an owner whose program exits has its axis stopped within about a second and `moveaxis` raised naming it; a program exit with no owned axis only drops the entry and raises `exited`; a call in progress from an exited program stops blocking Rule 2; a reused process id (same id, different start time) counts as exited; an unreadable id or unopenable process is logged once and left to Rules 1 and 2; off means no lookup at all; the process id is read once per instance, not per call. One slow test uses a real short-lived child process. The exit does not disconnect or close the mount. A client released before the next check is still told of as exited, once, with `exitedtracking` while another program keeps the mount going or the mount is kept for Rule 2; a program with two clients and nothing for Rule 2 to do is told of with `exitedtracking`, once, while the mount tracks on for the second, and without it when both are released together; a released client whose program still runs is not; a program that disconnects and exits in the middle of a check is not told of as exited.

**By hand, on a Sky-Watcher mount:** Rule 3: start a `MoveAxis` from NINA and kill NINA from Task Manager: the axis stops within a couple of seconds, and the alert names NINA; manual `MoveAxis` from NINA then suspend NINA's process: the axis stops at the timeout; kill NINA after a sequence leaving the mount tracking: warning at 25 min, park at 30, phone alert received; same, but touch the web UI at 27 min: no park.
