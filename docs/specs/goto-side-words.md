# GoTo side near the meridian: the words a user reads

The English text for `goto-side.md`, written before the code. The Setup page, the wizard, the help and the tours take
their English from here, and the other four languages are translated from it. A change to the words is made here first.
Where this file and `goto-side.md` disagree about what the mount does, `goto-side.md` is right.

How to copy from it:

- After a key in `code type`, the text that follows the colon is the string, whole. Line breaks inside it are only the
  wrapping of this file. `{0}` and `{1}` are filled in by the page.
- “Curly quotes” inside a text belong to it: they mark a name as the page or a notice has it. **Bold** is used only in
  the help.
- A field's label carries its unit in brackets, as its neighbours' do. In running text the label is named without the
  unit.
- Lines in *italics* say where a text goes. They are not shown to the user.
- The Setup page, the wizard, each tour and the help are each read alone, so each explains its own words. A change made
  in one may be needed in the others.

## 1. The Setup page, Limits card

### Names

- `GotoSide`: GoTo side near the meridian
- `KeepSideMove`: Keep the side for moves under (°)
- `TrackingMargin`: Keep clear of the meridian limit by (min)

### The options, in the order of the list

- `GotoSideNormalKeepSmall`: Normal side, keep for small moves
- `GotoSideNormal`: Normal side
- `GotoSideKeepCurrent`: Keep current side (default)
- `GotoSideShortest`: Shortest move

### The sentences shown under the list for the option chosen

- `GotoSideAboutNormalKeepSmall`: A GoTo of {0}° or more (you can change this below) ends with the counterweight, the
  weight on the bar, down. A shorter one, such as a small correction to centre a target, normally does not change the
  side. Best when an imaging program does a meridian flip for you: it swings the telescope across to the other side of
  the mount after a target has passed its highest point. If it does so by sending the same GoTo again, choose Normal
  side instead.

  *{0} is the number in “Keep the side for moves under (°)”, written as that field writes it. While the field holds
  something that is not a number in its range, it is the mount's saved value.*

- `GotoSideAboutNormal`: A GoTo ends with the counterweight (the weight on the bar) down, even a small one. Choose it if
  your program sends the same GoTo again to do a meridian flip: to swing the telescope across to the other side of the
  mount after a target has passed its highest point.
- `GotoSideAboutKeepCurrent`: The telescope stays on the side of the mount it is on where it can, as in earlier
  versions. Leave it here if you observe by eye, if no imaging program swings the telescope across for you, or if you do
  not know whether one does. If one does but you do not know how, choose Normal side, keep for small moves, and see “How
  do I know how my program flips?” in the help.
- `GotoSideAboutShortest`: The mount takes the shorter way to the target. Good for observing by eye. Not for an imaging
  program that swings the telescope across for you after a target has passed its highest point (a meridian flip): it may
  find no flip to do.

### The line saying where the choice applies

- `GotoSideApplies`: The choice matters only for targets from {0}° east to {1}° west of the meridian, the line from
  north to south across the top of the sky. Elsewhere the mount has only one way to point.
- `GotoSideAppliesNowhere`: Both flip angles are 0, so the mount never has a choice of side and this setting has no
  effect.

*The second is shown in place of the first while both flip angles are 0.*

### The notes behind the “?”

- `TipGotoSide`: Near the meridian, the line from north to south across the top of the sky, the telescope can point at a
  target from either side of the mount; this says which side a GoTo uses. Keep current side is the default and suits
  observing by eye. If an imaging program does meridian flips for you (swings the telescope across to the other side
  after a target has crossed the meridian), choose Normal side, keep for small moves, or Normal side if it does so by
  sending the same GoTo again. If your program flips but you do not know how, choose Normal side, keep for small moves,
  and see “How do I know how my program flips?” in the help.
- `TipKeepSideMove`: Used only with Normal side, keep for small moves. A GoTo shorter than this many degrees, such as a
  small correction to centre a target, normally does not change the side of the mount the telescope is on. 5° is about
  ten full Moons side by side. A short GoTo still changes the side if the mount would otherwise soon have to stop at its
  meridian limit, or if the target can be reached only from the other side.
- `TipTrackingMargin`: With the counterweight (the weight on the bar) up, the mount can follow a target past the
  meridian, where it is highest, only as far as the meridian limit: “Flip Angle West of meridian” plus “Meridian
  tracking limit”. A GoTo does not use that side if fewer than this many minutes would be left. A notice also warns you
  when fewer are left and no meridian flip (the telescope swinging across to the other side) has been asked for. If a
  program flips for you, set this longer than the time it waits after the meridian plus your longest exposure; for a
  wait of 5 minutes and exposures of 5 minutes, set 15. The wait plus the exposure must also be shorter than the time
  from the meridian to the meridian limit (one hour with 15° and 0°), or the mount stops before the flip. 0 turns off
  both the rule and the notice.
