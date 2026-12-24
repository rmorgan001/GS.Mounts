# Sky-Watcher advanced command set: tracking rate fault test

## The fault

On the advanced (`:X`) command set, giving a rate (`:X102`) to an axis that is **already running** at a rate can leave
it running at the wrong speed. Seen on one mount, controller reply to `:e1` `032F24`:

- about 0.17 % fast in 7 of 24 cases where the same rate was sent again to the right ascension axis, and in none of
  24 where it was not;
- sending the rate again did not repair it; stopping the axis and starting it again repaired all 7;
- on another run, some axes ran about 0.29 % slow.

This program tries that, and variations of it, and records what the controller itself reports: speed is worked out
from the axis counts and the controller's own microsecond clock (`:X1000F`). Nothing else is involved: it talks to the
motor controller over the serial port.

## What is needed

- Windows with [PowerShell 7](https://github.com/PowerShell/PowerShell/releases). No installation of this program.
- A Sky-Watcher mount whose firmware has the advanced command set (after 3.34; the program checks, and refuses others).
- A serial connection: the mount's USB port, or an EQDIR cable. Not Wi-Fi.
- **Nothing else using the port.** Close or disconnect GS Mounts, GSServer, EQMOD, the SynScan app and so on.
- **Nothing else driving the motors.** Unplug the hand controller, any ST4 guide cable and any Wi-Fi dongle.
- **pPEC off.** The mount's own periodic error correction changes the speed by design; the program refuses to run while
  it is on or training, or if it cannot tell: a mount that answers the question with any refusal but `!0` (it has no
  such question) is not run. It stays on in the mount until software or the hand controller turns it off.

## Before every run: this moves the mount

- Put the mount in its **home position** and switch it on there. The program shows where the mount's counters are
  (both read 0.00 just after switching on) and moves nothing until you type `yes`.
- Both axes must be free to turn **20 degrees either way**, with cables and counterweights. The program goes no further:
  it brings an axis back (at 8 times sidereal, which takes some minutes) once it is 15 degrees out, and stops
  everything at 20.
- Nothing moves faster than 8 times sidereal, except the short GoTos of the optional `goto` group.
- **Stay with the mount. Ctrl+C stops both axes.** The program keeps telling the mount to stop, for up to a minute,
  until each axis says it has and its position reads the same twice running. If it says it is still trying or that an
  axis may still be moving, or the cable comes out, switch the mount off.
- **The mount does not stop by itself.** If the window is closed, the program disappears, or the computer sleeps or
  restarts, an axis can keep turning: switch the mount off. Do not close the window to stop a run, and stop the computer
  sleeping before a long one.
- A run that finishes brings both axes back to where they started. One that stops early does not: it prints how far out
  they were left. Put the mount back at home before the next run, and before using it normally.

## Running it

Open PowerShell 7 in this folder. A downloaded script may first need `Unblock-File .\Test-RateFault.ps1`.
Replace `COM3` with the mount's port (Device Manager lists it). The mount's own USB port usually uses 115200 baud,
which is assumed; for an EQDIR cable add `-Baud 9600`. A wrong speed shows as "no reply" before anything moves.

Run these in order, and look at each summary before the next.

1. **Check that all is well** (3 trials, about 1 minute). All three should be `ok`; if one is not, stop here and send the
   folder.

       pwsh -ExecutionPolicy Bypass -File .\Test-RateFault.ps1 -Port COM3 -MountIsClear -Groups control -Repeats 3

2. **The fault** (60 trials, about 15 to 25 minutes). `control` should have none wrong; the `resend` conditions are
   the question.

       pwsh -ExecutionPolicy Bypass -File .\Test-RateFault.ps1 -Port COM3 -MountIsClear -Groups control,same

3. **Everything but GoTos** (240 trials, about 1 to 1.5 hours).

       pwsh -ExecutionPolicy Bypass -File .\Test-RateFault.ps1 -Port COM3 -MountIsClear

Optional: add `-IncludeGoTo` to include trials that begin with a 2 degree GoTo of the right ascension axis.

Other settings: `-Repeats` (default 10), `-MeasureSeconds` (default 10), `-Seed` (repeats an earlier order of trials),
`-OutDir` (a folder with no earlier run in it).

A trial is **unmeasured** when its speed could not be fitted closely enough to judge (a slow connection, or a mount with
fewer counts a revolution). If many are, run again with `-MeasureSeconds 30`; 100 is the most it takes.

## The conditions

Each trial starts an axis from a stop, waits 3.5 s (10 s at half sidereal, or as named), does something, and measures
the speed afterwards.
Wrong means more than 0.05 % from the commanded speed, from a fit whose standard error is no more than 0.01 %. The speed
before the action is judged too, where there is time to measure it, so that an axis wrong from the start shows as such:
the summary gives it as so many wrong of so many judged, or `not measured`. That look lasts only a few seconds and
scatters more, so there wrong means more than 0.1 %.
A wrong axis is then stopped, started again and measured.

| Group | Conditions | What is done to the running axis |
|---|---|---|
| control | `control` | nothing |
| same | `resend-0.2`, `-1`, `-3.5`, `-10` | the same sidereal rate again, after that many seconds |
| | `resend-as-seen` | the same rate again and at once a slow rate to declination, as on the mount above |
| repeats | `resend-twice` | the same rate twice, back to back |
| change | `change-up-0.33`, `change-down-0.33`, `change-up-1` | a rate that many percent different |
| | `change-and-back` | 1 % up, and 2 s later back |
| speed | `control-` and `resend-` `0.5x`, `2x`, `8x` | as above at those multiples of sidereal |
| direction | `control-reverse`, `resend-reverse` | as above, the other way |
| dec | `control-dec`, `resend-dec` | as above, on the declination axis |
| workaround | `stop-first-same`, `stop-first-change` | the axis is stopped before the new rate |
| | `other-axis` | declination is given a slow rate and right ascension is sent nothing |
| goto | `goto-control`, `goto-resend` | as `control` and `resend-3.5`, after a short GoTo |

## What to send back

The whole folder the run made, `rate-test-<date and time>`, zipped:

- `summary.md`: the mount's identity, whether it reported low voltage, the settings, and for each condition how many
  were wrong, fast and slow;
- `trials.csv`: every trial, with commanded and measured speeds in counts a second and how closely they were fitted;
- `trace.log`: every command sent and everything received, with this computer's time and a line at each trial.

Please also say which mount it is and how it was connected.
