# Amendments to the ideal position read, as built in GS.Mounts

Ideal: `2-Ideal-PositionReadsWorkflow` (5 December 2026). This lists where GS.Mounts differs from it, section by
section. Anything the ideal asks for that is not listed here as different or not built was either built as written or
was already so; that has been checked against the code only where this document says so. Keep it up to date: every new
departure goes here when it is made.

Status words: **Changed** (done another way), **Not built**, **Added** (not in the ideal), **Kept** (the existing
behaviour stands in its place).

## Goals and KPIs

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| First stop within one round trip of the failure | A stop waits for a read until its reply is 50 ms overdue | Changed | Leaves a reply that is merely arriving |
| Round trip 95th percentile within wire time + latency + 10 ms | Not measured against a target; latency percentiles are logged | Not built | |
| Dead link detected within 2 poll periods | Degraded after 3 failures in a row, safe stop after 10 | Kept | |
| Polling uses at most 50% of the link | Not enforced; poll intervals stay as set (10 to 500 ms) | Not built | |
| Each KPI measured | Latency percentiles and safe-stop rounds logged; link statistics count timeouts, retries and late replies. No snapshot age, utilisation or time per level | Changed | |

## Transports and timing

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| Baud rate auto-detect | Not built | Not built | |
| Every timeout derived from the link | Reads only (queries and polls). Settings, motion and stops wait the configured reply timeout | Changed | Cutting a change short gains little and risks more |
| Wire time + max(2 × p99, floor) | max(2 × p99, floor), measured from the end of the send, once 20 replies of that command are timed | Changed | The measured latency already covers the reply's start |
| Floor 30 ms on COM, 150 ms on UDP | 100 ms serial, 150 ms Wi-Fi | Changed | USB serial adapters add delays of their own |
| Capped at 1000 ms | Capped at the reply timeout setting (500 ms by default) | Changed | The user's setting stays the limit |
| | A retry, and the reads after a late reply, get the full timeout again | Added | The shortened wait may have been the cause |
| | Setting **Shorten the wait for reads to suit the mount** switches it off | Added | |
| Resync quiet time derived | Unchanged | Not built | |
| Poll period floor from utilisation | Not built | Not built | |

## Command-set adapter

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| One `IPositionProtocol` interface | The Sky-Watcher driver builds and parses the poll itself | Changed | The driver interface already separates the command sets from the link |
| Capability table as data | The existing firmware rule | Not built | |
| Probe again after any reconnect | Probed at connect. After a recovery the poll goes back to both axes, without a new probe | Changed | |
| Three refused polls step down | They step down the poll only; motion commands stay as chosen at connect | Changed | A refused poll says nothing certain about motion commands |
| Read time from the mount's timer (advanced) or the midpoint (basic) | Host time: end of the send plus wire time and controller delay | Kept | |
| A retry of either axis restarts the basic pair | Polls are never retried; a failed poll is dropped whole | Kept | |
| | Move reads: one both-axes read; single-axis only on an explicit refusal, read twice and agreeing within 0.1° | Added | A single-axis reply cannot be told from another 8-digit reply |
| | The older set stops an axis before reading where a goto starts, and reads twice | Added | Only a goto takes its distance from a read |

## Transaction engine

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| Three lanes: stop, guide, normal | Two lanes, express (stops and pulses) and normal | Kept | |
| Extra data after a valid reply discards it | The existing reply checks: overrun, and a wait for a second reply after a failure | Kept | |
| Callers get a result, never an exception | The link answers with a status; the driver raises `MountException` | Kept | |
| Commands that change the mount are never resent blindly | Motion is not. Settings and stops are still resent, as before | Changed | Setting the same value twice does no harm |
| After a failed change, read status, then succeed or resend once | A lost `:J` is confirmed from the status and never resent. A lost advanced goto (`:X04`) is sent once more without a status check. A lost rate (`:X02`) is not resent | Changed | A tracking axis runs whether or not it took a goto; resending a rate to a running axis has left the real mount running fast |

