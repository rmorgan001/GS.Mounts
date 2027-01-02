# Gym tab

2027-01-01. Design, approved by the owner on 2027-01-01. Nothing is built. Changed the same day after two AI reviews against the code.

**Changed by the owner on trying it, 2027-01-01.** Where the text below says something else, this holds:

- **The page** is one card read from the top down: choose a workout, the range, one tick that the mount is ready, then
  **Show me first** and **Start**. During a run the run takes its place, with **Mark position** among its figures, and the
  results come after. Explanations are behind the `?` of each choice. The rings of the gear map are gone from the page.
- **One tick** in place of five. Its help holds the five sentences.
- **Nothing is asked about the cables**: not after a connection, not every 15° of a cable check. The tick before each
  start covers them. What may have moved since the last check is said where the risks are agreed to.
- **The range** is one figure for each axis: the total, half of it each way from where a run starts. On a new
  mount it is 150° for axis 1 and 240° for axis 2, and 360° at the most. Gentle start uses no more than 90° and 180° of
  it. At 150° and 240° every test of the full workout takes about 11 minutes on an equatorial mount with no horizon
  limit. It is saved as it is typed.
- **A cable check takes no more than 5 minutes. A whole loop is meant to take less than 10**, and longer where the range
  needs it **(owner)**. So hops are as short as the time allows,
  up to 90° at full speed on a wide range, and a wide check goes round the corners of the range instead of every 15°. A
  finished check clears the whole range. No test is left out for want of time; it goes as fast as it can instead.
- **Every start begins with the whole cable check**, in every workout. Loops after the first do not repeat it.
  Under **Pick from all tests** the user has to tick it anew for each start.
- **The model is as tall as the window allows, with Stop above it**, always in sight. What to set up and
  the run are two sides of one card on the left: a start turns it over to the run's status and live figures, and when the
  run ends it stays there with the results until the user turns it back. The chart is below them, during a run
  and after it. On a phone Stop is at the foot of the screen.
- **Declination goes further than right ascension**, as its cables wind up less.
- The Stop button flashes "Stay with the mount and watch it the whole time." and "Compare the model’s position to your
  mount. If it’s different, stop the test and figure out why." from the start of a run to its end.
  They stand nowhere else.
- **Check the mount** recommends, at any range, to take off the telescope, counterweights and accessories first, so that
  nothing is damaged if the mount hits the pier **(owner, 2027-01-02; before that nothing was said of it)**. It is advice
  and holds nothing back.

Marks used below: **(owner)** is what the owner asked for or chose. **(call)** is a choice made while writing this, for
the owner to check. Everything else follows from those or from how the program works today.

## Why

To work and check the physical mount: its gears, motors, bearings and wiring **(owner)**. It is about the mount more than
the software that runs it **(owner)**. A person uses it by day, standing beside the mount, after setting it up, servicing
it or updating it.

### Goals

- Drive each axis over as much of its main gear as its limits and cables allow **(owner)**.
- Small, separate, measurable tests, no more than 30, that the user picks, orders, sets values for and loops **(owner)**.
- Stay inside every limit and setting of that mount, read again before each use, since they may change **(owner)**.
- Guard cables and equipment: warnings, confirmations, and a large Stop close by **(owner)**.
- Very easy to use, with the 3D model moving along with the mount so that the user can watch it **(owner)**.
- Progress and results shown in the tab **(owner)**.

### Not in it

- Testing the Windows ASCOM connection. ConformU and GS.TestHarness do that.
- Sync, Set Park, ReSync and site changes: they alter alignment or saved settings.
- Auto Home: it searches up to 100° an axis and resets the position counters.
- The phone hand control (`/hc`) **(call)**.
- Unattended or scheduled runs, and starting a run from the mount API or an ASCOM action **(call)**.

### What would make it a failure

- A move the user did not expect, or one that starts again after Stop.
- A result that claims more than the mount can report. Most mounts count motor steps, so a slipping clutch, a snagged
  cable, backlash and poor balance cannot be seen in the figures. The tab must say so.