- `FieldHelpMore`: More in the help

*Four notes of fields that are on the card today, whole. The first two gain the choice of side. All four now say which
limit they mean. The wizard shows the first three too.*

- `TipHourAngleEast`: The meridian is the line from north to south across the top of the sky, where a target is highest.
  Up to this many degrees before a target reaches it, a GoTo may use either side of the mount; earlier than that, a GoTo
  ends with the counterweight, the weight on the bar, down. 15° is one hour. A German mount moved by hand with the
  counterweight up also stops at this angle.
- `TipHourAngleWest`: The meridian is the line from north to south across the top of the sky, where a target is highest.
  Up to this many degrees after a target has crossed it, a GoTo may use either side of the mount; later than that, a
  GoTo ends with the counterweight, the weight on the bar, down. 15° is one hour. With the counterweight up, a German
  mount can follow a target to this angle plus “Meridian tracking limit”: that is its meridian limit.
- `TipTrackingLimit`: How many degrees past “Flip Angle West of meridian” a German mount may go on following a target
  with the counterweight, the weight on the bar, up. The two angles added together are the meridian limit, where the
  mount stops, parks or goes on, as you choose. Usually 0°. 1° is 4 minutes. Raise it only if the telescope stays clear
  of the pier, the post or tripod under the mount, that far.
- `TipMeridianAction`: What tracking does at the meridian limit (“Flip Angle West of meridian” plus “Meridian tracking
  limit”), or at the axis limit of a fork or altazimuth mount: stop (usual), do nothing, or park. With do nothing the
  mount goes on, and the telescope could hit the pier. Moving by hand into a limit always stops.

### Messages when a value is refused

*Shown in English in every language, as the validator's other messages are.*

- The move: The move that keeps the side must be 0.5 to 15 degrees
- The margin: The time to keep clear of the meridian limit must be 0 to 60 minutes
- The option: The GoTo side near the meridian cannot be used

## 2. The setup wizard, Limits step

- `WizardMeridianFlips`: Does an imaging program do meridian flips for you? (It swings the telescope across to the other
  side of the mount after a target has passed its highest point.)
- `WizardMeridianFlipsYes`: Yes
- `WizardMeridianFlipsNo`: No

*The sentences shown for each answer. Task 20 names no keys for these two; the two here are proposed.*

- `WizardMeridianFlipsYesAbout`: Sets “Normal side, keep for small moves”: a GoTo of 5° or more ends with the
  counterweight (the weight on the bar) down, and a shorter one normally does not change the side the telescope is on.
  If your program flips by sending the same GoTo again, choose “Normal side” on the Setup page instead. If you do not
  know how it flips, keep this answer and see “How do I know how my program flips?” in the help.

  *5 is the value to start with; where the page can show the mount's own value it does.*

- `WizardMeridianFlipsNoAbout`: Sets “Keep current side”: the telescope stays on the side of the mount it is on where it
  can. This is the right answer if you observe by eye, if no program flips for you, or if you do not know whether one
  does.

*The note behind the “?”.*

- `TipWizardMeridianFlips`: The meridian is the line from north to south across the top of the sky, where a target is
  highest. Soon after a target crosses it, an imaging program can swing the telescope across to the other side of the
  mount, so that the mount can go on following the target. If no program does this for you, or you do not know whether
  one does, answer No. If one does but you do not know how, answer Yes and see “How do I know how my program flips?” in
  the help. With “Limits On” ticked, “At the meridian or axis limit” set to “Stop” or “Park”, and a telescope that stays
  clear of the pier (the post or tripod under the mount) as far as your flip angles and the meridian limit, the worst
  that a wrong answer does is a flip you did not expect, or tracking that stops and imaging time lost. The limits are
  only angles: the mount cannot see the pier. With “Limits On” not ticked, or with “Carry on”, nothing stops the mount
  at the meridian limit, whatever you answer: a telescope left with the counterweight, the weight on the bar, up goes on
  turning and can hit the pier. You can change it later on the Setup page.

*The coach card: the words it has, with three sentences more at the end.*

- `TourWizardCoachLimitsBody`, added at the end: For a German mount, the kind with a weight on a bar, also say whether
  an imaging program swings the telescope across for you after a target has passed its highest point. If you do not know
  whether one does, choose “No”. If one does but you do not know how, choose “Yes” and see “How do I know how my program
  flips?” in the help.

## 3. The help section

*`<section id="goto-side">`, after Limits. The parts are in this order.*

Heading: **GoTo side near the meridian**

### Note at the top (`<p class="note">`)

