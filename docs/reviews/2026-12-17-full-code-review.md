# Full code review, December 17

Five fresh reviewers each read one area (Core and Abstractions; the drivers and Infrastructure; LocalServer Com,
Hosting and Sessions; LocalServer Web, Phone, Gamepad and the Desktop shell; WebUI and the five language files).
They read the code and ran nothing. This records what was found, what was fixed (each with a test that failed
first, or was checked against the old code), and what was left, with the reason.

## Fixed

| Area | Finding | Fix |
|---|---|---|
| Core, watchdog | Critical: a park at a saved position other than the chosen one left the old position saved, so the next connection took the counters to be there | `PointingLayer.ParkAt(position, name)` raises `ParkingAtNamed`, and the connection saves the name as the chosen park; a park already under way keeps its position |
| Core | Important: a stop that threw on axis 1 never told axis 2 | `StopBoth` tries each axis, then throws the first failure |
| Core | Important: the EQMOD PEC export ignored `ZeroPhaseSteps`, so a re-import was out of phase | the motor column is where the worm stands (the zero is added) |
| Abstractions, Infrastructure | Important: a settings file with `"optics": null`, `"spiral": null`, `"can": null` or a null header name stopped start-up | `SettingsValidator` checks them, and `SettingsReader.Usable` takes a null reference as "use defaults" |
| Sessions | Important: lock order between `MountSession.Dispose` and the PEC engine could hang a shutdown | the PEC engine, PHD feed and health are disposed outside the session's gate |
| Sessions | a second sleep could be released by the first wake | the sleep count is taken when the wake is asked for |
| Watchdog | a close that came to nothing was never tried again | `LetGo` is tried again at the next check while the mount is held |
| Gamepad | Important: a button let go while learning was never seen, so the mount kept moving; a tab closed while learning left the pad waiting | held moves are released while learning; the panel cancels the learn when it goes |
| Phone | a repeated Pushover emergency orphaned the first receipt; a rate limit already past sent the same message again at once for ever | the earlier receipt is cancelled; the next try is at least a second away |
| MountPanel | renaming the park position the watchdog uses was refused | the rename is carried into the watchdog's setting |
| Desktop | a second signed-in user could not make the single-instance pipe, and crashed on the first user's | the pipe is named for the user, and a refusal is caught |
| Secrets | a file in use for a moment was taken to be lost, and the next secret typed wrote over it | the read is tried again for half a second, and an unreadable file is kept as `secrets.dat.unreadable` |
| Language | zh-CN "to limit, then parks" said "homes"; it-IT "track after unpark" said "after parking"; four languages dropped a sentence of `PecNeedsPeriod` | corrected |

## Not changed, and why

- **The link retries a Set or Motion exchange up to three times before a queued stop goes out** (Infrastructure
  `MountLink.Execute`). On a silent line a stop can wait 2 s at the default timeout, 15 s at the largest. A change to
  the retry loop of the real link needs the mount to prove it; left for a hardware session. This is the most important
  one left.
- **A stop that throws part-way can leave `Slewing` reading true** until the next command (Core). The axis is told, and
  the other axis is now told too; clearing the motion state needs a change under the command lock that could wait on a
  command in progress.
- **A browser that hangs without closing leaves a held button held** for the SignalR client timeout (about 30 s). A
  dead-man on the server needs a design: how often a held button must be repeated by the page.
- **A never-connected COM object that calls arms Rule 2** (it should count only when a client has connected). The
  call path is lock-free by design; the change needs a different way to know a client is connected.
- **Refresh loops in the pages end on any exception** and show no stale notice. Nothing has been shown to throw.
- **MoveAxis(axis, 0) and Tracking = false are refused under API-exclusive control**, so a client cannot end its own
  move; `AbortSlew` works.
- **The ntfy topic is in logs, snapshots and the support zip.** On a public ntfy server with no token it is the only
  secret. Whether to hide it from support packages is the owner's decision.
- **A request the caller gave up on can still run later** (Sky-Watcher `Send`, pulse worker), and `_pollRequest` is one
  field shared by the poll thread and command threads.
- **Spiral search is not in the watchdog's "busy" check**; the spec and the code disagree, and the earlier ruling was
  that a spiral is web-page presence.
- Smaller: connect/disconnect timeouts abandon the wait but not the work; `ComRegistration.Unregister` stops at the first
  failing view; test gaps (the page wiring of "a lost browser stops a held move", sleep, wake, sleep, a session
  disposed during a PEC settings write, two stop-race tests that pass without their guard); English-only validation
  messages; the lower-severity translation notes in the area E report (wording, terms, quoted labels).