## How the program works today, where it matters

| Fact | Where | What Gym does about it |
|---|---|---|
| A slew's target is checked, but not the way there | `PointingLayer.RequireReachable`, `MoveAxisTo`; `HelpEn.razor` | Checks the whole path itself |
| A move at a rate is watched by the limits; a slew in progress is not | `PointingLayer.UpdateAt` | Watches every move itself |
| Limits can be off, and -90 means no horizon limit | `LimitActionSettings.On`, `LimitSettings` | Refuses, or warns |
| A German mount has no travel limit on Dec | `LimitExcess.Measure` | Has a range of its own |
| A move at a rate goes on until told to stop. If USB or the computer fails it does not stop by itself: seen on an EQ6, 2027-01-02. A move to an angle ends at that angle | `PointingLayer.MoveAxis`, `SlewPlanner.GoTo` | Uses moves to an angle for anything fast |
| Limits trust the position counters. A mount switched on away from home has every limit in the wrong place | `MountSession.StartsAtHome`; `AxisGeometry` | Asks the user to compare the mount with the model |
| A move to an angle has no speed. A Sky-Watcher speeds up until halfway and then slows down, so a short move stays slow: seen on an NEQ6 Pro with both command sets, 2027-01-01 | `SkyWatcherDriver.GoToSteps`, `AdvancedGoTo` | Goes slowly in short hops |
| `MountSession.Stops` misses an ASCOM abort, `StopAxis`, limit and watchdog stops, and sleep | `MountSession`, `PointingLayer._halts` | Uses the layer's own count of stops |
| Settings saved during a slew reach the layer only once it is at rest | `PointingLayer.ApplyNext` | Compares the saved settings too |

## The tab

`MountBar` gets **Gym** after **Polar** **(call)**. It is off until ticked in Setup, as PEC is **(owner)**: `SlotSettings.ShowGymTab`,
default `false`. Turning it off during a run stops the run.

The owner has seen and approved this layout as a clickable mockup:

```
+----------------------+-----------------------------------------+
| 1. Choose a workout  |  Full gear workout: RA sweep   [Live]   |
|  (o) Gentle start    |                                         |
|  ( ) Full gear       |            3D model of the mount        |
|  ( ) Stiff spot      |                                         |
|  Pick from all tests |  =========-----------  Loop 2 of 10     |
+----------------------+---------------------+-------------------+
| 2. Check the mount   |  RA gear ring       |  Dec gear ring    |
|  [ ] five checks     +---------------------+-------------------+
|                      |  ################ STOP ################ |
|                      |  Show me first | Start | Mark position  |
+----------------------+-----------------------------------------+
|  Tests and values  |  Axis chart  |  Results                   |
+----------------------------------------------------------------+
```

- The model, the progress and Stop stay in view while the rest scrolls. On a narrow window Stop is fixed to the bottom.
- Stop is always enabled, red, at least 64 px high, and also answers the Escape key **(call)**.
- Messages are plain and give the figure and the reason: "Dec can't go to 80° because your horizon limit stops it at 62°."
- A test the mount cannot do is greyed out with the reason.
- Every button has a `?` help. Dropdowns show their full text. All themes and the five languages are covered.

### Ready-made workouts **(call)**

| Workout | Tests | Range |
|---|---|---|
| Gentle start (selected first) | 1, 3, 4, all Gentle | ±30°, or the user's range if smaller |
| Full gear workout | 1, 3, 4, 5, 6 | The user's range |
| Stiff spot | 7, 8 | About 10° on each side of a place the user marked and picks from a list, or a section the user gives. It cannot be chosen until something is marked, and finds nothing by itself. A mark stays until the user removes it **(owner, 2027-01-02)** |

Users can save, rename and delete their own workouts. Each is a list of tests with their values, in order, with loops.

**A saved workout that no longer fits.** Workouts are checked when the tab opens, when one is chosen, when a setting
changes and at Start.

