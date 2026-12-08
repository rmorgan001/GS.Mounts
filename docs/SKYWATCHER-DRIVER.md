# Sky-Watcher driver plan

Project: `src/GS.Mounts.Drivers.SkyWatcher`. Sources: GreenSwampAlpaca's `GreenSwamp.Alpaca.Mount.SkyWatcher` for structure,
GSServer's `GS.SkyWatcher` for behaviour when they differ. Decisions (2026-12-02): both the old and the advanced command set;
serial and UDP; every mount type; encoders, alternate PPEC, GoTo Dec pulse and full current are included; settings come from the
simulator's settings plus whatever GSServer and GreenSwampAlpaca have that it lacks; the owner tests on a real mount.

| Phase | What | State |
|---|---|---|
| 1 | Wire format: commands, 24-bit and 32-bit hex, error replies (`SkyWatcherProtocol`) | done |
| 2 | Transports GS.Mounts lacked: serial, UDP and USB-adapter lookup (`Infrastructure/Transports`), built by the host when a driver factory returns no transport | done |
| 3 | Driver: attach, initialise (versions, steps per revolution, timer frequency, high-speed ratio, model, capabilities), poll, motion, stops, pulses | done (old command set; snap ports and home sensor included) |
| 4 | Advanced command set (`:W`, `:X` extended settings, 32-bit counts), chosen by firmware | done: poll, slew, goto, move, position, pulses, home, snap ports and energise; chosen by firmware and the allow setting |
| 5 | Extras: encoders, alternate PPEC, GoTo Dec pulse, full current, snap ports, polar LED, home sensor, mount information | done: encoders, pPEC (with alternate), full current, polar LED, encoder counts, GoTo Dec pulse (`IGoToPulse`, used by the pulse worker); both-axes position poll (`:X0F`) |
| 6 | Settings descriptor and factory, registered in `Server.Drivers()`; settings missing from the simulator's | done for the basics (type, hemisphere, break steps, custom steps, timeout); registered; more to add in phases 4-5 |
| 7 | Driver API (`ISkyWatcherApi`, COM) beside the ASCOM surface | done: `ISkyWatcherApi` (model, firmware, capabilities, pPEC, encoders, full current, polar LED, encoder count) as the driver's `Extension` |
| 8 | A protocol-level fake controller for tests; then the real-mount test list | done: fake controller and 70 tests; real-mount list in `SKYWATCHER-REAL-MOUNT-TESTS.md` |

## Failure handling (owner's requirement, 2026-12-02)

Failed or bad replies must not upset the queue, and the connection is retried at several levels before it is given up.
Most of it is in `MountLink`, which every driver uses.

1. **Reply check.** A Sky-Watcher reply does not repeat its command, so `SkyWatcherProtocol.ReplyFor` gives each command its
   exact reply length and hex-only characters. A reply that does not fit is not an answer.
2. **Request retries.** Reads, settings and stops are sent again (the driver sets the count); motion and polls are never
   sent blind. A refused stop is asked again.
3. **Resync.** After any bad, cut or missing reply the line is drained until quiet; bytes that arrive late are thrown away
   before the next command is sent. A reply later than that can still be read as the next answer, so after a failure the
   link waits `SecondReplyWait` (100 ms) behind the next reply. If another follows, neither is used: a read or setting is
   sent again without using up a retry, and a poll or motion command fails. Pulses and stops are not held up; the check
   waits for the next other request.
4. **Degraded, then fault.** 3 failures in a row mark the link degraded; 10 stop the mount and reopen the transport.
5. **Reopen attempts.** A reopen that does not get the stops confirmed is tried again, up to `ReopenAttempts` (3), waiting
   `ReopenDelay` (250 ms) and doubling each time. Each failed attempt is logged as `ReopenFailed`.
6. **Total failure.** More than `MaximumRecoveries` (5) recoveries within `RecoveryWindow` (10 minutes), or a final reopen
   attempt that fails, disconnects the slot and fails what is queued.
7. **Sure of the mount** (Sky-Watcher). A recovery stops in four rounds on the failed line, then up to two on each
   reopened one, and a round counts only when both axes say they are not running. A reopened line is also asked
   whether the mount kept its power. A mount that never confirms is not let go: the line is opened and told to stop
   every five seconds, with a critical alert, until it confirms or the slot is disconnected.
8. **Stops do not wait** for a read whose reply is more than 50 ms overdue.
9. **Lost start replies.** `:J` is confirmed from the status and never sent twice. An advanced goto (`:X04`), whose
   target is a place, is sent once more. Rates are not resent.

## Positions

- Moves read both axes with one `:X10F`. Only a mount that refuses it is asked for an axis by itself, twice. The
  older set stops an axis before reading where a goto starts, and reads twice.
- `:X10F` is tried at connect; a refusal means the older set. Three refused polls in a row step to `:X0003` per axis,
  three more to `:j`.
- Every read is held against how far the mount can have moved, plus the mount's position jump allowance (0.5 degrees
  unless set otherwise). A rejected read leaves the last good position, marked
  held; three that agree are taken up. Limits act on good reads only, two in a row while tracking.
- The `:X10F` reply carries the controller's clock in microseconds. A reply whose clock is not later than the last
  good one is an old reply taken for a new one, and is refused, so the position goes on ageing. A clock that goes back
  three reads running is a restart, and is followed from its new time. The clock must also move by about as much as
  the host's time between the two reads (no less than from the last reply to this send, no more than from the last send
  to this reply, give or take 20 ms and 0.1%); a reply that misses is one to another request and is refused, and three
  misses running are taken as a new start. The reads before a goto, move or pulse are held to the
  same clock as the poll's, so a goto is not started from an old position.
- A slew or move with no good position for the stale limit (two seconds or more) is stopped.
- Reads are waited for by the mount's measured speed (at least 100 ms serial, 150 ms Wi-Fi, at most the reply
  timeout); `adaptiveReplyTimeout` switches that off. Latency percentiles are logged each minute.
