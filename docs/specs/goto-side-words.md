# GoTo side near the meridian: the words a user reads

The English text for `goto-side.md`, written before the code. The Setup page, the wizard, the help and the tours take
their English from here, and the other four languages are translated from it. A change to the words is made here first.
Where this file and `goto-side.md` disagree about what the mount does, `goto-side.md` is right.

How to copy from it:

- After a key in `code type`, the text that follows the colon is the string, whole. Line breaks inside it are only the
  wrapping of this file. `{0}` and `{1}` are filled in by the page.
- “Curly quotes” inside a string belong to it: they mark a name on the page. **Bold** is used only in the help.
- Lines in *italics* say where a text goes. They are not shown to the user.

## 1. The Setup page, Limits card

### Names

- `GotoSide`: GoTo side near the meridian
- `KeepSideMove`: Keep the side for moves under
- `TrackingMargin`: Tracking limit margin

### The options, in the order of the list

- `GotoSideNormalKeepSmall`: Normal side, keep for small moves
- `GotoSideNormal`: Normal side
- `GotoSideKeepCurrent`: Keep current side (default)
- `GotoSideShortest`: Shortest move

### The sentence shown under the list for the option chosen

- `GotoSideAboutNormalKeepSmall`: Every GoTo ends with the counterweight down, but a small re-centre never turns the
  mount over. Best for imaging with automatic flips.
- `GotoSideAboutNormal`: Every GoTo ends with the counterweight down. Choose it if your program flips by sending the
  GoTo again.
- `GotoSideAboutKeepCurrent`: The mount stays on the side of the pier it is on whenever it can. This is how GS.Mounts
  has always worked.
- `GotoSideAboutShortest`: The mount takes the quicker way round. Good for observing by eye; an imaging program may then
  find no flip to make.

### The line saying where the choice applies

- `GotoSideApplies`: Choice applies to targets within {0}° east / {1}° west of the meridian

### The notes behind the “?”

- `TipGotoSide`: Which side a GoTo uses when it has a choice. Keep current side is the safe default; for imaging with
  automatic meridian flips, Normal side, keep for small moves usually works best. If your program flips by sending the
  GoTo again, choose Normal side.
- `TipKeepSideMove`: A re-centre smaller than this on the sky never changes side.
- `TipTrackingMargin`: A GoTo avoids a side that would reach the meridian limit within this time. Set it longer than
  your imaging software's delay after the meridian plus your longest exposure. 0 turns it off.
- `FieldHelpMore`: More in the help

*The two flip angle notes keep the words they have and gain two sentences at the end.*

- `TipHourAngleEast`, added at the end: How far either side of the meridian the mount may choose either side of the
  pier. 15° is one hour.
- `TipHourAngleWest`, added at the end: How far either side of the meridian the mount may choose either side of the
  pier. 15° is one hour.

## 2. The setup wizard, Limits step

- `WizardMeridianFlips`: Do you image with automatic meridian flips?
- `WizardMeridianFlipsYes`: Yes
- `WizardMeridianFlipsNo`: No

*The sentence shown for each answer. Task 20 names no keys for these two; the two here are proposed.*

- `WizardMeridianFlipsYesAbout`: Sets Normal side, keep for small moves: every GoTo ends with the counterweight down,
  but a small re-centre never turns the mount over. If your program flips by sending the GoTo again, choose Normal side
  on the Setup page instead.
- `WizardMeridianFlipsNoAbout`: Leaves it on Keep current side: the mount stays on the side of the pier it is on
  whenever it can. This is the right answer if you observe by eye or are not sure.

*The note behind the “?”.*

- `TipWizardMeridianFlips`: The meridian is the line from north to south, high in the sky, that a target crosses when it
  is highest. An automatic meridian flip is your imaging program turning the mount over soon after that, so that the
  counterweight is down again. If no program does this for you, or you are not sure, answer No. You can change it later
  on the Setup page.

*The coach card: the words it has, with one sentence more at the end.*