- In the list it has a warning sign and words, not colour alone: "2 of 5 tests need attention".
- Chosen, each of those tests shows its reason in plain words with the figures, and what can be done: **Change value** opens
  the value with the nearest one that fits offered but not filled in, and **Leave out this time** skips it for this run only.
- Start is refused, naming the tests, until each has been changed or left out. Nothing is dropped without the user's choice.
- A changed value is for this run unless the user presses **Save**.
- A test that only needs the cable check says so, and offers it.
- If a setting is put back, the warning goes by itself.

### The 3D model

- The existing `Model3DCard`, with the user's mount, telescope, colours and saved view. It follows the reported axes.
- The page keeps one viewer for the tabs that show it. Gym joins Main and 3D model in that arrangement.
- **Show me first** plays the workout on the model while the mount stays still. The card shows a large
  see-through DEMO in blue (red in Night) at its top for as long as it lasts **(owner)**, and the coordinates on it are
  hidden. The path comes from the same planning code that
  a run uses, so what is shown is what would be done. It is shortened to about a minute **(call)**.
- Start, Stop, a mount that begins to move, or leaving the tab ends a preview and returns the model to the live position.

## Safety

### The user's range

Each axis has a range either side of home: RA/Az and Dec/Alt, each way, in whole degrees. New mounts start at ±30°. It can
never pass ±180° from home, which keeps cables from winding up. It is used together with the mount's limits: the smaller
always wins. It applies to Gym only and is saved with the mount.

**Widening it.** The new range takes effect only through the Cable check (test 1). Past ±90° on an axis, Gym suggests
taking off the telescope, counterweights and cables, and says that the gears then work without their usual load.

### Cable check (test 1)

Required before anything else can run, and kept with the mount between sessions **(owner)**. It covers the range that the
chosen workout needs.

- After each connection, before the first run, Gym asks: "Has anything on the mount changed since the cables were checked
  on (date)? Telescope, camera, cables, counterweights, tripod or pier." The buttons are **Nothing has changed** and **Check
  again**, which has the focus. Until it is answered only test 1 can run.
- It must be done again when the home position or the type of mount changes, and for the new part when the range is widened.
- The answer and its time are written to the session log.

How it goes:

1. It visits a grid of the range: Dec/Alt is swept at RA/Az angles no more than 15° apart **(call)**, leaving out places
   the limits exclude. Sweeping each axis alone would not show the telescope meeting a tripod leg at some other pair of
   angles.
2. It goes in hops of 0.45° **(owner)**, shorter than those of Gentle (see **Speed**), so that each move is slow and ends by
   itself.
3. Beyond ±30°, or beyond what was last cleared, it stops at each new 15° and asks "Are the cables and telescope still
   clear?" **Yes** goes on. **No** returns the way it came and keeps what was cleared so far.
4. Only the grid squares it has visited are clear. Every later move must stay in them.

The time it will take is shown first. A full flip, a park outside the range and **Find home** from outside the range have
their own path cleared in the same way, once, before they are made at full speed.

### Before a run

Start is refused, with the reason, when:

- the mount is not connected, is parked, has a fault, is moving, or its position is stale;
- limits are off;
- any other client is connected;
- a tracking or GoTo test (16 to 20) is chosen and a limit's action is **Park**: the mount would park by itself;
- a PEC capture or training, drift alignment, spiral search, snap sequence or auto home is running;
- the mount is more than 1° from home. **Move to home, then start** is offered **(owner)**: after the risks are
  agreed to, once for both, the mount goes to home in hops of 2.5° and the workout goes on by itself **(owner,
  2027-01-02)**. Its cable check still comes first. A run that ends on the way home leaves no results.

It warns, and goes on if the user agrees, when no horizon limit is set or the supply voltage is low.
With a horizon limit it says that the tests stay above it and may cover less of the gears **(owner)**.

If home itself is below the horizon limit, or within 1° of any limit, Gym says so and offers a starting place inside the
limits near home, reached in hops. The user's range is then counted from there. A move that only goes away from a limit is
allowed though it starts within 1° of it.

**Five ticks**, cleared after every run:

