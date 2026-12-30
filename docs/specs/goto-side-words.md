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
  tracking limit”. A GoTo does not use that side if fewer than this many minutes would be left, and a notice warns you
  when fewer are left and no meridian flip (the telescope swinging across to the other side) has been asked for. If a
  program flips for you, set this longer than its wait after the meridian plus your longest exposure; otherwise 10 is
  enough. The wait, the exposure and this number together must be less than the time from the meridian to the meridian
  limit (one hour with 15° and 0°). Example: wait 5, exposure 5, set 15; together 25 minutes. With 0, a GoTo may use
  that side however little time is left, and no notice warns you.
- `FieldHelpMore`: More in the help

*Four notes of fields that are on the card today, whole. The first two gain the choice of side. All four now say which
limit they mean. The wizard shows the first three too.*

- `TipHourAngleEast`: The meridian is the line from north to south across the top of the sky, where a target is highest.
  Up to this many degrees before a target reaches it, a GoTo may use either side of the mount; earlier than that, a GoTo
  ends with the counterweight, the weight on the bar, down. 15° is one hour. A German mount moved by hand with the
  counterweight up also stops at this angle. A notice calls this the “east hour angle limit”.
- `TipHourAngleWest`: The meridian is the line from north to south across the top of the sky, where a target is highest.
  Up to this many degrees after a target has crossed it, a GoTo may use either side of the mount; later than that, a
  GoTo ends with the counterweight, the weight on the bar, down. 15° is one hour. With the counterweight up, a German
  mount can follow a target to this angle plus “Meridian tracking limit”: that is its meridian limit. A notice calls it
  the “west hour angle limit”.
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

*The sentence for the marked answer, under the buttons. With another option set on the Setup page neither answer is
marked, and there is no sentence. While both flip angles are 0, `GotoSideAppliesNowhere` stands there as well.*

- `WizardMeridianFlipsYesAbout`: Sets “Normal side, keep for small moves”: a GoTo of {0}° or more ends with the
  counterweight (the weight on the bar) down, and a shorter one normally does not change the side the telescope is on.
  If your program flips by sending the same GoTo again, choose “Normal side” on the Setup page instead. If you do not
  know how it flips, keep this answer and see “How do I know how my program flips?” in the help.

  *{0} is the mount's own number in “Keep the side for moves under (°)”, written as the Setup page writes it.*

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

*`<section id="goto-side">` in `HelpEn.razor`, after Limits. This is the section as it was built, checked against the
code on 2026-12-30. `code` stands for a word of the log or a notice as the server writes it. Under “What each option
does” the `####` headings are the names of the options whole, as the page has them. Where a number is a setting that can
be changed, the text says that it is so “to start with”.*

*Left out on purpose: in troubleshooting 5, a second way for a program that sends the same GoTo again. It would change
two safety limits, and that cannot be said both shortly and safely. “Normal side” is the answer there.*

Heading: **GoTo side near the meridian**

*A note, `<p class="note">`:*

**What changed.** This setting is new. As it is installed, a GoTo chooses its side as in earlier versions. “How it fits
with the limits”, below, tells what else is new.

### Which should I choose?

This setting is for a German equatorial mount, the kind with a weight on a bar. The **meridian** is the line from north
to south across the top of the sky, and a target is highest when it crosses that line. Near the meridian, such a mount
can point at a target with the telescope on either side of the **pier**, the post or tripod that the mount stands on.
The setting says which side a **GoTo** uses, the command that sends the telescope to a target. To find it, choose the
mount in the menu, open its “Setup” page and look on the “Limits” card. Save the page after you have chosen.

Many imaging programs do a **meridian flip**, or flip: soon after the target has crossed the meridian, the telescope
swings across to the other side of the pier and points at the same target again.

“Normal side” in the names below means the side on which the weight on the bar, the **counterweight**, ends down: lower
than the telescope. Find the line that is most like you:

- **I take pictures, and my program flips the mount for me (NINA and programs like it).** Choose “Normal side, keep for
  small moves”.
- **My program flips by sending the same GoTo again after the meridian.** Choose “Normal side”.
- **A program does flip the mount for me, but I cannot say in which of these two ways.** Choose “Normal side, keep for
  small moves”, and watch the first flip. “How do I know how my program flips?”, below, says what to look for.
- **I take pictures, and nothing flips the mount for me.** Leave it on “Keep current side”. No option flips the mount
  while it follows a target, but you can do it: “How to flip the mount yourself”, below, says when and how.
- **I observe by eye, or send GoTos by hand from a planetarium program.** Leave it on “Keep current side”. “Shortest
  move” gets to some targets sooner; try it only if no program flips the mount for you.