**What changed.** The setting “GoTo side near the meridian” is new. It says from which side of the mount the telescope
points after a GoTo to a target near its highest place in the sky. Its default, “Keep current side”, chooses the side as
earlier versions chose it. Two more things are new, whichever option you choose. First, and on from the start: a GoTo
does not use a side on which the mount would have to stop within 10 minutes. Second: an imaging program can move the
telescope to the other side until one hour after the target's highest place, as before, and now it can have more time
after that, if you set “Meridian tracking limit” above 0°. Both are explained under “How it fits with the limits”.

### Which should I choose?

Find the line that is most like you. The setting is on the mount's “Setup” page, on the “Limits” card. The words
**meridian**, **flip**, **flip angles** and **counterweight down** are explained just below.

“Normal side” in the names of the options means the side on which the counterweight is down.

- **I take pictures, and my program flips the mount for me at the meridian (NINA and programs like it).** Choose “Normal
  side, keep for small moves”.
- **My program flips by sending the same GoTo again after the meridian.** Choose “Normal side”.
- **I take pictures with a program that flips for me, but I do not know how it flips.** Choose “Normal side, keep for
  small moves”, and watch the first flip on the first night. “How do I know how my program flips?”, below, says what to
  look for.
- **I take pictures, and nothing flips the mount: my program cannot, or I have switched it off.** Leave it on “Keep
  current side”. No option flips the mount for you while it follows a target. The mount follows the target to the
  meridian limit and does there what “At the meridian limit” says. To start with, it stops tracking, and the rest of the
  night on that target is lost.
- **I observe by eye.** Leave it on “Keep current side”. This is also for you if you send GoTos by hand from a
  planetarium program. “Shortest move” gets to some targets sooner; try it only if that matters to you and no program
  flips the mount for you.
- **I do both.** Choose “Normal side, keep for small moves”. When you observe by eye you will notice little. Near the
  meridian, a GoTo of 5° or more may swing the telescope across to the other side, where “Keep current side” would not.

  *5 is the value to start with; where the page can show the mount's own value it does.*

- **I do not understand any of this, or I am not sure whether anything flips the mount.** Leave it on “Keep current
  side”. The side is then chosen as earlier versions chose it.
- **Both my flip angles are 0.** The setting does nothing. Every GoTo ends with the counterweight down.

**What if I choose wrong?** The setting only chooses between two ways of pointing that your flip angles already allow.
By itself it cannot send the telescope where your flip angles do not allow it. What can go wrong depends on your limits:

- **“Limits On” is ticked, and “At the meridian limit” is set to “Stop tracking” or “Park”.** This is how they are to
  start with. If the telescope stays clear of the pier as far as your flip angles and the meridian limit, the worst that
  a wrong choice does is a flip that you did not expect, or tracking that stops at the meridian limit and imaging time
  that is lost. Check once that it stays clear: the limits are only angles, and the mount cannot see the pier.
- **“Limits On” is not ticked, or “At the meridian limit” is set to “Do nothing”.** Nothing stops the mount at the
  meridian limit, whatever you choose here. A telescope left with the counterweight up goes on turning and can hit the
  pier. No choice of side protects you from that.

**The words used here**

- The **meridian** is the line from north to south across the top of the sky. A target is highest when it crosses this
  line.
- **Counterweight down** means that the weight on the bar hangs lower than the telescope. This is the normal way.
  **Counterweight up** means that it stands higher than the telescope.
- A **meridian flip**, or **flip**, means that the telescope swings across to the other side of the mount and points at
  the same target again. The counterweight is then down.
- The **flip angles** are “Flip Angle East of meridian” and “Flip Angle West of meridian”. They say how near the
  meridian a target must be for the mount to have a choice of side.
- The **meridian limit** is the place past the meridian where the mount may follow a target no further with the
  counterweight up. It is “Flip Angle West of meridian” and “Meridian tracking limit” added together. To start with that
  is 15° and 0°, which is one hour after the meridian. The limit is there to keep the telescope off the pier, the post
  or tripod that the mount stands on.

“Flip Angle East of meridian”, “Flip Angle West of meridian”, “Limits On”, “Meridian tracking limit” and “At the
meridian limit” are all on the same “Limits” card as this setting.

**How do I know how my program flips?** There are two kinds of program. One kind tells the mount to change side. The
other kind sends the GoTo to the same target again and expects the mount to change side by itself. To find out which you
have, watch one flip.

Before you begin, look at the “Limits” card. “Limits On” should be ticked, and “At the meridian limit” set to “Stop
tracking” or “Park”, as they are to start with: the mount then stops tracking or parks at the meridian limit if no flip
is made. If they are not set so, nothing stops the mount and no notice warns you. In that case, or if you have not yet
checked that the telescope stays clear of the pier as far as the meridian limit, do not leave the mount during the test.

