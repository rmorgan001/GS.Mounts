# Plan: the ideal position read in GS.Mounts

Source: `2-Ideal-PositionReadsWorkflow` (5 December 2026), set against the code at `bc7b77a`.

Already as the ideal has it: one thread owns the port, express and normal lanes, one exchange at a time, a reply shape
for every command, motion commands never resent blindly, late and second replies refused, recovery that stops and
reopens (serial and UDP).

## Phases

1. **Driver reads.** Moves read both axes with one `:X10F`; the single-axis read only on an explicit refusal, twice and
   agreeing. The older set stops an axis before it reads where a goto starts, and reads twice. The advanced set is
   chosen from axis 1, confirmed by a `:X10F` at connect, and stepped down after three refused polls.
2. **Position checks.** A plausibility filter on every read; a rejected read is Held and not acted on. The older set's
   `:j1`/`:j2` pair is sent together and marked Degraded when far apart. Limits need two samples while tracking. A slew
   with no good position for two seconds is stopped.
3. **Safe stop.** Recovery confirms the axes are at rest, in rounds, before and after reopening; checks the mount did
   not lose power; and keeps trying to stop while it cannot confirm. A stop cuts short a late read.
4. **Lost replies.** A lost `:J` is confirmed from the status; an advanced goto, whose target is a place, is sent once more.
5. **Timing and figures.** Reply waits from measured latency (can be switched off); latency percentiles in the log.

Every step lands with tests against the simulated or scripted mount. Nothing is run on a real mount.

## Differences from the plan and the ideal

Kept up to date: every departure goes here when it is made. The full list against the ideal, section by section, is
`../POSITION-READS-AMENDMENTS.md`.

| Phase | Planned or ideal | Built | Why |
|---|---|---|---|
| 1 | A refused command set steps down | Three refused polls step down the poll only; motion commands stay as chosen at connect | A poll refusal says nothing certain about motion commands |
| 2 | Quality Good, Degraded, Held or Stale | Good, Degraded and Held; staleness acts through the stop below | |
| 2 | A slew with no good position for two seconds is stopped | After the longer of 2 s and five poll intervals; also while tracking on a degraded link | A slow poll rate would otherwise trip it |
| 2 | | A move the mount was not asked for (hand controller) is held for about three reads | The cost of the plausibility filter |
| 3 | A stop cuts short a late read at once | Only a read whose reply is 50 ms overdue | Leaves a reply that is merely arriving |
| 3 | The link is given up | It stays in serial fault while a stop is unconfirmed, retrying every 5 s | A mount not known to be at rest is not let go |
| 3 | Every mount | Sky-Watcher only; the simulator behaves as before | |
| 3 | Power loss shows as zeroed counters | Not checked on alt-azimuth mounts, only the energised flag | |
| 3 | PC sleep goes through the safe stop | Unchanged | Not built |
| 4 | Confirm a lost start from the status | `:J` only. A lost advanced goto (`:X04`) is sent once more | A tracking axis runs whether or not it took the goto |
| 4 | Resend a lost rate (`:X02`) once, as it asks for the same thing twice | Rates are not resent | Resending a rate to a running axis has left the real mount running fast |
| 5 | Shortest wait 30 ms serial, 150 ms Wi-Fi | 100 ms serial, 150 ms Wi-Fi | USB serial adapters add delays of their own |
| 5 | Measured waits for reads, settings and stops | Reads only; a retry and a late reply go back to the full timeout | Cutting a setting or stop short gains little and risks more |
| 5 | Wire time added to the wait; resync quiet time derived | Neither: the measured latency is used as it is, quiet time unchanged | |
| 2 | | **Position jump allowance (°)** setting on every mount (added 2026-12-05, branch `sync-position-gap`) | A mount that trips the check can be allowed for |
| 2 | The filter resets after a sync | Reads are also held, unjudged, while the counters are being written, and the reset covers a write that fails (added 2026-12-05) | A poll in the middle of a sync looked like a bad read |
| All | Baud auto-detect, quality on the pages, further figures and log replay, capability table, `!2` answered by stop and status, halved poll rate | Not built | |
| Tests | Each step test first | The position filter, the driver's stop checks, the wait settings and the recovery test were written with or after their code | |