1. Cables are free through the whole movement.
2. The telescope clears the pier and tripod.
3. Clutches are tight and the mount is balanced.
4. I can turn off the mount’s power at any time.
5. The mount looks the same as the model. (Every limit depends on this.)

**Then, on Start**, a dialog with the tests, the time they should take and the number of loops, and:

> **Motorized and mechanical risks.** This workout makes many movements. Stay with the mount and watch it the whole time.
> From a distance, run it only with a live camera on the whole mount and its cables, and a power switch that works without
> this computer. **(owner, 2027-01-02)**
>
> I understand that motorized mounts, counterweights and tripods have moving parts, pinch points and tip-over hazards. By
> continuing I agree to keep hands, loose clothing and cables clear of moving motors and gears, and to protect the
> equipment by turning off its power if something goes wrong.

The buttons are **I agree, start** and **Cancel**. Cancel has the focus. It is asked at every start, never remembered, and
covers the loops of that run. The agreement is written to the session log with the time.

### Before every move

1. Read the settings again: those saved, and those in force. They must agree, and no change may be waiting. If the limits, home, park, axis travel, site or capabilities differ from
   those at the start, the run stops and says what changed. The user starts again, with the ticks and the agreement.
2. Check the path. Both axes move at once and may finish at different times, so every combination of the angles between
   the start and the target is checked, at 1° steps, against the cleared squares and the limits, with 1° to spare **(call)**.
3. A move that fails the check is not sent. Its test ends as **Skipped**, with the reason, and the run goes on.

### When a setting changes **(owner)**

| Setting | Before a run | During a run |
|---|---|---|
| **Safety:** limits and their actions, horizon, axis travel, home, park, site, mount type, capabilities, the user's range | Read at Start; tests that no longer fit are greyed out with the reason | The mount stops as soon as the change is saved, also in the middle of a move. The card says what changed. The user starts again, with the ticks and the agreement |
| **Results:** guide rates, tracking rates and offset, GoTo precision, shortest pulse, backlash, move rates, PEC | Read at Start | The current test ends as **Stopped**, "a setting it uses changed", and the run pauses. **Go on** repeats that test with the new setting |
| **Neither:** names, colours, voice, other tabs | No effect | No effect |

- A saved workout keeps its own values, and they are checked against the settings in force each time. One that no longer
  fits is shown with the reason, and is never changed without a word.
- A workout's tests and values cannot be edited while it runs.
- Each result keeps the settings it was made with, so that runs before and after a change are not compared as alike.
- A setting not listed in the code as one of the three kinds counts as **Safety**, so that a new one is not missed.

### During every move

The run ends, with both axes stopped, when:

- anything stops the mount: Stop, STOP ALL, a phone, an abort, `StopAxis`, the watchdog or a limit;
- the computer goes to sleep, or the server shuts down. The run does not go on after waking;
- the position is more than 1° outside the checked path, or past a limit as the limits are saved at that moment;
- an axis told to move reports no movement for 3 seconds, counted from when the command has gone out;
- the position goes stale and no new one comes within another second, the mount faults, or the connection is lost. The
  second counts only while the run itself goes on, so that a computer that is held up does not end a run **(owner)**.
  Nothing is sent meanwhile, a move ends at its own target, and the layer stops a mount that does not answer after 2 s;
- another client connects;
- the program is closed or reloaded in the browser, the connection to it is lost, or a page that can be seen is not heard
  from for 5 seconds;
- the move takes longer than twice its expected time plus 10 seconds.

While a run is on, commands to move, Sync, ReSync, Set Park and site changes from anywhere else are refused with "Gym is
running". This belongs at the layer's own move and sync entry points, since stops also go through `MountSession.Command`.
Stops are never refused. The run goes on while the user is on another tab or page of the program or has another browser tab in front **(owner)**.
Hidden pages slow their timers, so their silence must not be mistaken for a lost page.

### Stop

- The Stop button, a limit, leaving the path and a fault use `MountSession.EmergencyStop`: both axes and tracking stop at
  once, with no ramp.
