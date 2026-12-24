# A standalone test of the advanced command set's tracking rate fault

Design, 2026-12-04. Status: approved by the owner, 2026-12-04. Safety and evidence points from the review of
2026-12-23 approved by the owner that day.

## Intent

Map out when a Sky-Watcher mount on the advanced command set runs an axis at the wrong speed after being given a
rate, and give the manufacturer evidence they cannot put down to GS Mounts, showing the problem and what avoids it.
A friend of the owner runs it first, to test it and to verify the fault, before anything else is done.

**Not wanted:** a change to the driver (that waits); anything that needs GS Mounts or ASCOM; a claim of a firmware
fix, which only the manufacturer can make.

## What is known (GS Mount 6, 2026-12-04, controller reply to `:e1` `032F24`)

- Rate resent to the moving RA axis after a start from a stop: 7 of 24 ran about 0.17% fast. Resending did not
  repair any; stopping and starting repaired all 7.
- The same without the resend: 0 of 24.
- That morning, with ConformU, some ran about 0.29% slow.

## Approaches

| | Approach | Trade-off | |
|---|---|---|---|
| A | A standalone program that talks to the mount over serial | Strongest evidence; the manufacturer can run it | **Chosen** |
| B | Extend the script that drives GS Mounts through ASCOM | Quicker; our driver chooses the commands | |
| C | Write up the existing logs | No mount time; maps nothing new | |

## What it is

One PowerShell 7 script with a README, in `Tools/skywatcher-rate-test/`, sent as a zip. PowerShell, because the
manufacturer and the friend can read every line and need no build. Serial only (USB or EQDIR cable), chosen by port
name and baud rate. It needs the port to itself.

## How a trial works

1. The axis is stopped, and confirmed stopped by its status.
2. A rate is started.
3. Speed is measured.
4. The condition's action is taken (for the control, nothing).
5. Speed is measured again.
6. If it is wrong, the repair is tried: stop, confirm, start; speed is measured once more.

Speed comes only from the controller: the axis counts and the controller's own microsecond clock in the `:X1000F`
reply, fitted over the window. A trial is wrong when the speed differs from the commanded one by more than 0.05%
(the faults are 0.17% and 0.29%; good trials today were within 0.003%).

The speed just before the action comes from a much shorter window, and is wrong only beyond 0.1% (2026-12-23: on a good
mount that window read up to 0.08% slow).

## Conditions

Each is repeated (10 times unless asked otherwise), in a shuffled order so that none is tied to a time of the run.

| Group | Conditions |
|---|---|
| Control | start and leave alone |
| Same rate again | on RA, after 0.2, 1, 3.5 and 10 s |
| Repeats | the same rate twice, close together |
| Changed rate | a small change, and back |
| Speed | 0.5, 1, 2 and 8 times sidereal |
| Direction | each way |
| Axis | declination as well as RA |
| Workarounds | stop before sending the new rate; send nothing when the rate is unchanged |
| After a GoTo (only when asked) | the sequence above, started after a short GoTo |

A run can be limited to chosen groups. The wrong-speed error of the morning is recorded with its size and sign if it
appears.

## Safety

- It moves a mount. It says so, and does nothing without a switch confirming the mount is clear and watched. Before
  the first motion it shows where the mount's counters are (zero just after switching on) and waits for `yes`.
- It starts from wherever the mount is, which the README asks to be the home position. Neither axis is taken more
  than 20 degrees from there; trials alternate direction or return to hold to that, and a run that cannot stops.
- Without the GoTo group nothing moves faster than 8 times sidereal.
- Ctrl+C, an error reply, a silent mount or an axis outside its bound stops both axes.
- The stop that ends a run counts only when the axis says it is still and its counts read the same twice running: one
  reply may be a damaged one, or another question's. Until then it is repeated, with the stop-at-once command too,
  for up to a minute, and the program says that the mount may still be moving. Warnings that the session makes into
  errors do not end it.
- A reply that is not whole is not taken. A long measurement makes an axis come back sooner, and one that does not
  come back ends the run. It refuses while pPEC is on or cannot be read: only the refusal `!0`, an unknown command,
  is taken as a mount with no such question.
- A summary that cannot be written is said, and the trace and the port are closed all the same.
- It refuses a mount that does not report the advanced command set.

## What it writes

A folder for the run:

- every command and reply, with times;
- one row per trial (condition, commanded and measured speeds, wrong or not, the repair's result);
  a speed is not fitted when the controller's clock jumps, and a folder that holds a run is not written over;
- a summary: wrong out of tried for each condition, the mount's identity replies, and the settings of the run.

## The report

Written after runs on the owner's mount, and updated with the friend's: what happens, how to reproduce it in a few
commands, the table by condition, what avoids it, what is not known, and example command traces.

## Checks

- The protocol, the speed fit, the shuffling, the travel bound and the stop-on-failure are tried against a stand-in
  mount that can be told to misbehave.
- The first run on a real mount is the control group only.

## Left to the builder

Window lengths, file layouts, and how the stand-in is made.