1. Choose “Normal side, keep for small moves”, and save. Only then send the GoTo to a target that has not reached the
   meridian yet, well away from where the telescope points now. Look at the mount: the counterweight is down.
2. Stay by the mount when the target crosses the meridian, until your program says that it has flipped.
3. If the telescope has swung across and the counterweight is down again, the flip was made. Your program tells the
   mount to change side. Leave the setting as it is.
4. If the telescope is where it was, the counterweight is up, and “Pier side” on the mount's page has not changed, the
   flip was not made. Your program sends the GoTo again. Choose “Normal side”, save, and send the GoTo to the target
   again. Or press “Flip SoP” on the mount's “Actions” card for tonight, and choose “Normal side” for the next night.
5. If your program has said nothing about a flip when the warning notice comes, do not wait longer. To start with, the
   meridian limit is one hour after the meridian (15°) and the notice comes 10 minutes before it: 50 minutes after the
   target crossed the meridian. If your meridian limit is different, count 4 minutes for each degree. If that time comes
   and there has been neither a flip nor a notice, do not wait for the notice. In both cases, if the counterweight is
   up, press “Flip SoP”; if the flip is refused, press “Find home” and see “A flip was refused” under “Troubleshooting”.
   Then check that flips are switched on in your program, and watch again another night.

There is time for this. With the limits as they are to start with, the mount goes on following the target for one hour
after the meridian and then stops tracking. When 10 minutes are left, a notice warns you.

The setting is only for German equatorial mounts, the kind with a counterweight on a bar. It is not shown for other
mounts.

### The two ways to point

The telescope can point at a target near the meridian from either side of the mount. The picture shows one German mount
twice, seen from the north. Both times it points at the same target, a little west of the meridian.

*Picture `pier-sides.svg`, with this numbered list under it.*

1. **Counterweight down, the normal way.** The telescope is on the east side and looks west. The mount can follow the
   target from here until it sets. The mount's page shows “Pier side: East”, and the log calls it `pierEast`.
2. **Counterweight up.** The telescope is on the west side and points at the same target. The mount can follow the
   target from here only as far as the meridian limit, because the telescope comes closer and closer to the pier. The
   mount's page shows “Pier side: West”, and the log calls it `pierWest`.

“Pier side” says where the telescope is, not where it looks. It does not say by itself whether the counterweight is up.
For a target east of the meridian, the telescope is on the west side when the counterweight is down, and the page shows
“Pier side: West”.

*Task 18: a sentence on “Pier side” south of the equator goes here, once the test in Task 2 has shown what is true.*

**Before and after the meridian.** The counterweight changes between down and up by itself as the mount follows a target
across the meridian. So there are two cases with the counterweight up, and they are opposites:

- **Counterweight up, target still east of the meridian.** As the target crosses the meridian, the counterweight goes
  down. The mount can then follow the target until it sets. An imaging program finds nothing to flip, and all is well.
- **Counterweight up, target already west of the meridian.** The mount can follow the target only as far as the meridian
  limit, so a flip is needed. An imaging program that flips will do it at once.

The usual case is a target east of the meridian with the counterweight down. As the target crosses, the counterweight
goes up. That is why imaging programs do a flip soon after the meridian.

### What each option does

The example is the same for each option. The mount is parked: it is at rest in the place you chose for it. 30 minutes
before a target reaches the meridian, an imaging program sends the first GoTo. Just after the meridian the program sends
a very small GoTo, to put the target back in the middle of the picture. This is called a re-centre.

**Normal side, keep for small moves**

- What it does: a GoTo of 5° or more ends with the counterweight down. A shorter one normally does not change the side.
  5° is about ten full Moons side by side, or three fingers held at arm's length. You can change it with “Keep the side
  for moves under”.

  *5 is the value to start with; where the page can show the mount's own value it does.*

- What you will notice: a GoTo to a new target ends with the counterweight down. A re-centre does not swing the
  telescope across, except when the mount would soon have to stop at the meridian limit.
- When to pick it: a program flips the mount for you, and it does not do so by sending the same GoTo again, or you do
  not know how it does so.
- Example: the first GoTo ends with the counterweight down. The re-centre does not change the side, so the counterweight
  is now up. Then the program does its flip, once.

**Normal side**

- What it does: a GoTo ends with the counterweight down, even a small one.
- What you will notice: the first GoTo after the target has crossed the meridian swings the telescope across.
- When to pick it: your program flips by sending the same GoTo again.
- Example: the first GoTo ends with the counterweight down. The re-centre just after the meridian swings the telescope
  across, perhaps before your program expects it. The program then has nothing left to flip.

**Keep current side (default)**