- **I do both: I observe by eye, and on other nights a program flips the mount for me.** Choose “Normal side, keep for
  small moves”. By eye, near the meridian, the telescope may swing across a little more often.
- **None of these, or I do not understand them.** Leave it on “Keep current side”. “What if I choose wrong?”, just
  below, says what must be so for that to be safe.

#### What if I choose wrong?

You may get a flip you did not expect, or none, and lose imaging time. Whether the telescope can hit the pier depends on
the “Limits” card, not on this setting. The danger is there under every option: when a mount follows a target past the
meridian and nothing flips it, the counterweight normally ends up higher than the telescope, and the telescope comes
closer and closer to the pier. With “Keep current side” and “Shortest move”, a GoTo can also end that way at once.

- **Safe, once you have checked your telescope:** “Limits On” is ticked, and “At the meridian limit” is “Stop tracking”
  or “Park”. To start with it is ticked, with “Stop tracking”. The mount then stops at the **meridian limit**, or goes
  to the park position chosen there, its place of rest. The limit is 15° past the meridian to start with. The sky turns
  that far in one hour.
- **Not safe:** “Limits On” is not ticked, or “At the meridian limit” is “Do nothing”. Nothing stops the mount as it
  follows a target, and the telescope can hit the pier.

*A warning, `<p class="warning">`:*

The limits are only angles: the mount cannot see the pier. Check once that your telescope stays clear of it as far as
the meridian limit. “Does my telescope clear the pier?”, below, says how.

If you are ever in doubt, press the red “Stop” on the “Actions” card of the mount’s page, and “Stop” again when it asks.
That stops everything. “How to stop the mount”, below, says more.

If you take pictures, switch on the pop-up or the phone alert that warns you before the limit. “The warning”, below,
says how.

If something has gone wrong already, see “If the mount has stopped or parked at the limit” or “Troubleshooting”, below.

### How to stop the mount

Choose the mount in the menu. The buttons are on the “Main” tab of its page. The hand control is the card of arrows on
that tab, with “Abort” in the middle, and not the handset that came with the mount. That “Abort” is red too, like the
“Stop” on the “Actions” card, but only this “Stop” ends tracking as well.

- **In doubt, or in a hurry:** press the red “Stop” on the “Actions” card, and “Stop” again when it asks. This stops
  every movement, tracking too. **Tracking** is the slow turning with which the mount follows a target.
- **The telescope is swinging fast:** “Abort” stops the swing at once and does not ask. A mount that was tracking goes
  on tracking. Near the pier, switch “Tracking” off as well, on the “Actions” card.
- **The telescope is only following a target, slowly:** switch “Tracking” off. That does not stop a fast swing.
- **You are moving it with the hand control’s arrows:** let go of the button. If “One click” is ticked there, press the
  arrow again.
- **You are using the hand control on a phone:** “Stop” there stops every movement at once, but a mount that was
  tracking goes on tracking. Then press “Stop and tracking off” as well, which the phone offers.

### Does my telescope clear the pier?

Check this once, standing beside the mount. Never point the telescope near the Sun, and leave the covers on the
telescope, the finder and the camera: soon after sunset is a good time. On the “Limits” card, “Limits On” must be
ticked: the mount then stops by itself in step 2, whatever “At the meridian limit” is set to. Use the arrows of the hand
control, with “One click” unticked: the mount moves only while you hold one. If anything comes close to the pier, let
go.

1. Press “Find home” on the “Actions” card, and wait; “Abort” stops this move. The counterweight then hangs down. Choose
   a slow “Rate” on the hand control.
2. Hold ◀. The counterweight rises, passes level and goes a little higher. Then the mount stops, though you still hold
   the arrow, and a notice says that a limit was passed. That is meant to happen. As the limits are to start with, the
   bar then slopes up by 15°: half the step from one hour to the next on a clock face. If it goes clearly higher, let
   go: see that “Limits On” is ticked and saved, and begin again.
3. Hold ▲. The telescope leaves the pole and swings towards the horizon. Let go when it points as low as you ever use
   it. Then hold ▼: it swings back, past the pole and down on the other side. Let go there in the same way. If the
   telescope has come close to the pier, first swing it back with the other of these two arrows, and only then press
   “Find home”. As installed, nothing stops these two arrows but you. Watch both ends of the telescope, the camera and
   the cables.
4. Press “Find home” again, and repeat steps 2 and 3 with ▶ in place of ◀.

**What this check does not show:** it shows only where the arrows stop. When the mount follows a target, it stops at
that place only if “Limits On” is ticked, “At the meridian limit” is “Stop tracking” or “Park”, and “Meridian tracking
limit” is 0°, as it is to start with. If that limit is more than 0°, the mount goes on that much further: do the further
check below too. With “Do nothing” it does not stop at all, however well the check went.

