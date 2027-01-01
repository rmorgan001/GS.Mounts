# Gym: the trial of the slow hops

Gym is to move an axis slowly by sending it in short moves, "hops", of 2.5° or less. This script measures how fast a real
mount makes them, before anything is built on it. It moves each axis 20° out and back to home: 32 hops, in about two
to five minutes.

## What is needed

- Windows with [PowerShell 7](https://github.com/PowerShell/PowerShell/releases), and GS Mounts.
- The mount, by day. No other program connected to it.

## Before every run: this moves the mount

1. Take off the telescope, the counterweights, and every cable that turns with the mount.
2. Both clutches tight. Nothing within reach of the mount as it turns.
3. Put the mount at its home position, then switch it on and connect it on its page in GS Mounts. Leave the page open.
4. On the mount's **Setup** page, if **Control** is **ASCOM only**, note that and set it to **Shared**. The script
   cannot move the mount otherwise.
5. Tracking off, and the mount unparked and at home.
6. Keep a hand on the power switch.

**Ctrl+C stops both axes.** So does the script by itself, when a hop takes over 30 seconds, goes 1° too far or the
wrong way, ends short, or the mount reports a fault. If it says **SWITCH THE MOUNT OFF NOW**, do that. Do not close
the window to stop a run.

## Running it

Open PowerShell 7 in this folder. For Mount 6:

    pwsh -ExecutionPolicy Bypass -File .\Test-GymHops.ps1 -Mount 6

It shows the mount, the commands in use and the program it goes through, and moves nothing until you type `BARE`.

For a first look, this moves one axis one hop out and back:

    pwsh -ExecutionPolicy Bypass -File .\Test-GymHops.ps1 -Mount 6 -Axis 1 -Hops 1

Short hops, which are slower, over a distance that is easy to see: 44 hops of 0.45° are 19.8° out, and as many back.

    pwsh -ExecutionPolicy Bypass -File .\Test-GymHops.ps1 -Mount 6 -HopDegrees 0.45 -Hops 44

The script refuses any run that goes more than 20° from home.

## The second run, with the other commands

A Sky-Watcher mount with recent firmware has two command sets, and they may differ in speed. Disconnect the mount, change
**Command set** on its **Setup** page from **Basic** to **Advanced** or the other way, connect, and run the script again.
The top of its output says which set was in use. A mount with one set needs one run.

Afterwards put **Control** and **Command set** back as they were.

## What to look for, and what to send

Listen for a knock where a hop starts or ends, and watch whether the axis moves evenly.

Each run makes a folder in `Documents\GS.Mounts\gym-hop-trial`. Send the folders of both runs, with what you heard and saw:

- `summary.txt`: the lowest, highest and mean of each figure;
- `hops.csv`: one line for each hop;
- `readings.csv`: every position that was read.

The figure that decides is the **highest speed**. It is taken over at least 0.2 seconds, as a shorter time would measure the
clock more than the mount.

On an NEQ6 Pro, 2027-01-01: 2.5° hops reached 2.06° a second and 0.45° hops 0.82°. Gym's Gentle has the first, its cable check
the second.

## Moving at a set speed: `Test-GoToSpeed.ps1`

The advanced commands have a place for a speed in a move to an angle, which GS Mounts leaves at 0, the mount's own. This tries
whether the mount keeps to a speed given there: 2.5° out and back at its own speed, then at 0.25, 0.5 and 1° a second, and,
only if it kept to those, 10° out and back at 0.5° a second. About a minute and a half for an axis.

It talks to the mount directly, so press **Disconnect** in GS Mounts first. The mount stands at home, bare, as above.

    pwsh -ExecutionPolicy Bypass -File .\Test-GoToSpeed.ps1 -Port COM3

Add `-Axis Both` for both axes. It needs the `skywatcher-rate-test` folder beside this one.

## Trying the script without a mount

    pwsh -NoProfile -File .\tests\Test-Script.ps1
    pwsh -NoProfile -File .\tests\Test-GoToSpeedScript.ps1