- What it does: the telescope stays on the side it is on where it can.
- What you will notice: the telescope swings across less often, but a GoTo can end with the counterweight up.
- When to pick it: you observe by eye, no program flips the mount for you, or you do not know whether one does.
- Example: the first GoTo leaves the telescope on the side it was parked on, so before the meridian the counterweight
  can be down or up. The re-centre does not change the side. If the counterweight was down, it goes up at the meridian
  and the program does its flip as usual. If it was up, it goes down at the meridian, and the program finds nothing to
  flip. (If the telescope was parked pointing at the pole, the place in the sky that all stars turn around, the first
  GoTo ends with the counterweight down.)
- If the first GoTo is to a target that has already crossed the meridian, it can end with the counterweight up. The
  program then does a flip at once.

**Shortest move**

- What it does: the mount takes the shorter way to the target.
- What you will notice: some GoTos are quicker, but a GoTo can end with the counterweight up.
- When to pick it: you observe by eye, you want the quickest GoTo, and no program flips the mount for you.
- Example: from some park positions the first GoTo ends with the counterweight up, 30 minutes before the meridian. It
  goes down as the target crosses, and the program finds nothing to flip.

A sync does not change the side, whichever option you choose. A sync is what you or your program does after centring a
target, to tell the mount exactly where it points.

### Flip angles in time

The sky turns 15° in one hour. So an angle from the meridian is also a time: 15° is one hour, 10° is 40 minutes and 5°
is 20 minutes.

- “Flip Angle East of meridian”: how long before a target reaches the meridian the mount begins to have a choice of
  side.
- “Flip Angle West of meridian”: how long after the meridian the mount still has a choice of side.

Example: both are 15°, as they are to start with. The mount then has a choice from one hour before the target crosses
the meridian until one hour after. Only in those two hours does “GoTo side near the meridian” matter. At other times a
GoTo ends with the counterweight down, whichever option you chose.

With an angle of 0° there is no choice on that side of the meridian, and a GoTo there ends with the counterweight down.
If both are 0°, the setting does nothing.

### How it fits with the limits

The picture shows one target's night as a line, from earlier on the left to later on the right. The mount follows the
target from before the meridian, with the counterweight down, and no flip is done.

*Picture `meridian-timeline.svg`, with this numbered list under it. It is drawn with a tracking limit above 0°.*

1. **The east flip angle.** From here on, a GoTo to this target can use either side. Your option decides which.
2. **The meridian.** The target is at its highest. If no flip is done, the counterweight now begins to rise above the
   telescope.
3. **The west flip angle.** From here on, a new GoTo to this target ends with the counterweight down.
4. **The margin.** These are the last minutes before number 5: 10 minutes, unless you change “Keep clear of the meridian
   limit by”. If neither you nor your program has asked for a flip, a notice warns you.
5. **The meridian limit.** What happens here is your choice under “At the meridian limit”. With “Stop tracking” the
   mount stops. With “Park” it goes to a park position. With “Do nothing” it goes on tracking, and the telescope could
   hit the pier.

**What you have to start with.** “Limits On” is ticked and “At the meridian limit” is set to “Stop tracking”, so the
mount stops by itself at the meridian limit. “Meridian tracking limit” is 0°, so numbers 3 and 5 are at the same place,
one hour after the meridian. The margin is then the 10 minutes before that.

**If you observe with the counterweight up.** The mount follows a target until the meridian limit, one hour after the
meridian to start with, and then it stops. You can do a flip before that: press “Flip SoP” (SoP is short for side of
pier) on the “Actions” card. If the mount has already stopped, press “Find home”, which sends the mount to its home
position, then switch “Tracking” on, and send the GoTo again. It ends with the counterweight down, and you can go on. If
you only switch “Tracking” on, the mount stops again. The limits are angles; the mount cannot see the pier. Check once,
in daylight, that the telescope and its cables stay clear of the pier with the counterweight up, as far as the limit.

**A GoTo does not use a side where the mount would soon have to stop.** This works with any option. Example: with the
limits as they are to start with, the mount must stop 60 minutes after the meridian. You send a GoTo to a target that
crossed the meridian 55 minutes ago. With the counterweight up there would be only 5 minutes left, which is less than
the margin of 10. So the GoTo ends with the counterweight down, even with “Keep current side”, and even if it is only a
re-centre.

**How long should the margin be?** Longer than the time your program waits after the meridian plus your longest
exposure. Example: the program waits 5 minutes, and your longest exposure is 5 minutes. A flip can then come 10 minutes
after the meridian, so set “Keep clear of the meridian limit by” to 15. Those 10 minutes must also be less than the time
from the meridian to the meridian limit, which is 60 minutes to start with, or the mount stops before the flip. If no
program flips for you, leave the margin at 10. With 0 there is no margin: a GoTo may use a side where the mount must
soon stop, and the notice “Meridian limit in 9 min — no flip requested” no longer warns you.