If something does not clear, make “Flip Angle East of meridian” and “Flip Angle West of meridian”, on the “Limits” card,
smaller. Save, and do the check again.

**Before you raise “Meridian tracking limit”, or if it is more than 0° already,** check further. It is on the same card,
and an import from GSServer can have set it. It lets the mount follow a target past the flip angle, where the arrows do
not go. Example: the flip angle is 15° and you want, or have, a tracking limit of 5°.

1. Add the two: set “Flip Angle West of meridian” to 20°, and save.
2. Do the four steps above. One of the two arrows now goes on to 20°.
3. Set “Flip Angle West of meridian” back to 15°, and save. If you forget this, the mount will follow a target to 25°,
   which is 20 minutes further than anything you have checked.
4. If everything stayed clear, set “Meridian tracking limit” to 5°, or leave it if it is so already. If anything touched
   the pier or came too close, set it to 0°. Save.

### How do I know how my program flips?

There are two kinds of program. One kind tells the mount to change side. The other kind sends the GoTo to the same
target again, and expects the mount to change side by itself. To find out which you have, watch one flip.

Before you begin, tick “Limits On”, set “At the meridian limit” to “Stop tracking” or “Park”, and save. The test needs
both. If you have not yet checked that the telescope clears the pier, stay beside the mount during the whole test.

1. Choose “Normal side, keep for small moves”, and save. Then let your program go to a target in the eastern half of the
   sky, well away from where the telescope points now. The mount’s page should show “Pier side: West”: the counterweight
   is down. If it shows “East”, the target has crossed the meridian already, or it was too near to where the telescope
   pointed. Choose another one, further east.
2. Look at “LHA” in the coordinates bar, at the top of the same page. It is the time to the meridian: -00:30:00 means
   that the target crosses in 30 minutes. A target with less than an hour to go saves you waiting.
3. When the minus sign goes, the target is crossing. Watch the mount from now on. Just after the meridian the bar is
   almost level, so go by “Pier side” and not by the weight. Look also at the “Flip angles” dial, on the “Gauges” card
   of the “Main” tab. Whatever its name, it shows how much time is left before the mount must stop.

You will see one of these three things:

- **The telescope swings across while the dial still shows more than 0:10:00, and the page shows “Pier side: East”.**
  The flip was made: your program tells the mount to change side. Leave the setting as it is. A swing in the last ten
  minutes proves nothing, because so near the limit any GoTo changes the side. Let your program flip sooner, and watch
  again.
- **The program says that it has flipped, but the telescope is where it was and the page still shows “Pier side:
  West”.** The flip was not made: your program sends the GoTo again. Choose “Normal side”, save, and let your program go
  to the same target once more. The telescope then swings across.
- **The dial is down to 0:10:00, and your program has said nothing about a flip.** Do not wait longer. If the page still
  shows “Pier side: West”, flip the mount yourself, as the next part says. Then check that flips are switched on in your
  program. If they were on already, your program may send the GoTo again without telling you: choose “Normal side” for
  the next night, and watch again.

The ten minutes are those of “Keep clear of the meridian limit by”, on the “Limits” card. If you have changed them, use
your own number.

### How to flip the mount yourself

Wait until the target has crossed the meridian: “LHA”, in the coordinates bar at the top of the mount’s page, has no
minus sign any more. Then look at “Pier side” on the same page. If it shows “Pier side: East”, the counterweight is down
already: do not flip, for the mount can follow the target until it sets. If it shows “Pier side: West”, press “Flip SoP”
(short for side of pier) on the “Actions” card, before the mount reaches the meridian limit, and answer “Flip”. The
telescope swings across. Press “Flip SoP” only once: a second flip takes the telescope back.

Watch the telescope while it swings. If it comes near the pier, press “Abort” and then switch “Tracking” off, or press
the red “Stop” on the “Actions” card and confirm. To go on after that, press “Find home” and watch again. When the mount
is home, switch “Tracking” on and send the GoTo to the target again: it ends with the counterweight down.

If the flip is refused, see “A flip was refused” under “Troubleshooting”.

### The two ways to point

The picture shows one German mount twice, seen from the north, so east is on the left. Both times it points at the same
target, a little west of the meridian. The dashed lines show where the telescope looks. A star is so far away that both
telescopes point the same way, and so the star is drawn in a different place beside each mount.

*Picture `pier-sides.svg`, with this numbered list under it. Its text alternative: Two drawings of one mount pointing at
the same star. In the first the telescope is on the east side, above the counterweight. In the second the telescope is
on the west side, below the counterweight and closer to the pier.*