- `TourWizardCoachLimitsBody`, added at the end: For a German mount, also answer whether a program turns the mount over
  for you at the meridian; if you are not sure, choose “No”.

## 3. The help section

*`<section id="goto-side">`, after Limits. The parts are in this order.*

Heading: **GoTo side near the meridian**

### Note at the top (`<p class="note">`)

**What changed.** A new setting chooses which side of the pier a GoTo uses near the meridian. You need not do anything:
the default, **Keep current side**, chooses the side as earlier versions did. Two things are new with every option.
First, a GoTo now avoids a side on which the mount would soon have to stop at its meridian limit. Second, if your
program asks a little late for the mount to be turned over, the mount now does it, as long as it is still inside its
**Meridian tracking limit**.

### Which should I choose?

Find the line that is most like you. The setting is on the mount's **Setup** page, on the **Limits** card.

- **I take pictures, and my program flips the mount for me at the meridian (NINA and programs like it).** Choose
  **Normal side, keep for small moves**.
- **My program flips by sending the same GoTo again after the meridian.** Choose **Normal side**.
- **I observe by eye.** Leave it on **Keep current side**. **Shortest move** reaches each target soonest, if nothing
  ever flips the mount for you.
- **I do both.** Choose **Normal side, keep for small moves**.
- **I am not sure.** Leave it on **Keep current side**. Nothing changes from earlier versions.
- **Both my flip angles are 0.** The setting does nothing. Every GoTo ends with the counterweight down.

If your program flips the mount but you do not know how, start with **Normal side, keep for small moves**. If its flip
then does nothing, change to **Normal side**.

Three words used here:

- The **meridian** is the line from north to south, high in the sky, that a target crosses when it is highest.
- A **meridian flip**, or flip, is the mount turning over: the telescope moves to the other side of the pier and points
  at the same target again.
- The **pier** is the post or tripod the mount stands on.

The setting is only for German equatorial mounts, the kind with a counterweight on a bar. It is not shown for other
mounts.

### The two ways to point

A German mount can point at a target near the meridian in two ways, one from each side of the pier. The picture shows a
mount seen from the north, pointing at the same target both ways. The target is a little west of the meridian.

*Picture `pier-sides.svg`, with this numbered list under it.*

1. **Counterweight down: the normal side.** The telescope is east of the pier and looks west. Logs call this `pierEast`.
   The mount can follow the target from here until it sets.
2. **Counterweight up: turned over.** The telescope is west of the pier and points at the same target. Logs call this
   `pierWest`. The mount can follow the target from here only for a limited time, because the telescope comes closer and
   closer to the pier.

For a target east of the meridian the names change places: the counterweight is down with the telescope west of the
pier, `pierWest`.

A mount that follows a target across the meridian starts with the counterweight down and ends with it up. That is why
imaging programs flip the mount soon after the meridian: the counterweight is down again, and the mount can go on for
the rest of the night.

### What each option does

Each option is followed by the same example: an imaging program starts from park, 30 minutes before its target reaches
the meridian. Just after the meridian it re-centres the target, which is a very small GoTo.

**Normal side, keep for small moves**

- What it does: every GoTo ends with the counterweight down, except a small one, which stays on the side the mount is
  on. Small means under 5°, unless you change **Keep the side for moves under**.
- What you will notice: each new target starts with the counterweight down, and a small re-centre does not turn the
  mount over.
- When to pick it: a program flips the mount for you.
- Example: the first GoTo ends with the counterweight down. The re-centre leaves the mount on its side. The program then
  flips the mount once, when it is ready.

**Normal side**

- What it does: every GoTo ends with the counterweight down, however small it is.
- What you will notice: the first GoTo after the target crosses the meridian turns the mount over.
- When to pick it: your program flips by sending the same GoTo again.
- Example: the first GoTo ends with the counterweight down. The re-centre just after the meridian turns the mount over
  by itself, perhaps before your program expects it.

**Keep current side (default)**

