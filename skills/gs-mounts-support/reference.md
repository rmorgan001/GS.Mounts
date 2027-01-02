# GreenSwamp Mounts support reference

**Applies to:** GreenSwamp Mounts 0.1.21

The version is at the top of every page of the program, after a `v`. If the user runs another version, say so:
names and behaviour here may not match theirs.

Bold text is what the program shows on screen, in English. The program also has German, French, Italian and
Chinese pages; the names there differ.

## Contents

1. [Supported hardware and connection setup](#1-supported-hardware-and-connection-setup)
2. [Core workflows](#2-core-workflows)
3. [Log files and error messages](#3-log-files-and-error-messages)
4. [Troubleshooting](#4-troubleshooting)

---

## 1. Supported hardware and connection setup

### What the program drives

- Up to six telescope profiles at once, named **GS Mount 1** to **GS Mount 6**.
- Two drivers: **Simulator** (no hardware) and **SkyWatcher** (Sky-Watcher mounts). Other makes are not supported.
  Celestron support is planned, not present.
- The **SkyWatcher** driver names these models from what the mount reports: EQ3, EQ5, EQ6, NEQ6 Pro, EQ6-R, EQ8,
  EQ8-R, HEQ5, HEQ5-R, EQM35, EQAL55, AZ-EQ5, AZ-EQ6, CQ350, Avant, Star Adventurer, Star Adventurer Mini,
  Star Adventurer WiFi, Star Adventurer GTi. A name in this list is not a promise that the model has been tested.
- Tested on hardware: a Sky-Watcher EQ6 Pro over USB has passed the ASCOM conformance checker (ConformU) and
  GS.TestHarness, and Cartes du Ciel controls it.

### Requirements

- A 64-bit PC with Windows 10 or 11.
- The ASCOM Platform 7 or later.
- The WebView2 runtime for the program's own window (part of Windows 11 and current Windows 10). Without it, use
  **Open in browser**.

### Connecting a mount

Choose the mount in the menu, then **Setup**. **Driver** and the connection can only be changed while the mount is
disconnected. Changes take effect with **Save settings**.

| Setting | What it takes |
|---|---|
| **Driver** | **SkyWatcher** for a real mount |
| **Mount type** | German equatorial, fork or altazimuth, as the mount is built |
| **Connection** | **Serial port** (USB or a serial cable) or **Network (UDP)** (such as a Wi-Fi adapter) |
| **Port** | The COM port the cable is on. **Refresh ports** looks again after plugging in |
| **Baud rate** | 9600, 19200, 38400, 57600, 115200 or 230400. 115200 is filled in. Often 115200 for a mount's built-in USB port and 9600 for a hand-controller cable |
| **Address** | 192.168.4.1 is Sky-Watcher's Wi-Fi adapter's usual address |
| **Network port** | 11880 is its usual port |

Rules for COM ports and the network:

- One program at a time can use a serial port, and two mounts in GS Mounts cannot share one port or one network
  address.
- A USB adapter that has a serial number is recognised when Windows gives it another COM number. The list marks it
  **(USB)**. A saved port that is not present shows **(not found)**.
- For **Network (UDP)** the computer must be able to reach the mount's address. A Wi-Fi adapter may need a longer
  **Reply timeout (ms)** than a cable; the program gives no figure for it.

How to tell it connected: **Connect** asks first; once connected the button reads **Disconnect**, and the session log
has a `Log|Connected …` line.

**Hand control** is the program's own direction pad, on the mount's page and on a phone. Sky-Watcher's handset
(SynScan) is called the hand controller here.

Cables: the program's files describe a mount's built-in USB port, a hand-controller cable (a serial cable such as an
EQDir lead into the mount's hand-controller socket), and a Wi-Fi adapter. They do not describe connecting **through**
a SynScan hand controller, or which USB-serial chip driver to install: do not give steps for those.

### Sky-Watcher options

On the mount card of **Setup**: **Mount type**, **Encoders** (switched on at connect, where the mount has them).
Disconnect before changing either.

In the **Advanced** section:

| Setting | What it does |
|---|---|
| **Reply timeout (ms)** | Longest wait for a reply to begin, 50 to 5000, 500 unless changed |
| **Shorten the wait for reads to suit the mount** | Finds a dead line sooner. On unless changed |
| **ST-4 guide rate (× sidereal)** | **Mount's own** leaves the mount as it is; chosen rates are sent at connect |
| **Switch PPEC off during RA pulses** | So the mount's own error correction does not fight a guide pulse |
| **Full current at low speed** | More torque, on mounts that can. `This mount does not support this setting.` below it, while connected, means it does nothing there: switch it off |
| **Dec pulses as gotos** | A declination guide pulse as a short GoTo of the steps it covers |
| **Steps per turn, axis 1** / **axis 2** | 0 takes the mount's own figure. Set only if the mount's figure is wrong, as with custom gearing |
| **Custom RA tracking offset** | Leave at 0 unless correcting a known drift with custom gearing |
| **Goto break steps** | Where a GoTo starts to slow down, 3500 unless changed |

**Command set** is on the mount card of **Setup**, not in the **Advanced** section: **Advanced** or **Basic**.
**Basic** works with any firmware; the **Advanced** command set is more precise and needs recent firmware. `Firmware … does not support the advanced command set.`
means: use **Basic**.

**Reconnect attempts**, on the mount card too (1 to 20, 3 unless changed), is how often a lost connection is retried.
A change applies the next time the mount connects.

### ASCOM, the mount API, Alpaca and INDI

- ASCOM telescope drivers: `ASCOM.GS.Mount1.Telescope` to `ASCOM.GS.Mount6.Telescope`. In an application's ASCOM
  Chooser they are **GS Mount 1** to **GS Mount 6**.
- Scripting interface (mount API): `GS.Mount1.MountApi` to `GS.Mount6.MountApi`.
- **Control**, on the mount's **Setup** page: **ASCOM only** (the setting for a new mount; scripts can read but not
  command), **API only** (ASCOM applications cannot move it), **Shared** (both may).
- Registration: **Settings** page, **ASCOM and Windows registrations**, with every mount disconnected: **Register**,
  or **Check registration** to see what Windows has recorded.
- **Alpaca and INDI:** GS Mounts has no Alpaca server and no INDI driver of its own. It runs on Windows and offers
  ASCOM and the mount API.

### Phones, web pages and ports

- The program's pages are served to the same computer only, at `http://127.0.0.1:5050` unless the web port is changed.
- A phone on the network can be the hand control: **Settings**, tick **Network access**, type three digits in **PIN
  for the hand control**, **Save settings**, restart the server; then on the mount's **Setup** page tick **Phone
  access**, with the mount disconnected.

---

## 2. Core workflows

### First setup

**Setup wizard** (button on the **Overview** page), mount disconnected. It only writes settings; it does not connect
or move the mount.

1. Mount and connection: name, driver, alignment, model, serial port or network address.
2. Observing site: pick a saved one, type one, or read a GPS. West longitudes are negative.
3. Home and park position: set the mount as the picture shows and tick that it is so. Choose the **Park position**.
4. Limits. For a German equatorial mount it also asks whether an imaging program does meridian flips.
5. Summary, then **Finish**.

A mount cannot connect without an observing site.

### Initial alignment

- The server takes the mount's position from where it stands when it is switched on: start at the home position.
  (**Ask about the home position when connecting** makes **Connect** ask first.) A mount that was switched off or moved
  by hand has to be at home before it is connected. One that stayed on and was not moved can be connected where it is.
- Polar alignment: the **Polar** tab has a **Pole-star clock** and **Drift alignment** (needs PHD2, calibrated).
- Sync: centre a known target, then **GoTo** on the **Actions** card, enter its coordinates and press **Sync**.
  **Largest sync (°)** refuses a sync that would move the position too far; **No sync past meridian** refuses one that
  would put it on the other side of the meridian.
- **ReSync** (**Actions** card) tells the mount it is at Home, Default or a saved park position, without moving it. Put
  the mount exactly there first: if it is not, every position shown is wrong and the next slew can hit the pier. It is
  refused while the mount is parked or moving.
- **Pointing model:** in this version the **Points** tab records syncs and *measures* pointing error. It does not
  correct the mount's pointing.

### Parking and unparking

- **Park** goes to the park position chosen on the **Actions** card; the button reads **Parked** while parked.
  **Unpark** makes the mount ready again and switches tracking on, unless **Track after unpark** (on the **Park** card
  of **Setup**) is unticked.
- **Default** is a built-in park position on every mount: counterweight down pointing at the pole (German
  equatorial), tube level toward the equator (fork), tube level pointing north (altazimuth). It cannot be edited.
- **Set park here** (Setup) saves where the mount is now. With **Default** chosen it makes a new position
  **Default1**; with your own chosen it writes over that one.
- **Find home** (**Actions** card) goes to the home position. **Auto home**, beside it, uses the mount's home sensors,
  on mounts that have them.
- A parked mount's chosen park position cannot be changed until it is unparked.
- When a site is changed to the other side of the equator, the saved park positions are turned to suit a mount set up
  there. **Park** can then be a long move for a mount that was not moved: check that the right site is chosen. From
  0.1.20 the question before parking says how far each axis moves, until the mount has been parked.
- A park position that a limit or the watchdog parks at cannot be deleted: choose another position there first. One
  that they no longer park at can be, and they forget it (before 0.1.20 a limit kept its name).
- Changing the driver, mount type or connection of a parked mount means it is no longer marked parked: check where it
  stands before moving it.

### Meridian flips (German equatorial)

**GoTo side near the meridian**, on the **Limits** card of **Setup**:

| Situation | Choose |
|---|---|
| An imaging program (such as NINA) flips the mount | **Normal side, keep for small moves** |
| The program flips by sending the same GoTo again | **Normal side** |
| Nothing flips the mount for you | **Keep current side** (the default) |
| Observing by eye, quickest GoTos, no program flips | **Shortest move** |

- The meridian limit is **Flip Angle West of meridian** (15°) plus **Meridian tracking limit** (0°). There the mount
  does what **At the meridian limit** says: **Stop tracking**, **Do nothing** or **Park**.
- **Limits On** unticked, or **Do nothing**, means nothing stops the mount and the telescope can hit the pier.
- **Keep clear of the meridian limit by** (10 minutes): with the counterweight up and less time than that left, a
  notice warns `Meridian limit in … min — no flip requested`.
- To flip by hand: after the target crosses the meridian (**LHA** has no minus sign) and with **Pier side: West**,
  press **Flip SoP** on the **Actions** card, once, and answer **Flip**.
- The hand control's **Abort** stops a swing at once; the red **Stop** on the **Actions** card (asks first) stops
  everything, tracking included.

### Backlash

The one backlash setting is **Dec backlash**, on the back of the **Plots** card: a declination guide pulse that
reverses direction is lengthened by that many motor steps, adding at most one second. 0 adds none. There is no other
backlash setting, for GoTos or for right ascension.

### Periodic error correction

Two separate things. Use one, not both.

**PPEC** (the mount's own, kept in its controller): buttons **On/Off** and **Training** at the foot of the hand
control, only on a connected mount that has it. **Training** needs tracking on and guiding running.

**PEC** (done by the server): tick **PEC** under **Visible tabs** on **Setup**. Equatorial mounts only.

1. Connect, switch **Tracking** on at the sidereal rate.
2. **PEC** tab, **Capture**: choose a **Source** (PHD2 with guide output off is best for a first curve).
3. Choose **Worm turns** (1 to 5), press **Start capture**. A slew, tracking stopping or another rate ends it.
4. Press **Start playback**.

**Tonight's PEC** captures one turn and plays it at once. Always park before switching the mount off: if the worm's
place is lost (moved by hand, hand controller used while not connected, step count jumped) the curve is marked out of
step. **Resync** finds its place again; otherwise capture a new one.

### Tracking and guide rates

- Tracking rates: **Sidereal**, **Solar**, **Lunar**, **King**, switched on and chosen on the **Actions** card. Their
  speeds, 10 to 20 arc seconds a second, are on the **Rates** card of **Setup**; **Reset** restores the usual figures.
- **Guide rates**: a percentage of sidereal, 50 % unless changed. **Guide pulse** buttons need tracking on.
- Never point at the Sun without a proper solar filter.

---

## 3. Log files and error messages

### Where the logs are

- `Documents\GS.Mounts`, kept 7 days unless changed on **Settings**.
- A folder per mount, such as `Mount1Logs`, with `GSSessionLog1-…` (what the mount was told and did) and
  `GSErrorLog1-…` (errors only). `ServerLogs` holds the server's own.
- The **Logs** page shows them. **Monitor** there chooses what is recorded.
- **Create support package** (**Settings** page, tray menu, or the head of the help's contents) zips the settings and
  two days of logs. It holds the site's location, never the access code.
- Settings are in `%ProgramData%\GreenSwampMounts`.

### The line format

```
time|ID|slot|device|category|type|thread|method|message
```

`time` is the computer's local time (`yyyy-MM-dd HH:mm:ss.fff`). `ID` numbers the entry across all logs. `slot` is
the mount number (0 is the server). `type` is `Information`, `Data`, `Warning`, `Error` or `Debug`. A line that does
not start this way continues the message above it.

In the examples below the time, ID and thread numbers are made up; the rest is as the program writes it.

### Normal: connect, park, disconnect

```
2026-01-01 21:00:00.000|00001|1|Server|Mount|Information|5|MountStart|SkyWatcher
2026-01-01 21:00:00.200|00012|1|Server|Mount|Information|5|MountConnect|StepsPerRevolution|…|…
2026-01-01 21:00:00.210|00014|1|Telescope|Server|Information|5|Log|Connected …
2026-01-01 21:05:00.000|00090|1|Server|Server|Information|7|set_Tracking|True
2026-01-01 23:00:00.000|00400|1|Server|Server|Information|7|SlewMount|from|…|to|…|SlewType|SlewPark
2026-01-01 23:00:40.000|00420|1|Server|Server|Information|7|set_AtPark|True
2026-01-01 23:00:40.010|00421|1|Server|Server|Information|7|GoToAsync|SlewPark finished|code|0|…
2026-01-01 23:01:00.000|00430|1|Server|Server|Information|5|MountStop|SkyWatcher
2026-01-01 23:01:00.010|00431|1|Telescope|Server|Information|5|Log|Disconnected
```

`Watchdog: off for this mount` is normal: the client watchdog is off unless turned on.

### Failing: the connection drops

```
…|1|Telescope|Mount|Warning|…|Log|Link Degraded
…|1|Telescope|Server|Warning|…|Alert|Link: The link to GS Mount 1 is poor
…|1|Telescope|Mount|Warning|…|Log|Link SerialFault
…|1|Server|Server|Warning|…|SerialRecovery|Started|SerialIo|Serial fault
…|1|Telescope|Server|Error|…|Alert|Link: Serial fault: the connection failed. Stopping the mount and reopening the connection
…|1|Server|Server|Warning|…|SerialRecovery|SerialIoAttempt:1|Restored:False
…|1|Telescope|Server|Error|…|Alert|Link: The connection to GS Mount 1 was lost
```

The serial fault's line is written as the recovery begins: it does not say that the mount has stopped.
`Restored:True` means the line came back; from 0.1.20 a notice says so too, `The connection to GS Mount 1 is open again,
and the mount was stopped`. A serial fault ends any slew and switches tracking off, and the server
starts neither again, even when the line comes back: check the position, then switch **Tracking** on. (A connected
program may switch it on itself.) `Link Disconnected` means the connection was given up and the mount disconnected;
pressing **Disconnect** does not write it.
From 0.1.20 a `Gave up the connection:` line that ends `The mount has answered since and confirmed that it has stopped`
gives the first failure and how long ago it was: the cable may be back by then, so read it as past, not present.

After 3 failed requests in a row the mount is **Amber** (link degraded);
after 10 it is **Red**, the server stops the mount, reopens the connection and confirms the stop. If that fails, or
the link needed it more than 5 times in 10 minutes, the mount is disconnected and stays disconnected until connected
again. `GS Mount 1 has not confirmed that it stopped and may still be moving` means just that: look at the mount.

### Failing: could not connect

The notice and the error log read **GS Mount 1 could not connect:** followed by the reason:

| Reason shown | Meaning |
|---|---|
| `Request 1 failed: NoReply` | The port or address opened, but nothing answered |
| `COM3 is not there (is the cable unplugged?)` | The saved port does not exist now |
| `Access to the path 'COM3' is denied.` | Windows' words for a port another program holds open |
| `No serial port is chosen` | **Port** is empty |
| `The USB adapter is not plugged in, and no port name is saved for it` | As it says |
| `No network address is chosen` | **Address** is empty |
| `COM3 is already used by GS Mount 2` (or `udp:…`) | Another mount in GS Mounts has that port |

### Limit hits

```
…|1|Server|Server|Warning|…|CheckAxisLimits|Meridian Limit Alarm: Park: False | Position:  | Stop Tracking: True
…|1|Server|Server|Warning|…|LimitStop|Limit: east hour angle passed | Setting: 20 | Allowance: 0 | Past: 0.0759 | Axes: -20.0759, 90.0000 | HourAngle: -1.3384 h | Altitude: 51.5000 | Side: pierEast | Before: … | By: Move -
…|1|Telescope|Server|Error|…|Alert|Mount: The east hour angle limit was passed; the mount was stopped
…|1|Server|Server|Warning|…|LimitRest|Limit: east hour angle, at rest | Axes: -20.1510, 90.0000 | Past: 0.1510 | Took: 0.060 s
```

(This example has the flip angles set to 20°.) `Setting` is that limit's own figure and `Allowance` the **Meridian
tracking limit** added to it (`none` for other limits), in degrees. `Past` is how far beyond the limit the mount was.
`By:` says what was moving it.

| Name in the message | Setting on the **Limits** card |
|---|---|
| horizon | **Lowest altitude** |
| east hour angle | **Flip Angle East of meridian** |
| west hour angle | **Flip Angle West of meridian** (plus **Meridian tracking limit** while tracking) |
| axis 1 / axis 2 | **Axis travel** (fork and altazimuth) |

| Message | Meaning |
|---|---|
| `The … limit was passed; the mount was stopped` | It moved past the limit and was stopped |
| `The … limit was reached; parking at …` | The limit is set to **Park** |
| `The move would go further past the … limit` | A move was refused; move back the other way |
| `The pulse would pass the … limit` | A guide pulse was refused |
| `The target is outside the … limit` | A GoTo or sync was refused |
| `SideOfPier: East is outside the … limit` | A flip was refused |

After a limit stop the mount's health is **Red** until the mount is tracking again or parked. It does not wait for the
notice to be read, and the notice stays unread until it is.

### Tracking and position anomalies

| Message or line | Meaning |
|---|---|
| `…: the right ascension axis is not turning at the tracking speed.` (or declination) | The axis speed worked out from positions does not match the rate. An ST4 autoguider works past the program, so its long pulses can show as this |
| `…: the … axis is moving although the mount reports it should be still.` | Unexpected movement |
| `The position is out of date: the connection to the mount is poor` | No fresh position |
| `Position rejected` | A read further off than the axes could have moved was not believed; the last good one is kept |
| `The position jumped and stayed` | Three reads agreed on a new place, as when a hand controller moved the mount |
| `Meridian limit in … min — no flip requested` (log: `FlipOverdue`) | Flip now, or the mount stops at the limit |
| `GotoSideDecision` … `Kind\|GoTo` | Why a GoTo took its side: `Side` before, `Chosen` after, `Reason` |
| `SideOfPierRequest` … `Result\|Refused` … `Why` | A flip was refused, and why |
| `…has reported a low supply voltage; it may stall or reset.` | Check the power supply |
| `Watchdog: …` | What the client watchdog saw and did |

### Replies from the mount

A line ending `failed:` followed by one of these is the mount's own refusal of a command:

`Unknown command: it does not apply to the model`, `Invalid parameter count`,
`Motor not stopped: the command cannot run while the motor runs`, `Non-hex parameter`, `Motor not energised`,
`Driver asleep`, `Mount is not tracking`, `Invalid pPEC model`, `Invalid command`, `Extra following data overtime`.

Other failures: `The axes did not stop`, `The slew did not finish in time`, `The mount did not reach the target`. These
are safety faults: check the mount before going on.

---

## 4. Troubleshooting

### It will not connect: `Request 1 failed: NoReply`

**Root cause:** the port or address opened but the mount did not answer: mount off, wrong port, wrong speed, wrong
cable, or not on the mount's network.

**Fix:**
1. Check that the mount has power and is switched on.
2. Disconnect, then **Setup**. Under **Connection** check **Serial port** or **Network (UDP)** matches the wiring.
3. Serial: press **Refresh ports** and choose the port the cable is on. Set **Baud rate** to 115200 for a built-in
   USB port, or 9600 for a hand-controller cable; if unsure, try the other.
4. Network: check the computer is on the mount's Wi-Fi network, **Address** 192.168.4.1, **Network port** 11880, unless
   the adapter was set otherwise. Raise **Reply timeout (ms)** under **Advanced**.
5. **Save settings**, return to the mount's page, press **Connect**.

### `COM… is not there (is the cable unplugged?)`

**Root cause:** the cable is out, or Windows gave the adapter another number.

**Fix:** plug the cable in; on **Setup** press **Refresh ports**, choose the port, **Save settings**, **Connect**.

### `Access to the path 'COM…' is denied.` or `… is already used by GS Mount …`

**Root cause:** another program, or another mount here, has the port.

**Fix:** close the other program that talks to the mount directly (other programs should connect through the ASCOM
driver of that mount (such as **GS Mount 1**) instead), or give each mount its own port. Then **Connect** again.

### The connection drops during a session

**Root cause:** the serial or network line stopped answering (cable, adapter, power or Wi-Fi).

**Fix:**
1. Look at the mount: the server stops it, but check it is at rest.
2. In the session log find the first `Link Degraded` or `Link SerialFault` and what happened just before.
3. Check cable, power supply (and any low-voltage notice) and, on Wi-Fi, signal; raise **Reply timeout (ms)**.
4. If the mount was disconnected, press **Connect**.
5. Compare where the mount really stands with what the pages show. If they differ, bring it exactly to the home
   position (arrow buttons, watching it), then **ReSync**, **Sync to Home position**. Never do that with the mount
   anywhere else.
6. Switch **Tracking** on and send the GoTo again.

### “GS Mount … is not configured” or “no observing site”

**Fix:** open the mount's **Setup**, choose the **Driver** and a site, **Save settings**.

### The mount stopped tracking, or parked, near the meridian

**Root cause:** it reached the meridian limit with the counterweight up: no flip was asked for, or it came too late.

**Fix:**
1. If it **stopped**: press **Find home** on the **Actions** card and watch, because the counterweight is up and the
   telescope may be near the pier (**Abort** on the hand control stops the move). When it is home, switch **Tracking**
   on and send the GoTo again. Switching **Tracking** on without that only stops it again.
2. If it **parked**: press **Unpark**, see that **Tracking** is on, send the GoTo again and watch.
   Either way the GoTo ends with the counterweight down.
3. For other nights: set **GoTo side near the meridian** to suit the imaging program (table in section 2), check that
   flips are switched on in that program, and that it waits less after the meridian than the time to the limit.
4. Only if all that is right, raise **Meridian tracking limit**, and only as far as the telescope clears the pier.

### The mount flips right after a GoTo

- **Keep current side** or **Shortest move** and a target already past the meridian: the GoTo ended counterweight up
  and the program flipped. Choose **Normal side, keep for small moves** (or **Normal side**).
- **Normal side** and a re-centre after the meridian: expected for that option. Unless the program flips by resending
  the GoTo, choose **Normal side, keep for small moves**.
- A GoTo in the last minutes before the limit: expected.

### The program's flip did nothing

**Root cause:** it flips by sending the same GoTo again, and the option keeps the side.

**Fix:** choose **Normal side**, **Save settings**, send the GoTo again.

### A GoTo or move is refused

Read the message: `outside the horizon limit` (**Lowest altitude**), an hour angle limit, `the mount is parked`
(**Unpark**), or `further past the … limit` (use the other arrow or the other axis).

### A script is told the mount is read-only

**Fix:** on the mount's **Setup**, set **Control** to **Shared** or **API only**.

### The ASCOM Chooser does not list the mounts

**Fix:** disconnect every mount, open **Settings**, press **Check registration** or **Register**.

### The pages do not open

**Root cause:** another program may be using the web port.

**Fix:** close GS Mounts, change `kestrelPort` in `settings.json`, start it again.

### A page says it is no longer connected

**Root cause:** the server ended, the network dropped or the page failed. The mount is **not** stopped by this.

**Fix:** press **Load again**. To stop the mount meanwhile use another page, or switch the mount off.

### A phone cannot connect

**Fix:** **Settings**: **Network access** ticked and a PIN, then restart the server. The mount's **Setup**: **Phone
access** ticked. Open the address in the QR code on the **Phone access** card, or use the computer's name. Five wrong PINs shut a phone out for five
minutes; type the PIN again on **Settings** and save to let it in. A new PIN sends every phone away until it is typed
there. Before 0.1.21 a new PIN took effect even when the save was refused for another value on the page: if phones were
shut out after a refused save, the PIN in force is the one that was typed then.

### Phone direction buttons go the wrong way since 0.1.17

**Root cause:** since 0.1.17 **N**, **S**, **E**, **W** go that way on the sky. A **Reverse N/S** or **Reverse E/W**
that was ticked to make up for the old behaviour now turns them round.

**Fix:** untick it. At the slowest rate with tracking on, **W** still drifts slightly east.

### A PEC curve is marked out of step

**Root cause:** the worm's place was lost (mount moved while not connected, not parked at connect, ReSync, Auto home,
step count jumped, or the curve was imported).

**Fix:** **Resync** under the curve, or capture a new one.

### The mount parked or stopped by itself with nobody there

**Root cause:** the **Client watchdog** is on: it acts when no program calls and the pages are unused.

**Fix:** read the notice and the `Watchdog:` lines. Change or switch off the card on the mount's **Setup**.

### A mount stays **Red** or **Amber** although nothing seems wrong

**Root cause:** a safety stop is not over until the mount is tracking again or parked; disconnecting does not end it. If
the server was closed before that, or the client watchdog acted, the colour stays until the notice is read.

**Fix:** check the mount, then switch **Tracking** on or press **Park**, and read the notice on the **Notices** page. A
better colour shows after 30 seconds.

### Messages go before they are read, or stay too long

**Fix:** **Settings**, **Close messages after (seconds)**: a time each for critical, error, warning and information, for
every page. 0 keeps a message until it is closed. Every notice stays on the **Notices** page.

### The setup wizard shows EQ6-R for another mount

**Root cause:** before 0.1.19 the wizard did not save the model for some mounts.

**Fix:** run the **Setup wizard** once more and choose the model.

### Start over with new settings

Close GS Mounts and delete everything inside `C:\ProgramData\GreenSwampMounts`. This removes all mounts, sites, PEC
curves, pointing models and the backups. It cannot be undone; copy the folder elsewhere first.