1. **Counterweight down, the normal way.** The telescope is on the east side and looks west. From here the mount can
   follow the target until it sets. The mount’s page shows “Pier side: East”, and the log calls it `pierEast`.
2. **Counterweight up.** The telescope is on the west side and points at the same target. From here the mount can follow
   the target only as far as the meridian limit, because the telescope comes closer and closer to the pier. The mount’s
   page shows “Pier side: West”, and the log calls it `pierWest`.

“Pier side” says on which side of the pier the telescope is, not where it looks. Which side is the normal one depends on
the target, north and south of the equator alike:

- The target has **not yet reached** the meridian: “Pier side: West” is counterweight down.
- The target has **crossed** the meridian: “Pier side: East” is counterweight down.

As the mount follows a target across the meridian, the telescope stays on its side and “Pier side” stays the same. But
the mount goes on turning, and near the meridian the counterweight passes level:

- **Counterweight down before the meridian**, the usual case: it goes up as the target crosses. The mount can go on only
  as far as the meridian limit. That is why imaging programs flip soon after the meridian.
- **Counterweight up before the meridian**: it goes down as the target crosses. The mount can then follow the target
  until it sets. An imaging program finds nothing to flip, and all is well.

### What each option does

The example is the same for each option. The mount is at a park position, the place where it rests between nights.
Thirty minutes before a target reaches the meridian, an imaging program sends the first GoTo. Just after the meridian it
sends a very small GoTo, to put the target back in the middle of the picture: a re-centre.

#### Normal side, keep for small moves

- What it does: a GoTo ends with the counterweight down, unless the target is close to where the telescope points
  already. Then the telescope stays on the side it is on. “Keep the side for moves under” says how close: 5° to start
  with, about ten full Moons side by side.
- What you will notice: a GoTo to a new target ends with the counterweight down. A re-centre does not swing the
  telescope across, unless the mount would soon have to stop at the meridian limit.
- When to pick it: a program flips the mount for you, and does not do so by sending the same GoTo again, or you do not
  know how it does so.
- Example: the first GoTo ends with the counterweight down. The re-centre does not change the side. Then the program
  does its flip, once.

#### Normal side

- What it does: a GoTo ends with the counterweight down, even a small one. There is one rare exception, under “How it
  fits with the limits”.
- What you will notice: the first GoTo after the target has crossed the meridian swings the telescope across.
- When to pick it: your program flips by sending the same GoTo again.
- Example: the first GoTo ends with the counterweight down. The re-centre just after the meridian swings the telescope
  across, perhaps before your program expects it. The program then has nothing left to flip.

#### Keep current side (default)

- What it does: the telescope stays on the side of the mount it is on where it can.
- What you will notice: the telescope swings across less often, but a GoTo can end with the counterweight up.
- When to pick it: you observe by eye, no program flips the mount for you, or you do not know whether one does.
- Example: the first GoTo leaves the telescope on the side it was parked on, so the counterweight can be down or up. If
  it is down, the program does its flip after the meridian as usual. If it is up, it goes down as the target crosses,
  and the program finds nothing to flip. From the park position “Default”, which points at the pole, the first GoTo ends
  with the counterweight down.
- If the first GoTo is to a target that has already crossed the meridian, it can end with the counterweight up. An
  imaging program may then flip at once.

#### Shortest move

- What it does: the mount takes the shorter way to the target.
- What you will notice: some GoTos are quicker, but a GoTo can end with the counterweight up.
- When to pick it: you observe by eye, you want the quickest GoTo, and no program flips the mount for you.
- Example: from some park positions the first GoTo ends with the counterweight up. It goes down as the target crosses,
  and the program finds nothing to flip.

**See it before the mount moves.** When you type a target in the “GoTo” dialog on the “Actions” card, a line above its
buttons says how that GoTo will end and why, for example “Will end with the counterweight down (pierWest) — keeps the
current side”. If the telescope will swing across, the line also says “the mount will turn over (a meridian flip)”.
Nothing moves until you press “Slew”.

A sync does not change the side, whichever option you choose. A sync tells the mount exactly where it points, after a
target has been centred.

### Flip angles in time

The sky turns 15° in one hour, so an angle from the meridian is also a time: 15° is one hour, 10° is 40 minutes, 5° is
20 minutes and 1° is 4 minutes.

- “Flip Angle East of meridian”: how long before a target reaches the meridian the mount begins to have a choice of
  side.
- “Flip Angle West of meridian”: how long after the meridian the mount still has a choice of side.