- What it does: the mount stays on the side of the pier it is on whenever it can.
- What you will notice: the mount turns over less often, but a GoTo can end with the counterweight up.
- When to pick it: you observe by eye, or you are not sure.
- Example: the first GoTo keeps the side the mount was parked on, so the counterweight can end down or up. (From a park
  that points at the pole it ends down.) The re-centre leaves the mount on that side. If the counterweight was down at
  the start, the program flips the mount as usual. If it was up at the start, the program finds no flip to make.

**Shortest move**

- What it does: the mount takes the quicker way round to the target.
- What you will notice: GoTos are quick, but the counterweight can end up or down.
- When to pick it: you observe by eye and nothing ever flips the mount for you.
- Example: from some park positions the first GoTo ends with the counterweight up, although the target is still east of
  the meridian. The program then finds no flip to make.

A sync, which tells the mount exactly where it is pointing, never changes the side, whichever option you choose.

### Flip angles in time

The sky turns 15° in one hour, so an angle from the meridian is also a time: 15° is one hour, 10° is 40 minutes and 5°
is 20 minutes.

- **Flip Angle East of meridian** is how long before the meridian the mount may already point either way.
- **Flip Angle West of meridian** is how long after the meridian it may still point either way.

Example: both are 15°, as they are to start with. A target can then be reached either way from one hour before it
crosses the meridian until one hour after. Only during those two hours does **GoTo side near the meridian** matter. At
any other time there is one way to point, with the counterweight down, and every option does the same.

An angle of 0 means no choice on that side of the meridian: a GoTo there always ends with the counterweight down. With
both at 0, the setting does nothing.

### How it fits with the limits

The picture shows one target's night as a line, from earlier on the left to later on the right. The mount starts with
the counterweight down, and nobody flips it.

*Picture `meridian-timeline.svg`, with this numbered list under it.*

1. **The east flip angle.** From here on, a GoTo to this target can use either side of the pier. Your option decides
   which.
2. **The meridian.** The target is at its highest. If the mount is not flipped, the counterweight now begins to rise
   above the telescope. Imaging programs usually flip the mount soon after this.
3. **The west flip angle.** From here on, a GoTo always ends with the counterweight down.
4. **The margin.** These are the last minutes before number 5: 10 minutes, unless you change **Tracking limit margin**.
   A GoTo no longer takes the side that is about to run out. If no flip has been asked for, a notice warns you.
5. **The tracking limit.** The mount can follow the target no further on this side. It does what you chose under **At
   the meridian limit**: it stops tracking, it parks, or, if you chose to do nothing, it carries on.

**Meridian tracking limit** says how far number 5 is after number 3. It is 0° to start with, so the two are then at the
same place, and the margin comes just before them. With 5° the mount goes on for 20 minutes past the west flip angle.
Raise it only if you have checked that the telescope stays clear of the pier.

**The margin works with every option.** Example: both flip angles are 15° and the tracking limit is 0°. You send a GoTo
to a target that crossed the meridian 55 minutes ago. With the counterweight up, the mount would have to stop after 5
minutes. So the GoTo ends with the counterweight down, even with **Keep current side** and even for a small re-centre. A
margin of 0 turns this off.

**A late flip still works.** If your program asks for the flip between number 3 and number 5, the mount makes it. After
number 5 it is refused. While **Meridian tracking limit** is 0° the two are at the same place, so there is no time for a
late flip.

The margin and the late flip need **Limits On** ticked, and **At the meridian limit** set to stop or park. Otherwise
nothing stops the mount at number 5, and it could run into the pier.

### Troubleshooting

**1. My imaging program says no flip is needed, though the target has crossed the meridian**

- Why: the mount was already on the side a flip would take it to. An earlier GoTo took it there. This happens with
  **Shortest move**, or with **Keep current side** after a park on that side. It also happens with **Normal side**, when
  a re-centre just after the meridian has turned the mount over.
- What to change: nothing for tonight; the mount can go on following this target. For the next nights choose **Normal
  side, keep for small moves**.

**2. The mount flips right after a GoTo**

- Why: the target had already crossed the meridian, and **Keep current side** kept the mount on the side it was on, with
  the counterweight up. Your program saw that and flipped the mount at once.