- Mild endings brake in the usual way and then turn tracking off **(call)**: no answer to a question, another
  client connecting, the browser gone.
- Nothing moves by itself afterwards: no return to home, no tracking, no next test.
- The Stop path does not wait for the run to answer.
- A stop can arrive just after the run has looked for one. So the run looks, sends the command, and looks again; if a stop
  came between, it stops the mount again. `MountDashboardViewModel.UnlessStopped` does this already.
- The park position in use is put back at every ending, stops included.
- If the connection is lost during a move, a message that fills the card says: "Gym can't reach the mount. **Turn off its
  power now** if it is still moving."

### Speed **(call)**

Three ways to sweep. The first is the default everywhere.

| On the tab | How it moves | If USB or the computer fails |
|---|---|---|
| **Gentle** | Hops of 2.5° or less, each a move to an angle: about 2°/s at its fastest, 1°/s with the pauses | Ends within that hop |
| **Fast** | One move to an angle, at full slew speed | Ends at the angle that was checked |
| **Steady** | A move at a rate the user chooses | **Goes on turning until the power is off** |

- **The cable check has hops of its own, 0.45° or less (owner):** about 0.8°/s at the fastest, 0.38°/s with the pauses. It
  goes where nobody has looked yet, so there has to be time to see and to press Stop. So does anything else that clears a
  path in the same way. Every other test that says Gentle has the 2.5° hops.
- **Steady** always needs a tick that says so, at any speed. It is for listening to a smooth, unbroken movement.
- Only tests 7, 10, 13 and 14 must use Steady. Test 10 does so in runs of 20° or less **(owner)**:
  10° is too short to measure 3 and 4°/s. Test 13 does so in runs of 10° or less.
- The speeds are those of an NEQ6 Pro, measured on 2027-01-01. Both hops must be tried with both command sets before
  release; 0.45° has still to be tried with the advanced one. A mount that makes them faster is a matter for the owner and
  not for a quiet change to Steady.

### Staying with it

A run does not ask whether anyone is still watching **(owner)**: the Stop button says to stay with the mount. A question
of a test, such as whether the marks at home line up, waits 15 minutes, and then the run ends. There is a rest between loops, 10 seconds unless changed **(call)**.

## The tests

Each has a stable id, a name, a line saying what it does, its values with safe defaults, the degrees it will use, and a
result. Each returns to where it began, so that loops do not add up.

A slew already retries until it is within the mount's GoTo precision, or fails. So an arrival error says only that the move
finished, and those tests end as **Completed**, with the error shown for information. Pass marks are kept for what can
really differ. They are defaults **(call)** and can be changed for each test.

Where the driver can read encoders on the axes, Gym compares them with the motor counts. That is the only real measure of
slip, and a difference that grows is a **Warn**. Without them the tape marks of test 2 are the check.