Both are 15° to start with. The mount then has a choice from one hour before the target crosses the meridian until one
hour after, and only in those two hours does this setting matter. In the last minutes before the meridian limit, 10 to
start with, a GoTo ends with the counterweight down under every option. At other times a GoTo ends with the
counterweight down, whichever option you chose. (A target near the pole that never sets has a second such time, around
its lowest place in the sky.)

With an angle of 0° there is no choice on that side of the meridian, and a GoTo there ends with the counterweight down.
With both at 0° the setting “GoTo side near the meridian” does nothing.

### How it fits with the limits

The picture shows one target’s night, from earlier on the left to later on the right. The dotted curve is the target’s
path. The mount follows it from before the meridian, with the counterweight down, and no flip is done. The picture is
not to scale, and it is drawn for a mount with “Meridian tracking limit” raised, so that numbers 3 and 5 are apart. To
start with, that limit is 0° and they are at the same place, one hour after the meridian.

*Picture `meridian-timeline.svg`, with this numbered list under it. Its text alternative: A line in time with five
numbers. A dotted curve shows the target climb, stand highest at number 2 and sink again. The time between numbers 1 and
3 is shaded. Number 4 is a short striped time that ends at number 5, where the line stops.*

1. **The east flip angle.** The shaded band from here to number 3 is the time in which a GoTo to this target can use
   either side, and your option decides which. The exception is the margin, number 4: there a GoTo ends with the
   counterweight down under every option. To start with, 3 and 5 are at the same place, so the margin is the end of the
   band.
2. **The meridian.** The target is at its highest, and the bar is level. From now on the counterweight is higher than
   the telescope. This is the time for a flip: from here to number 5.
3. **The west flip angle.** From here on, a new GoTo to this target ends with the counterweight down. The time from here
   to number 5, striped part included, is what “Meridian tracking limit” adds: the mount goes on following the target,
   and still accepts a flip.
4. **The margin.** The striped part is the last minutes before number 5: 10 minutes to start with. You set them in “Keep
   clear of the meridian limit by”, on the “Limits” card. If the counterweight is up with fewer minutes left than that,
   a notice warns you that no flip has come, and a GoTo does not end on that side.
5. **The meridian limit.** “At the meridian limit” says what happens here. With “Stop tracking” the mount stops. With
   “Park” it goes to a park position. With “Do nothing” it goes on tracking, and the telescope could hit the pier.