- What to change: choose **Normal side, keep for small moves**. The GoTo then ends with the counterweight down, and no
  flip is needed.

**3. The mount stopped tracking, or parked, near the meridian**

- Why: the mount reached its tracking limit with the counterweight up, and did what **At the meridian limit** says. This
  protects the telescope from the pier. Either no flip was asked for, or it came too late.
- Where to look: the **Notices** page. “Meridian limit in 9 min — no flip requested” is the warning that comes first;
  the number is the minutes that were left. In the session log the same warning is the line `FlipOverdue`, and
  `MeridianHeadroom` lines show the time running out.
- What to change: check that automatic flips are switched on in your imaging program, and that it flips early enough.
  Set **Tracking limit margin** longer than your program's delay after the meridian plus your longest exposure. If the
  telescope stays clear of the pier, you can also raise **Meridian tracking limit**.

**4. A flip was refused**

- Why: the flip was asked for too late, after the tracking limit. (With **Limits On** unticked, or **At the meridian
  limit** set to do nothing, too late is already after the west flip angle.) Or the counterweight was already down and
  the target was outside the flip angles, where there is only one way to point.
- Where to look: the line `SideOfPierRequest` in the session log. It says `Result|Refused`, and why.
- What to change: if it was too late, make your program flip sooner after the meridian, or raise **Meridian tracking
  limit** if the telescope stays clear of the pier. If the counterweight was already down, no flip was needed.

**5. My imaging program's flip did nothing**

- Why: your program flips by sending the same GoTo again, and your option keeps the mount on its side for so small a
  move.
- What to change: choose **Normal side**.

**6. I want to know why the mount took that side**

- Where to look: the mount's session log, on the **Logs** page. Find the last line that has `GotoSideDecision` and
  `Kind|GoTo` in it. Each GoTo writes one. A line with `Kind|Question` is only a program asking which side a GoTo would
  take.
- What it says: `Side` is the side the mount was on, `Chosen` is the side it went to, and `Reason` is why. The sides are
  named `pierEast` and `pierWest`, as under the first picture.
- `KeepCurrent`, `Normal` and `Shortest`: your option decided.
- `SmallMove`: the move was small, so the mount stayed on its side.
- `Guard`: the other side would have reached the meridian limit within the margin.
- `OutsideLimits`: the target was outside the flip angles, so there was only one way to point.
- `ForcedFlip`: a program, or the **Flip SoP** button, asked for the flip.
- `AtPole` and `TargetAtPole`: the mount, or the target, was at the pole of the sky, where the two sides are not told
  apart.

### Glossary

- **Counterweight down, counterweight up**: whether the counterweight hangs below the telescope or stands above it. Down
  is the normal way.
- **Flip angle**: how far from the meridian the mount may point either way. There is one for the east and one for the
  west.
- **GoTo**: a command that sends the mount to a target.
- **Hour angle**: how far a target is from the meridian, counted as time. One hour west means it crossed the meridian an
  hour ago.
- **Margin**: the last minutes before the tracking limit. A GoTo avoids a side that would run out within them.
- **Meridian**: the line from north to south, high in the sky, that a target crosses when it is highest.
- **Meridian flip**: the mount turning over to point at the same target from the other side of the pier.
- **Pier side**: the side of the pier the telescope is on. `pierEast` means east of the pier, usually looking west.
  `pierWest` means west of the pier, usually looking east.
- **Pointing state**: another name for pier side, used in the documents of ASCOM, the standard by which programs talk to
  mounts.
- **Tracking**: the mount turning slowly to follow a target as the sky moves.
- **Tracking limit**: how far past the west flip angle the mount may go on tracking with the counterweight up. There it
  stops, parks or does nothing, as you chose.

## 4. The Setup page tour

*Three cards after `SetupLimits`. A card's key is `Tour`, the step's name, and `Title` or `Body`.*