| # | Test | Values (default) | Result and pass mark |
|---|---|---|---|
| | **Check first** | | |
| 1 | Cable check | - (always its own short hops) | User confirms |
| 2 | Home mark: goes home; compare tape marks | - | User confirms; "No" warns of a slipped clutch or lost steps |
| | **Main gears** | | |
| 3 | RA/Az full sweep | Way (Gentle), passes (1) | Completed: gear used, time |
| 4 | Dec/Alt full sweep: on a German mount at home and with the bar level on each side | Way (Gentle), passes (1) | As 3 |
| 5 | Both axes sweep | Way (Gentle), passes (1) | As 3 |
| 6 | Fill the gaps: goes to the least-used parts | Target % of what is in reach (90) | Gear used reaches the target |
| 7 | Slow crawl, for listening | Axis, speed (0.25°/s), Steady | User's marks |
| 8 | Work one section | Axis, start, end, passes (5) | Passes done, user's marks |
| 9 | Full worm turns at several places | Axis, places (5), turns (2) | Completed: turns done |
| | **Motors and small gears** | | |
| 10 | Speed ladder, both directions | Axis, speeds from the mount's move rates | Reported speed within 3% |
| 11 | Quick reversals | Axis, count (10), degrees (2) | Completed: count, time |
| 12 | Repeated starts and stops | Axis, count (10) | Completed: count, time |
| 13 | Stopping distance | Axis, speeds | Degrees and time; compared with earlier runs, no pass mark |
| 14 | Endurance | Minutes (10), speed (1°/s) | No faults; speed steady within 3% |
| 15 | Heavy-load positions | Passes (3) | Lowest voltage if reported, user's marks |
| | **Fine motion** | | |
| 16 | Tracking | Rate (sidereal), minutes (2) | Rate within 1% |
| 17 | Guide pulses N, S, E, W | Lengths from 5 to 5000 ms **(owner)**, more of the short ones | Total of each length within 15% of expected |
| | **GoTos** | | |
| 18 | GoTos across the least-used gear | Count (5) | Completed: error, time, gear used |
| 19 | Same target from both directions | Count (5) | Completed: spread |
| 20 | Star pattern | Points (8), size (20°) | Completed: error at each point |
| | **Large moves** | | |
| 21 | Pier flip and back | Size (25%), declination (80°) | Side, error, time |
| 22 | Find home | Starting distance (5°) | Home reported, time |
| 23 | Park and unpark | Size (25%), park position (the chosen one) | Parked reported, error, time |

Notes:

- **5** and the rehearsals need a new command in the pointing layer: both axes to angles, without parking. `MoveAxisTo`
  moves one axis, and a second call ends the first. It also refuses a German move of over 180°, so long ones are split.
- **9** needs the steps of a worm turn. Where the driver does not know them, the user gives the number of teeth on the main
  gear, or the test is greyed out.
- **15** is for German mounts only: RA with the counterweight bar level. It is greyed out if the range does not reach that far.
- **16 and 17** take the sky's own motion out of the figure. A length under the mount's
  own shortest pulse is not sent, and the result says so.
- **18 to 20** are slews to coordinates, so tracking is turned on for them. An alt-az mount uses them the same way.
- **Tracking** is as it was before the run when a run finishes by itself. After a stop it is off.

### Large moves in smaller steps **(owner)**

| Test | Smaller version | Full version |
|---|---|---|
| Pier flip | A rehearsal: the middle 25, 50 or 75% of the flip, either side of home, and back | The mount's own change of side, and back |
| Find home | Starts 5, 15 or 30° from home | Any distance in the range |
| Park | Starts 5, 15 or 30° from the park position if it is in the range; otherwise a rehearsal of 25, 50 or 75% of the way | The mount's own Park and Unpark |

- The smallest is the default. The degrees for each axis are shown before the move.
- A rehearsal moves the axes directly, and the result says that it did not test the mount's own command.
- The middle 25% of a flip is 22.5° of RA either side of home, so it fits the ±30° that a new mount starts with. The flip's
  own start, with the bar level, does not.
- The usual German park position is home, where part of the way would be no movement at all. Hence the starting distance.
- A rehearsal obeys the range. A full flip or park may leave it, and then needs a tick of its own for that run. Limits, the
  path check and the cable check still apply.
- A full flip turns RA about 180°. Dec turns twice the distance from the pole: 20° at declination 80°, 180° at the equator.
- Park must leave the user's chosen park position as it was. `PointingLayer.ParkAt` changes the one in use, so it has to be
  put back, which needs a small new method in the layer. Unpark may start tracking (`TrackAfterUnpark`); Gym turns it off before the next move.

## Mount types

All three types the program supports: German equatorial, fork on a wedge (`AlignmentMode.Polar`) and alt-az. The type is the
one the connected mount reports, and is never asked for. Sky-Watcher mounts and the Simulator are the drivers there are
today; another driver needs nothing new here.