**A late flip.** A program, or you with “Flip SoP”, can do a flip between number 2 and number 3: between the meridian
and the west flip angle a flip is not refused. To start with, that is the first hour after the meridian. “Meridian
tracking limit” adds time after that. With 5° there are 20 minutes more, between number 3 and number 5. Raise it only if
the telescope stays clear of the pier that far.

The margin and the extra time for a late flip need “Limits On” ticked and “At the meridian limit” set to “Stop tracking”
or “Park”.

### Troubleshooting

**1. My imaging program says no flip is needed, though the target has crossed the meridian**

- Look at the mount first. If the counterweight is down, all is well for tonight: the mount can follow this target until
  it sets.
- Why: the telescope is already on the side where a flip would take it. With “Shortest move”, or with “Keep current
  side” after a park on that side, the counterweight was up before the meridian and went down as the target crossed.
  With “Normal side”, a re-centre after the meridian has already swung the telescope across.
- If the counterweight is up, a flip is needed after all. Press “Flip SoP” on the “Actions” card before the mount
  reaches the meridian limit.
- What to change for other nights: choose “Normal side, keep for small moves”. If your program flips by sending the same
  GoTo again, choose “Normal side” instead.

**2. The mount flips right after a GoTo**

One flip for each target, soon after it crosses the meridian, is normal. A flip straight after a GoTo, or during it, has
one of three causes:

- **“Keep current side” or “Shortest move”, and a target that had already crossed the meridian.** The GoTo ended with
  the counterweight up. Your program saw that and did a flip at once. What to change: choose “Normal side, keep for
  small moves”, or “Normal side” if your program flips by sending the same GoTo again. The GoTo then ends with the
  counterweight down, and no flip is needed.
- **“Normal side”, and a re-centre just after the meridian.** This option swings the telescope across even for a small
  GoTo. What to change: nothing, if your program flips by sending the same GoTo again. For other programs choose “Normal
  side, keep for small moves”.
- **Any option, and a GoTo in the last minutes before the meridian limit.** The GoTo itself went to the other side,
  because the mount would soon have had to stop. What to change: nothing; this saved your tracking. If it happens often,
  let your program flip sooner after the meridian.

**3. The mount stopped tracking, or parked, near the meridian**

- Why: the mount reached the meridian limit with the counterweight up. It did what is set under “At the meridian limit”,
  to keep the telescope off the pier. Either nobody asked for a flip, or the flip came too late.
- Where to look: on the “Notices” page. First comes a warning such as “Meridian limit in 9 min — no flip requested”. The
  number is the minutes that were left. The mount's session log, on the “Logs” page, has the same warning in a line
  named `FlipOverdue`. The lines named `MeridianHeadroom` in it say how many minutes were left as the limit came nearer.
- What to do now: if the mount is parked, press “Unpark” first. Press “Find home”, wait until the mount is there, switch
  “Tracking” on, and send the GoTo again.
- What to change, first of all: check that you chose the right option for your program. If the program says, on its
  screen or in its own log, that it flipped, but the mount stopped with the counterweight up, see number 5 below: the
  program needs “Normal side”. No limit has to be changed for that.
- What to check next: are flips switched on in your imaging program? Look there for the time it waits after the meridian
  before it flips. That time plus your longest exposure must be shorter than the time from the meridian to the meridian
  limit, one hour to start with. “Keep clear of the meridian limit by” must be longer than the two together. There is an
  example under “How long should the margin be?”. If your program cannot flip, press “Flip SoP” yourself in the hour
  after the meridian.
- Only if all that is right and the time is still too short: raise “Meridian tracking limit”, and only as far as the
  telescope stays clear of the pier.

**4. A flip was refused**

- Why, first reason: the mount had passed the place up to which it accepts a flip. That is the meridian limit. If
  “Limits On” is not ticked, or “At the meridian limit” is set to “Do nothing”, it is “Flip Angle West of meridian”, and
  “Meridian tracking limit” adds no time.
- Why, second reason: the counterweight was already down, and the target was too far from the meridian for the mount to
  have a choice of side. No flip was needed.
- Where to look: in the mount's session log, on the “Logs” page, find the line named `SideOfPierRequest`. A refused flip
  has `Result|Refused` in it, and the reason comes after the word `Why`.
- What to do now, for the first reason: if the mount is parked, press “Unpark” first. Press “Find home”, wait until the
  mount is there, switch “Tracking” on, and send the GoTo again. It ends with the counterweight down.
- What to change: set your program to flip sooner after the meridian. If the telescope stays clear of the pier, you can
  raise “Meridian tracking limit” instead.

**5. My imaging program's flip did nothing**