**The warning.** It reads, for example, `Meridian limit in 10 min — no flip requested`. It keeps the minutes it began
with, so look at the time beside it. You find it on the “Notices” page, in the menu. It pops up on the mount’s pages
only if you tick both of these: “Warning” on the “Notices” card of the “Setup” page, and “Show warnings as pop-up
messages” on the “Settings” page, in the menu. A phone alert needs neither: with phone alerts set up, the warning goes
to your phone, in the group “Limit hit”. See [Notices](#notices) and [Phone alerts](#phone).

**A GoTo avoids a side where the mount would soon have to stop.** This works with every option. Example: the mount must
stop 60 minutes after the meridian, and you send a GoTo to a target that crossed it 55 minutes ago. With the
counterweight up there would be only 5 minutes left, less than the margin of 10. So the GoTo ends with the counterweight
down, even with “Keep current side”, and even if it is only a re-centre.

The rare exception for “Normal side, keep for small moves” and “Normal side” comes from the same rule. If the meridian
limit is so close to the meridian that there is less time between them than the margin, a GoTo to a target just before
the meridian can end with the counterweight up. That does no harm: the counterweight goes down as the target crosses,
and no flip is needed.

**How long should the margin be?** A GoTo may end with the counterweight up when only a little more than the margin is
left before the limit. Your program must then still make its flip, and that can take as long as its wait after the
meridian plus one exposure. So make the margin longer than that wait plus your longest exposure. If no program flips the
mount for you, 10 is enough; if you flip it yourself, a longer margin warns you earlier.

Example: the program waits 5 minutes and the longest exposure is 5 minutes, so a flip can come 10 minutes after the
meridian. Set 15. Then add up the wait, the exposure and the margin: 5 + 5 + 15 = 25 minutes. The sum must be less than
the time from the meridian to the meridian limit, which is 60 minutes to start with. If it is not, the warning can come
before your program has had time to flip. Here the warning would come 45 minutes after the meridian, long after the
flip.

With 0 there is no margin: a GoTo may use a side where the mount must soon stop, and no notice warns you.

**More time for a late flip.** To start with, a flip is accepted until one hour after the meridian. “Meridian tracking
limit”, on the “Limits” card, adds time to that: with 5° there are 20 minutes more, from number 3 to number 5. Raise it
only if the telescope stays clear of the pier that far; “Does my telescope clear the pier?”, above, says how to check
it.

The margin, the warning and the extra time for a late flip work only while “Limits On” is ticked and “At the meridian
limit” is “Stop tracking” or “Park”.

### If the mount has stopped or parked at the limit

**It has stopped.** Press “Find home” on the “Actions” card. The counterweight is up and the telescope may be near the
pier, so watch it. The mount turns back, away from the limit, and the counterweight comes down; “Abort” on the hand
control stops it. When the mount is home, switch “Tracking” on, and send the GoTo again. It ends with the counterweight
down, and you can go on. If you only switch “Tracking” on, the mount stops again.

**It has parked.** Press “Unpark”, see that “Tracking” is on, and send the GoTo again. Watch the telescope as it moves.
It ends with the counterweight down. “Unpark” switches tracking on by itself, unless you have unticked “Track after
unpark” on the “Setup” page.

### Try it on the Simulator

You can see what each option does at your desk, before a night out. You need a mount that is set up as a German
equatorial mount with “Simulator” as its driver, connected and not parked. [Getting started](#start) says how to set one
up. A real mount does not have the button used here.

1. On the “Setup” page, choose an option, and save.
2. On the mount’s page, press “Meridian test”, the last button on the “Actions” card.
3. Leave the two choices as they are: “Start at a park on the west side of the pier, counterweight almost level” and
   “Target 10 minutes east”. “Park” here means a place to start from; the mount is not parked. Press “Set up the test”.
4. The mount jumps to that place, tracking is switched on, and the “GoTo” dialog opens with a target filled in. The
   mount does not swing yet. Read the line above the buttons: it says how the GoTo will end.
5. Press “Slew”, which starts the GoTo, within a minute or so, while the target is still well east of the meridian: the
   results below are for that. When the mount stops, look at “Pier side”, and at the 3D model, the moving picture of the
   mount on the “Main” tab.
6. Do steps 2 to 5 again with “Start at a park on the east side of the pier, counterweight almost level”. For each other
   option, go back to step 1.

The two places are chosen so that the options give different results. The target is still east of the meridian, so “Pier
side: West” is counterweight down and “Pier side: East” is counterweight up. With both flip angles at 15° you should see
this:

- Start on the west side: “Shortest move” takes the telescope across and ends at “Pier side: East”, counterweight up.
  The other three options end at “Pier side: West”, counterweight down.
- Start on the east side: “Keep current side” ends at “Pier side: East”, counterweight up. The other three options take
  the telescope across and end at “Pier side: West”, counterweight down.

“Target 2 minutes east: it crosses while you watch” is for the change at the meridian. The mount goes on tracking, and
the telescope stays on its side. A counterweight that was down passes level and goes up; one that was up goes down. If
the start on the east side is refused, it is below the “Lowest altitude” you have set on the “Limits” card: use the west
side. “Find home” takes the mount away from the test place when you have finished.

### Troubleshooting

#### 1. My imaging program says no flip is needed, though the target has crossed the meridian

- Look at “Pier side” on the mount’s page first. If it is East, the counterweight is down and all is well for tonight:
  the mount can follow this target until it sets.
- Why: the telescope is already on the side where a flip would take it. “Shortest move” can put it there. “Keep current
  side” leaves it there if it was there before, at its park position or on an earlier target. With “Normal side”, a
  re-centre after the meridian has already swung it across.
- If “Pier side” is West, a flip is needed after all. “How to flip the mount yourself”, above, says how.
- What to change for other nights: choose “Normal side, keep for small moves”, or “Normal side” if your program flips by
  sending the same GoTo again.

#### 2. The mount flips right after a GoTo

One flip for each target, soon after it crosses the meridian, is normal. A flip straight after a GoTo, or during it, has
one of three causes:

- **“Keep current side” or “Shortest move”, and a target that had already crossed the meridian.** The GoTo ended with
  the counterweight up, and your program flipped at once. What to change: choose “Normal side, keep for small moves”, or
  “Normal side” if your program flips by sending the same GoTo again.
- **“Normal side”, and a re-centre just after the meridian.** This option swings the telescope across even for a small
  GoTo. What to change: nothing, if your program flips by sending the same GoTo again. For other programs choose “Normal
  side, keep for small moves”.
- **Any option, and a GoTo in the last minutes before the meridian limit.** The GoTo itself went to the other side,
  because the mount would soon have had to stop. What to change: nothing. If it happens often, let your program flip
  sooner after the meridian.

#### 3. The mount stopped tracking, or parked, near the meridian

- What you see: on the “Notices” page, a notice such as `The west hour angle limit was passed; the mount was stopped` or
  `The west hour angle limit was reached; parking at Default`. “West hour angle limit” is the notices’ name for the
  meridian limit, and “Default” is the park position that is built in.
- Why: the mount reached the meridian limit with the counterweight up. Either nobody asked for a flip, or the flip came
  too late.
- What to do now: see “If the mount has stopped or parked at the limit”, above.
- What to change, first of all: check that you chose the right option for your program. If the program says that it
  flipped, but the mount stopped with the counterweight up, see number 5 below. No limit has to be changed for that.
- What to check next: are flips switched on in your program? How long does it wait after the meridian? “How long should
  the margin be?”, above, has an example.
- Only if all that is right and the time is still too short: raise “Meridian tracking limit”, and only as far as the
  telescope stays clear of the pier.
- In the log: the mount’s session log, on the “Logs” page in the menu, has a line named `FlipOverdue` from the time of
  the warning. The lines named `MeridianHeadroom` say how many minutes were left as the limit came nearer.

#### 4. A flip was refused

- What you see: a message such as `SideOfPier: East is outside the west hour angle limit`.
- First reason: the flip came too late. The mount accepts one up to the meridian limit, or only up to “Flip Angle West
  of meridian” if “Limits On” is not ticked or “At the meridian limit” is “Do nothing”. What to do now: if the mount is
  still tracking, send the GoTo to the target again; it ends with the counterweight down. If the mount has stopped or
  parked, see “If the mount has stopped or parked at the limit”, above. What to change: set your program to flip sooner
  after the meridian.
- Second reason: the counterweight was already down, and the target was too far from the meridian for the mount to have
  a choice of side. No flip was needed.
- Third reason: the mount was parked. Press “Unpark” first.
- In the log: find the line named `SideOfPierRequest` in the mount’s session log, on the “Logs” page. A refused flip has
  `Result|Refused` in it, and the reason comes after the word `Why`.

#### 5. My imaging program’s flip did nothing

- What you see: the program says that it has flipped, but the telescope is where it was, and “Pier side” on the mount’s
  page has not changed.
- Why: your program flips by sending the same GoTo again. The mount already points there, so every option but “Normal
  side” normally leaves the telescope where it is.
- What to do now, and to change: choose “Normal side”, save, and send the GoTo again.

#### 6. I want to know why the mount took that side

- Where to look: in the mount’s session log, on the “Logs” page, find the last line that has both `GotoSideDecision` and
  `Kind|GoTo` in it. Each GoTo that sets out writes one. (`Kind|Question` marks a line where a program only asked which
  side a GoTo would use.)
- How to read it: the line is a row of names, each followed by its value. After `Side` is the side the telescope was on,
  and after `Chosen` the side it went to: `pierEast` or `pierWest`, as under the first picture. After `Reason` is one of
  the words below.
- `KeepCurrent`, `Normal` or `Shortest`: the option you chose decided.
- `SmallMove`: it was a small move, so the telescope stayed on the side it was on.
- `Guard`: on the other side the mount would soon have had to stop at the meridian limit.
- `OutsideLimits`: the target was too far from the meridian for a choice of side.
- `AtPole` or `TargetAtPole`: the telescope, or the target, was at the pole, where the mount has no side to keep.
- `ForcedFlip`, in a line with `Kind|Flip`: your program, or you with “Flip SoP”, asked for a flip.

### Glossary

- **Counterweight down, counterweight up**: Whether the weight on the bar hangs lower than the telescope or stands
  higher. Down is the normal way.
- **Flip angle**: How far from the meridian the mount has a choice of side. There is one for the east and one for the
  west.
- **GoTo**: A command that sends the telescope to a target.
- **Home position**: The place where “Find home” sends the mount.
- **Hour angle**: How far a target is from the meridian, counted as time. The coordinates bar shows it as “LHA”, with a
  minus sign before the meridian. One hour west means that it crossed the meridian an hour ago. The notices call the
  meridian limit the “west hour angle limit”.
- **Margin**: The last minutes before the meridian limit, kept free for a flip. You set them in “Keep clear of the
  meridian limit by”.
- **Meridian**: The line from north to south across the top of the sky, where a target is highest.
- **Meridian flip**: The telescope swings across to the other side of the pier and points at the same target again.
- **Meridian limit**: How far past the meridian the mount may follow a target with the counterweight up. It is “Flip
  Angle West of meridian” and “Meridian tracking limit” added together: 15° and 0° to start with, which is one hour. The
  mount stops or parks there; with “Do nothing” it goes on.
- **Meridian tracking limit**: How far past “Flip Angle West of meridian” the meridian limit is. 0° to start with.
- **Park**: “Park” sends the mount to its place of rest, the park position, and leaves it there. “Unpark” makes it ready
  again.
- **Pier**: The post or tripod that the mount stands on.
- **Pier side**: The side of the pier the telescope is on, east or west. The mount’s page shows it, and the log calls it
  `pierEast` or `pierWest`.
- **Pole**: The place in the sky that all stars turn around.
- **Re-centre**: A very small GoTo that puts a target back in the middle of the picture.
- **Session log**: The file in which the server writes what a mount was told and what it did. The “Logs” page shows it.
- **Slew**: The fast move of the telescope to a new place, as in a GoTo. The “Slew” button in the “GoTo” dialog starts
  it.
- **Sync**: Telling the mount exactly where it points, after centring a target.
- **Tracking**: The mount turning slowly to follow a target as the sky moves.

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
  than the time the program waits after the highest point plus your longest exposure; otherwise leave it at 10. The
  wait, the exposure and this number together must be less than the time from the highest point to the limit, one hour
  to start with. With 0, no notice warns you that the limit is near, and a GoTo may use that side however little time is
  left.

## 5. The tour “How meridian flips work”

- `TourTopicMeridianFlips`: How meridian flips work

*Ten cards, in this order. The first shows the picture `pier-sides.svg`, without the list under it.*

- `TourMeridianTwoWaysPicture`, the picture told in words for a screen reader, as in the help: Two drawings of one mount
  pointing at the same star. In the first the telescope is on the east side, above the counterweight. In the second the
  telescope is on the west side, below the counterweight and closer to the pier.

- `TourMeridianTwoWaysTitle`: Two ways to point
- `TourMeridianTwoWaysBody`: This tour is about a German equatorial mount, the kind with a weight on a bar; other
  mounts do no meridian flip. The meridian is the line from north to south across the top of the sky, where a target
  is highest. Near it, the telescope can point at the same target from either side of the mount: with the
  counterweight, the weight on the bar, down (number 1 in the picture) or up (number 2 in the picture). In a meridian
  flip, the telescope swings across from one side to the other and points at the same target again.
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
  The wait, the exposure and the margin together must be less than the time from the meridian to the limit, one hour
  to start with.
- `TourMeridianActionTitle`: What happens at the meridian limit
- `TourMeridianActionBody`: If no flip is done in time, the mount reaches the meridian limit, and, while “Limits On”
  is ticked, “At the meridian limit” says what it does then. “Stop tracking” is set to start with, and “Park” sends it
  to a place of rest. With “Do nothing”, or with “Limits On” not ticked, it goes on tracking, and the telescope could
  hit the pier, the post or tripod under the mount.
- `TourMeridianDialTitle`: The flip angles dial
- `TourMeridianDialBody`: This dial is on the Gauges card of the mount's page. The needle shows how far the mount points
  from the meridian, and the shaded part is where it has a choice of side. The time in the middle is how long the mount
  can go on tracking before the meridian limit, and the words below it say what the mount does there.
- `TourMeridianHeadroomTitle`: How far to the nearest limit
- `TourMeridianHeadroomBody`: This dial, on the Gauges card, shows how many degrees the mount is from its nearest
  limit, and which limit that is: the horizon, for example, or a flip angle. Green is more than 15 degrees, amber is 5
  to 15, and red is less than 5.
- `TourMeridianFlipButtonTitle`: Flip the mount yourself
- `TourMeridianFlipButtonBody`: “Flip SoP”, short for side of pier, asks you first, then swings the telescope across
  to the other side and points it at the same place again. Wait until the target has passed its highest point, then
  look at “Pier side”: “Pier side: East” means that the counterweight is down already, and then do not flip. A thumbs
  up means only that the mount can be flipped now. A big tick means that a flip is under way.
- `TourMeridianNoticeTitle`: If the meridian limit is reached
- `TourMeridianNoticeBody`: This is an example of the notice you get when the mount has reached the meridian limit and
  was stopped. The notice calls it the “west hour angle limit”; it is the same limit. If nobody has asked for a
  flip, an earlier warning says that the limit is near.
- `TourMeridianMoreTitle`: Where to read more
- `TourMeridianMoreBody`: The help has a section named “GoTo side near the meridian”. It begins with “Which should I
  choose?”, and it says how to find out how your program flips and what to do when a flip does not go as you expect.
  On a German equatorial mount, the setting is on the “Limits” card of the mount's “Setup” page; press “Save settings”
  there after you have chosen. If an imaging program flips the mount for you, choose “Normal side, keep for small
  moves”, or “Normal side” if it flips by sending the same GoTo again. If your program flips but you do not know how,
  choose “Normal side, keep for small moves”. If no imaging program flips the mount for you, or you do not understand
  the setting, leave it on “Keep current side”.