| | German | Fork on a wedge | Alt-az |
|---|---|---|---|
| Axis names on the tab | RA, Dec | RA, Dec | Azimuth, Altitude |
| Axis 1 stops at | Meridian limits, east and west | Axis travel in Setup (±115°) | Axis travel in Setup (±210°) |
| Axis 2 stops at | Horizon limit only, if one is set | Axis travel (-90° to 90°) and horizon | Axis travel (-10° to 80°) and horizon |
| Axis 1 gear in reach, at the defaults | 210°, 58% | 230°, 64% | 360°, all, with the range at its widest |
| Axis 2 gear in reach, at the defaults | With RA's help, at latitude 40°: 280° (78%) with a 0° horizon limit, 240° (67%) with 20° | 180°, 50% | 90°, 25% |
| Cable check looks for | Telescope against pier or tripod, counterweight bar | Telescope against the fork base | Telescope against the base, cables round the azimuth axis |
| Greyed out at the defaults | - | 15, 21 | 15, 21 |

- Figures in reach are worked out from the settings in force. Those above are only the defaults, before a horizon limit.
- **German Dec** reaches more when RA helps. At home it reaches only 180° (0° limit) or 116° (20°). With the bar level it
  reaches a different part on each side. Test 4 uses all three places, as far as the user's RA range goes.
- **Ranges are cut to the travel.** ±30° from home on an alt-az mount at 0° altitude is -10° to 30°, and the tab says so.
- **Pier flip (21)** on a fork is the same target reached through the pole, and is called "Other side" there. It is greyed
  out when the axis travel does not allow both ways, as at the default 90°.
- **On alt-az, 21 is left out on purpose (call).** The mount's own command there turns azimuth a whole turn the other way,
  which winds the cables and leaves the range.
- **Azimuth** may reach a target by either of two angles a whole turn apart. The one the mount would take is what the path
  check looks at, so a GoTo that would go the long way round and leave the range is skipped.
- **Tracking (16)** turns both axes on an alt-az mount, so its rate is measured against the sky position and not one axis.
  Guide pulses (17) are likewise measured on the sky.
- The ticks before a run leave out "counterweight" and "pier" where the mount has none.

## Gear map

- "Main gear" is the worm wheel, the large gear on each axis. **(call: the owner wrote "spine gears")**
- One ring an axis, 360° in 1° parts. It shows what is used, how many times, what is in reach, what is not, where the axis
  is now, and the user's marks. Colour is not the only sign of any of these.
- Two figures: how much of what is in reach has been used, and how much of the whole gear that is.
- What is in reach depends on the type of mount: see **Mount types**.
- It is kept between runs. Degrees match the same teeth only while the position counters keep their relation to the gear.
  After a connection with the mount not parked, an auto home, a position jump, a sync or ReSync of more than 1°, or when the user says a clutch was released, the map says that it may no longer
  line up and offers **Start a new map**. It is never cleared without being asked.

**Mark position** records the axis, angle, direction, speed, loop and time. The mark is as wide as the axis travels in a
second, for the time it takes to react. Marks within 3° of each other on separate passes are shown as one repeated spot,
with the words "the same place each time: look at the gear here" **(call)**.

## Results

- While running: the test, its step, the loop, time left, and a chart of both axes' angle.
- Each test ends as **Completed**, **Pass**, **Warn**, **Fail**, **Skipped**, **Stopped** or **You confirmed**, with its figures and the
  pass mark. Warn is within twice the pass mark.
- With loops: the least, most and average of each figure, and whether it grows from loop to loop.
- While a test runs: its time so far and, for each axis, the total turned both ways, the top speed and how much of the main
  gear is covered in all runs, as "150° of 150° in reach" and not in percent, which reads as the whole gear **(owner)**. They stay in sight for each test that is done.
- A test that was stopped keeps its figures up to then and the move it was stopped in. It is not compared with others.
  A run that went to its end with tests left out says how many **(owner)**.
- The last 50 runs are kept for each mount. A trip home is not one of them. Any can be saved as CSV.
- Each test shows how it came out and how long it took. Its figures, why it came out so, what the figures mean, and
  "These figures come from the mount's own motor counts." are behind one `?` beside it **(owner)**. The list of tests done on the card of a run is the same.