- What you see: the program says that it has flipped, but the counterweight is still up, and “Pier side” on the mount's
  page has not changed.
- Why: your program flips by sending the same GoTo again. The mount already points there, so “Normal side, keep for
  small moves”, “Keep current side” and “Shortest move” all leave the telescope where it is.
- What to do now: choose “Normal side”, save, and send the GoTo again. Or press “Flip SoP” on the “Actions” card.
- What to change: choose “Normal side”.
- There is also a second way, with any option. Set “Flip Angle West of meridian” to 0°, so that the mount has no choice
  of side after the meridian. Then set “Meridian tracking limit” far enough to cover the time your program waits after
  the meridian plus your longest exposure, and only if the telescope stays clear of the pier that far. Example: the
  program waits 5 minutes, and your longest exposure is 5 minutes. That makes 10 minutes. 1° is 4 minutes, so set 5°,
  which is 20 minutes: longer than the 10, and longer than the margin of 15 that goes with them. With 3° (12 minutes)
  there would be only 2 minutes to spare, and the warning notice would come as soon as the target crossed the meridian.
  With 5° the mount stops 20 minutes after the meridian if no flip comes, and not after one hour.

**6. I want to know why the mount took that side**

- Where to look: in the mount's session log, on the “Logs” page. Find the last line that has both `GotoSideDecision` and
  `Kind|GoTo` in it. Each GoTo writes one such line. (`Kind|Question` marks a line where a program only asked which side
  a GoTo would use.)
- How to read it: the line is a row of names, each followed by its value. After `Side` is the side the telescope was on,
  and after `Chosen` the side it went to: `pierEast` or `pierWest`, as under the first picture. After `Reason` is one of
  the words below.
- `KeepCurrent`, `Normal` or `Shortest`: the option you chose decided.
- `SmallMove`: it was a small move, so the telescope stayed on the side it was on.
- `Guard`: on the other side the mount would have had to stop at the meridian limit within the margin.
- `OutsideLimits`: the target was too far from the meridian for a choice of side.
- `ForcedFlip`: your program, or you with the “Flip SoP” button, asked for a flip.
- `AtPole` or `TargetAtPole`: the telescope, or the target, was at the pole, where the mount has no side to keep.

### Glossary

- **Counterweight down, counterweight up**: whether the weight on the bar hangs lower than the telescope or stands
  higher. Down is the normal way.
- **Flip angle**: how far from the meridian the mount has a choice of side. There is one for the east and one for the
  west.
- **GoTo**: a command that sends the telescope to a target.
- **Hour angle**: how far a target is from the meridian, counted as time. One hour west means that it crossed the
  meridian an hour ago. The notice “The west hour angle limit was passed; the mount was stopped” is about the meridian
  limit.
- **Home position**: the place where “Find home” sends the mount.
- **Margin**: the last minutes before the meridian limit, set with “Keep clear of the meridian limit by”.
- **Meridian**: the line from north to south across the top of the sky, where a target is highest.
- **Meridian flip**: the telescope swings across to the other side of the mount and points at the same target again.
- **Meridian limit**: the place past the meridian where the mount may follow a target no further with the counterweight
  up.
- **Meridian tracking limit**: how far past “Flip Angle West of meridian” the meridian limit is. 0° to start with.
- **Park**: to send the mount to a chosen place of rest and leave it there.
- **Pier**: the post or tripod that the mount stands on.
- **Pier side**: the side of the pier the telescope is on, east or west. The mount's page shows it, and the log calls it
  `pierEast` or `pierWest`.
- **Pole**: the place in the sky that all stars turn around.
- **Pointing state**: another name for pier side, used in the documents of ASCOM, the standard by which programs talk to
  mounts.
- **Re-centre**: a very small GoTo that puts a target back in the middle of the picture.
- **Session log**: the file in which the server writes what a mount was told and what it did. It is shown on the “Logs”
  page.
- **Sync**: telling the mount exactly where it points, after centring a target.
- **Tracking**: the mount turning slowly to follow a target as the sky moves.

## 4. The Setup page tour

*Three cards after `SetupLimits`. A card's key is `Tour`, the step's name, and `Title` or `Body`.*

- `TourSetupGotoSideTitle`: GoTo side near the meridian
- `TourSetupGotoSideBody`: Near its highest point, a target can be reached from either side of the mount. If an imaging
  program does a meridian flip for you, which means that it swings the telescope across to the other side, choose
  “Normal side, keep for small moves”, or “Normal side” if it does so by sending the same GoTo again. If you do not know
  how it does so, choose “Normal side, keep for small moves” and see “How do I know how my program flips?” in the help.
  If no program flips for you, leave “Keep current side”.
