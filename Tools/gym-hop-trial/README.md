# Gym: the trial of the slow hops

Gym is to move an axis slowly by sending it in short moves, "hops", of 2.5°. This script measures how fast a real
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
clock more than the mount. At 1° a second or less with both command sets, Gym can be built as designed.

A simulator makes the hops at about 2° a second. That says nothing about a real mount.

## Trying the script without a mount

    pwsh -NoProfile -File .\tests\Test-Script.ps1