- Starts, moves, results, stops and their reasons are written to the session log.
- A support package holds the kept runs, cable checks and gear maps, in its `Gym` folder.

## Approaches

1. **A run inside the server, one for each mount, that commands through `MountSession.Command` and so the pointing layer**
   (chosen; the owner approved it). It is the path an ASCOM program's calls end on. It can check each move and stop at
   once, and it works with the simulator. It does not test the COM connection.
2. Run in the page. Rejected: a slow or closed browser would leave the mount with nobody in charge of it.
3. A separate program that is an ASCOM client. It would test COM too, but cannot see the limits and settings in force or
   check a path, and its stop has further to go. ConformU and GS.TestHarness already do this work.

## For the builder

- The pattern to follow is `DriftAlignService`, with a narrow interface to the mount as `IDriftMount` is, so that the run can
  be tested with a fake mount and a controlled clock.
- The path check and planning are pure code in `GS.Mounts.Core`, used by the run, by **Show me first** and by the greying out
  of tests.
- `WatchdogHold` needs a value for Gym, or the client watchdog could park the mount during a run.
- Angles are mount angles throughout. `DeclinationMirrored` and the southern hemisphere must be handled in one place.
- The range, workouts and pass marks are part of the slot's settings. Old files load with the defaults. The gear map, marks
  and results are files of their own, not settings.
- Left to the builder: class names, file formats, chart drawing, and how the page says that it is still there.

## Testing

`CLAUDE.md` applies: no test depends on the speed of the computer, and a changed test is seen to fail first. One test for
each behaviour that matters. At least these:

- each reason to refuse a start, and each reason to end a run;
- nothing is sent after a stop, including a command already on its way;
- a path that crosses a limit with both ends inside is refused;
- a limit changed during a run ends it, also when it was saved in the middle of a slew;
- a move to a pair of angles the cable check did not visit is refused;
- after a connection nothing but test 1 runs until the question about changes is answered;
- sleep ends a run, and waking does not start it again;
- a limit action of Park refuses tests 16 to 20;
- a lost browser ends the run, and a page that is hidden or left does not;
- a rehearsal never leaves the range; a full flip or park needs its tick;
- the chosen park position and tracking are as they were after a finished run;
- **Show me first** sends nothing to the mount;
- German, fork and alt-az, north and south of the equator.

By hand, added to `docs/mount-tests-to-run.md`: first on the simulator, then on a real mount with nothing on it, by day, with
a hand on the power switch: Gentle start, Stop during a fast sweep, the USB cable pulled during a Gentle, a Fast and a Steady
sweep, the browser closed, and last a full flip.

## Decided by the owner, 2027-01-01

- **The rest of the RA gear is left out.** The meridian limits hold a German mount to 210°, 58% of it, at the defaults. The
  other teeth could only be brought round by releasing the clutch by hand. Gym does not offer that.
- **The cable check is kept between sessions**, with the question above after each connection. At the 0.38°/s
  measured, before the questions and any part the limits leave out, a whole check is about 13 minutes for ±30°, 1¾ hours for
  ±90° and 4 hours for the widest German range.
- **Gentle keeps its 2.5° hops, and the cable check has hops of 0.45°.** Chosen after the trial: 2.5° hops turned out to
  reach about 2°/s, not the 0.5°/s first written here.
- **The tab is hidden** until it is ticked in Setup.

## Build order **(owner)**

First a small trial of the hops on a bare real mount, since Gentle and the cable check depend on them. Done on 2027-01-01.

1. Safety checks, Stop, the 3D model, the gear map, the cable check and the main gear sweeps: tests 1 to 6.
2. Motor, tracking, guiding and GoTo tests, 7 to 20, and saved workouts.
3. The large moves, 21 to 23, with help and tips in five languages and the guided tour.

Each stage is usable, and is tried on the simulator and then a bare mount, before the next. The public release is after the
third.

## With the release

Help, tips and a guided tour in five languages, `CHANGELOG.md`, and `skills/gs-mounts-support/reference.md`.