- `TourSetupKeepSideMoveTitle`: Keep the side for moves under
- `TourSetupKeepSideMoveBody`: This works with “Normal side, keep for small moves”. A GoTo shorter than this many
  degrees normally does not change the side of the mount the telescope is on, so that a small correction does not swing
  it across. Five degrees is about ten full Moons side by side; leave it if you are not sure.
- `TourSetupTrackingMarginTitle`: Keep clear of the meridian limit by
- `TourSetupTrackingMarginBody`: After a target has passed its highest point, the mount can follow it only for a time if
  the telescope stays on the same side: the end of that time is the meridian limit. A GoTo does not use that side if
  fewer than this many minutes would be left. If an imaging program swings the telescope across for you, set this longer
  than the time the program waits after the highest point plus your longest exposure; otherwise leave it at 10. With 0,
  no notice warns you that the limit is near.

## 5. The tour “How meridian flips work”

- `TourTopicMeridianFlips`: How meridian flips work

*Ten cards, in this order. The first shows the picture `pier-sides.svg`, without the list under it.*

- `TourMeridianTwoWaysTitle`: Two ways to point
- `TourMeridianTwoWaysBody`: The meridian is the line from north to south across the top of the sky, where a target is
  highest. Near it, the telescope can point at the same target from either side of the mount: with the counterweight,
  the weight on the bar, down (number 1 in the picture) or up (number 2 in the picture). In a meridian flip, the
  telescope swings across from one side to the other and points at the same target again.
- `TourMeridianFlipAnglesTitle`: The flip angles
- `TourMeridianFlipAnglesBody`: “Flip Angle East of meridian” and “Flip Angle West of meridian”, on the Limits card, say
  how near the meridian a target must be for the mount to have a choice of side. Fifteen degrees is one hour. Further
  away, a GoTo ends with the counterweight down.
- `TourMeridianGotoSideTitle`: Which side a GoTo uses
- `TourMeridianGotoSideBody`: If an imaging program flips the mount for you, choose “Normal side, keep for small moves”.
  If it flips by sending the same GoTo again, choose “Normal side”. If you do not know how it flips, choose “Normal
  side, keep for small moves” and see “How do I know how my program flips?” in the help. If you observe by eye, or no
  program flips the mount for you, leave “Keep current side”.
- `TourMeridianMarginTitle`: The meridian limit and the margin
- `TourMeridianMarginBody`: With the counterweight up, the mount can follow a target only as far as the meridian limit:
  the west flip angle, and “Meridian tracking limit” added to it. A GoTo does not use that side if fewer minutes would
  be left than “Keep clear of the meridian limit by” says, the margin. If a program flips the mount for you, set the
  margin longer than the time the program waits after the meridian plus your longest exposure; otherwise leave it at 10.
- `TourMeridianActionTitle`: What happens at the meridian limit
- `TourMeridianActionBody`: If no flip is done in time, the mount reaches the meridian limit, and “At the meridian
  limit” says what it does then. “Stop tracking” is set to start with, and “Park” sends it to a place of rest. With “Do
  nothing” it goes on tracking, and the telescope could hit the pier, the post or tripod under the mount.
- `TourMeridianDialTitle`: The flip angles dial
- `TourMeridianDialBody`: This dial is on the Gauges card of the mount's page. The needle shows how far the mount points
  from the meridian, and the shaded part is where it has a choice of side. The time in the middle is how long the mount
  can go on tracking before the meridian limit, and the words below it say what the mount does there.
- `TourMeridianHeadroomTitle`: How far to the nearest limit
- `TourMeridianHeadroomBody`: This dial, also on the Gauges card, shows how many degrees the mount is from its nearest
  limit, and which limit that is: the horizon, for example, or a flip angle. Green is more than 15 degrees, amber is 5
  to 15, and red is less than 5.
- `TourMeridianFlipButtonTitle`: Flip the mount yourself
- `TourMeridianFlipButtonBody`: “Flip SoP”, short for side of pier, asks you first, then swings the telescope across to
  the other side and points it at the same place again. A thumbs up means that the mount can be flipped now. A big tick
  means that a flip is under way.
- `TourMeridianNoticeTitle`: If the meridian limit is reached
- `TourMeridianNoticeBody`: This is an example of the notice you get when the mount has reached the meridian limit and
  was stopped. The notice calls it the “west hour angle limit”; it is the same limit. If nobody has asked for a
  flip, an earlier warning tells you how many minutes are left.
- `TourMeridianMoreTitle`: Where to read more
- `TourMeridianMoreBody`: The help has a section named “GoTo side near the meridian”. It begins with “Which should I
  choose?”, and it says how to find out how your program flips and what to do when a flip does not go as you expect. If
  you do not understand the setting, or no imaging program flips the mount for you, leave it on “Keep current side”. If
  your program flips but you do not know how, choose “Normal side, keep for small moves”.