## Failure recovery ladder and safe stop

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| 3 tries per command | 1 try and 2 retries for reads, settings and stops | Kept | |
| L2: after 3 failed polls halve the poll rate, step the command set, and stop if moving | After 3 the link is degraded and polls at the idle interval; the command set steps only on refusals; the safe stop starts at 10 failures, or sooner for a lost position | Changed | |
| L3: reopen after 1, 2 and 5 s | Reopen waits start at 250 ms and double, for the reconnect attempts set (3 by default); more than 5 recoveries in 10 minutes gives up | Kept | |
| L4: probe capability, check initialised and positions | Initialised and positions checked; positions both zero is not checked on alt-azimuth mounts; no new probe | Changed | |
| Link states Up, Recovering, Down, Failed | Existing link states. While a stop is unconfirmed the link stays in serial fault, with the port closed between rounds | Changed | A mount not known to be at rest is not let go |
| `:K` stops first, instant `:L` from the second round | The driver's emergency stop, instant `:L`, from the first round | Changed | The existing emergency stop |
| Stop is sent even while another reply is awaited | Only a read is abandoned, once its reply is 50 ms overdue | Changed | |
| At least 3 rounds, then 2 after reopening | 4 rounds on the failed line (0, 100, 250, 500 ms), up to 2 on each reopened line | Changed | |
| Background stop every 5 s while unconfirmed | As written, with a critical alert | Added (alert) | |
| `!2` answered by stop then status | Unchanged | Not built | |
| A user abort starts the safe-stop procedure | An abort is an ordinary stop with its own confirmation | Kept | |
| Every mount | Confirmed safe stop on Sky-Watcher only; other drivers behave as before | Changed | |
| PC sleep | Unchanged | Not built | |

## Motion safety

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| Stop when the position is older than 2 s during a commanded move | After the longer of 2 s and five poll intervals; also while tracking on a degraded link | Changed | A slow poll rate would otherwise trip it |

## Validation and publication

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| A snapshot record with steps, sequence, quality and source | The existing snapshot, in degrees, with a quality added; no source | Changed | |
| Quality Good, Degraded, Held, Stale | Good, Degraded, Held. A stale position raises the existing error and drives the lost-position stop | Changed | |
| Held publishes the last good values with the new time | The last good sample stays, with its own time, marked held | Changed | An old position should look old |
| Expected speed from what was commanded, including the goto limit | Tracking and axis rates as commanded; while slewing, and 2 s after, the mount's fastest. Both with half as much again | Changed | |
| Margin covers timer jitter | **Position jump allowance (°)**, a setting on every mount: 0.5 by default, 0.1 to 10, in the Advanced section of the setup page, with a help button | Added (setting) | A mount that trips the check can be allowed for without a code change |
| Three agreeing rejects become the baseline | As written, not adjustable. The mount is then given the benefit of the doubt for 2 s | Added (2 s) | A hand controller moves the mount unasked |
| The first read after a reset needs a second within one poll period | The second is read at once, up to 4 reads | Changed | |
| Baseline resets on connect, sync, set-position, home and reconnect | Reset whenever the program writes the position counters. While they are being written, reads are held and not judged; a write that fails part way also resets it | Added (held while writing) | A poll in the middle of a sync must not look like a bad read |
| Limits need two Good reads, one while slewing | While tracking, two; while moved by command, one | Changed | |
| ASCOM reads any quality but Stale | As written | | |

## Telemetry

| Ideal | GS.Mounts | Status | Why |
|---|---|---|---|
| Counters and histograms written each minute and on every state change | Read latency percentiles about each minute, on recovery and on close | Changed | |
| Quality and link state visible to the user | In the snapshot and the log; the pages do not show the quality | Not built | |
| A session log replayed into the test harness | Not built | Not built | |

## Test plan

The recovery paths have automated tests against fake and simulated mounts. The ideal's fault list has not been checked
off row by row, and its hardware matrix and recovery drills have not been run. No new tests were added to
GS.TestHarness.