- `TourSetupGotoSideTitle`: GoTo side near the meridian
- `TourSetupGotoSideBody`: Near its highest point, a target can be reached from either side of the pier. If a program
  flips the mount for you, which means turning it over to the other side, choose “Normal side, keep for small moves”, or
  “Normal side” if it flips by sending the GoTo again. Otherwise leave “Keep current side”; the help has more under
  “Which should I choose?”.
- `TourSetupKeepSideMoveTitle`: Keep the side for moves under
- `TourSetupKeepSideMoveBody`: A GoTo shorter than this leaves the mount on the side it is on, so a small re-centre does
  not turn it over. Five degrees suits most people, so leave it if you are not sure. The help has more.
- `TourSetupTrackingMarginTitle`: Tracking limit margin
- `TourSetupTrackingMarginBody`: A GoTo avoids a side on which the mount would have to stop at its meridian limit within
  this many minutes. If you take pictures, set it longer than your program's delay after the meridian plus your longest
  exposure; otherwise leave it at 10. The help has more.

## 5. The tour “How meridian flips work”

- `TourTopicMeridianFlips`: How meridian flips work

*Ten cards, in this order. The first shows the picture `pier-sides.svg`, without the list under it.*

- `TourMeridianTwoWaysTitle`: Two ways to point
- `TourMeridianTwoWaysBody`: The meridian is the line from north to south, high in the sky, that a target crosses when
  it is highest. Near it, a German mount can point at the same target in two ways: with the counterweight down, number
  1, or with the counterweight up, number 2. A meridian flip is the mount turning over from one to the other.
- `TourMeridianFlipAnglesTitle`: The flip angles
- `TourMeridianFlipAnglesBody`: The two flip angles on this card say how far east and west of the meridian the mount may
  point either way. Fifteen degrees is one hour. Outside them there is only one way to point, with the counterweight
  down.
- `TourMeridianGotoSideTitle`: Which side a GoTo takes
- `TourMeridianGotoSideBody`: If a program flips the mount for you, choose “Normal side, keep for small moves”. If the
  program flips by sending the GoTo again, choose “Normal side”. If you observe by eye, or are not sure, leave “Keep
  current side”.
- `TourMeridianMarginTitle`: The tracking limit and its margin
- `TourMeridianMarginBody`: “Meridian tracking limit” says how far past the west flip angle the mount may go on
  following a target. A GoTo avoids a side that would reach that point within the margin. If you take pictures, set the
  margin longer than your program's delay after the meridian plus your longest exposure; otherwise leave it at 10.
- `TourMeridianActionTitle`: What happens at the limit
- `TourMeridianActionBody`: If nobody flips the mount in time, it reaches the meridian limit, and here you choose what
  it does then. Stop tracking is the usual choice; it can also park. With do nothing, the telescope could run into the
  pier.
- `TourMeridianDialTitle`: The flip angles dial
- `TourMeridianDialBody`: This dial shows where the mount is, with the space between the two flip angles shaded. It
  counts down the time until tracking reaches the limit, and says what will happen there.
- `TourMeridianHeadroomTitle`: The room left
- `TourMeridianHeadroomBody`: This gauge shows how far the mount is from its nearest limit, and which limit that is.
  Green is more than 15 degrees, amber is 5 to 15, and red is less than 5.
- `TourMeridianFlipButtonTitle`: Flip the mount yourself
- `TourMeridianFlipButtonBody`: “Flip SoP”, short for side of pier, asks you first, then turns the mount over and points
  it at the same place again. A thumbs up means the mount can be flipped now. A big tick means a flip is under way.
- `TourMeridianNoticeTitle`: If the limit is reached
- `TourMeridianNoticeBody`: This is an example of the notice you get when the mount has passed its meridian limit and
  was stopped. The words “hour angle limit” in it mean the same limit. An earlier warning tells you how many minutes are
  left when no flip has been asked for.
- `TourMeridianMoreTitle`: Where to read more
- `TourMeridianMoreBody`: The help has a section named “GoTo side near the meridian”. It begins with “Which should I
  choose?”, and it says what to do when a flip does not go as you expect. If you are not sure, leave the setting as it
  is.
