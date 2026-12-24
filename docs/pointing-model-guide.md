# Pointing model: user guide

The pointing model learns your mount's own pointing errors from the syncs you make: polar alignment, cone, non-perpendicularity and the two index errors.

**It only measures.** It never moves the mount and never changes where it points.

## Before you start

1. In **Server Settings**, turn on **Pointing model**. It is off by default.
2. The mount needs an equatorial alignment mode. Alt-az is not supported.
3. Connect the mount and open the **Points** tab. If you don't see it, tick **Points** under **Visible tabs** on the mount's Setup tab.
4. Check the site. The sky calculations depend on it.
5. **Check the coordinates.** Your sync program must send the kind the mount is set to (**Topocentric**, meaning today's, or **J2000**). If they differ, the polar error comes out wrong by about 9′ and can look convincing. NINA reads the mount's setting; other programs, such as a planetarium, may have a setting of their own.

The **Getting started** button on the card opens these steps in a window of their own, with **Is it working?** below them.

## Taking syncs

Slew to a star or field, centre it, and sync. Each sync is recorded by itself; there is nothing extra to press.

- **Plate solving** (NINA and similar) is the best source.
- **Centring by eye** works too. A sync from the web page or phone is trusted less (60″) than one from an ASCOM program (10″). If you centre by eye and sync from a planetarium program, raise **Uncertainty of a sync** on the back of the card.

For a good model, spread the syncs out:

- on **both sides of the pier**,
- over at least **4 hours of hour angle**,
- over at least **40° of declination**, with one within 20° of the celestial equator,
- and **15° or more above the horizon**. Lower syncs are not fitted.

The dashed ring on the sky plot marks a useful place for the next sync.

## Reading the card

**Status**, the first line under the model’s name once there is a fit:

| Status | Meaning |
| --- | --- |
| (no word) | Not enough syncs for a fit yet. The to-do list says how many more to take. |
| Fitted | There is a fit. The to-do list says what to do before it can be trusted. |
| Polar Trusted | The polar error is good enough to use as a measurement. |
| Measurement Trusted | The whole model is good enough to use as a measurement. |
| Suspect | Something no longer fits. The card says why. |

The **polar error** ("Polar axis 2′ east, 1′ high") appears once there is a fit and the syncs span about 3 hours of hour angle. Under it the card says which way to move the polar axis. The **±** is twice the standard error, with an allowance for errors that more syncs do not average out, such as periodic error and backlash (the **Systematic floor** setting); the table of terms gives single standard errors. **The polar error is not shown while the model is Suspect or its reference is unconfirmed.** "East" and "high" are of the pole your mount points at, north or south, so the directions work in both hemispheres.

**Polar Trusted** needs, among other things, at least 10 syncs, the last 5 predicted within 60″, and a drift alignment taken after your last pole adjustment that agrees. Without the drift alignment the status will not go past Fitted.

**Measurement Trusted** needs at least 12 syncs with the spread listed above, all six terms determined and a residual under 60″. The card is headed with the model in use: its status in bullets, then a numbered to-do list of what is still to be done, each entry with a **?**. When the model has syncs from before, the status says when the current series began and why. That part of the card is the **Model selected** section: it folds away like the others, and its heading says how many things are left to do.

The card reads from the top: the **Pole adjusted**, **New sync series** and **Getting started** buttons, **Top models**, anything that needs your answer, then where you stand (the polar error, the syncs used and what is still needed) and the sky plot. Every section starts folded and opens when you click its heading; **Model selected** shows there how much is still to be done, and **Checks** opens by itself when there is a warning.

In the table of terms (under **The numbers**), **estimate** means the syncs don't yet pin that value down, and **carried forward** means it comes from an earlier series.

**Checks** holds the prediction check (how far each new sync fell from where the model expected it), before and after, and the leftover plots. It opens by itself when there is an unmodelled pattern.

### Suspected outliers

A sync that doesn't fit the others is listed with **Include** and **Set aside** buttons. Nothing is deleted. To set aside or bring back any other sync, click or tap its dot on the sky plot; its details and the same buttons are beside the plot.

## How to tell it is working

The **Getting started** window lists these checks too.

In this version the model only measures. Judge it by whether it can **predict** and whether it **agrees with other methods**.

1. **Prediction check.** Before each new sync is added, the model predicts the error it will find. Once it has a fit, most bars should be under the dashed line (60″), and should not grow as you move to new parts of the sky.
2. **Before and after.** "The model leaves" should be clearly smaller than "Single syncs leave", and **Predicts to within** should be of a similar size to "The model leaves". If the model leaves very little but predicts badly, it is following the noise: take more syncs, further apart.
3. **Another way of measuring polar alignment.** Compare the card's polar error with a drift alignment (the card says whether they agree) or a plate-solving polar alignment routine. They should agree within the ± shown, or within about 1′ if the other tool aims at the refracted pole (the card measures from the true pole).
4. **Turn a screw.** Move the polar adjuster a known amount, press **Pole adjusted**, take a new set of syncs, and see whether the polar error changed by about that much in the right direction. This is the most convincing test. East and west in the figure are angles on the sky: the azimuth adjuster has to turn further, by the figure divided by the cosine of your latitude (about 1.4 times at 45°), and a turn of the adjuster shows in the figure as turn × cos(latitude).
5. **Do it again another night** without moving anything. The polar error should come out about the same.

It is **not** working if the card stays **Suspect**, the residual stays in the hundreds of arcseconds, many syncs are set aside, or the polar error jumps about as you add syncs. Send the session log if so.

## Scores and top models

Each model is scored from 1 to 100, the higher the better. **0 means do not use it.** The card gives the score of the model in use, and **Top models**, at the top of the card, ranks the models that are ready to be used (score 1 or more), with a **Use** button to pick one. A model that is not ready can still be chosen on the back of the card.

- **Accuracy.** How close each new sync lands to what the model predicted before it was added, over the last 10, or how far the model is from all its syncs if that is more: 15″ or less is 100, 1′ is 75, 3′ is 40, 10′ or more is 0, and in between in proportion.
- **Sky covered.** The score is scaled down in proportion under 4 hours of hour angle or 40° of declination, and to seven tenths with syncs on one side of the pier only (3 are wanted on each). These are the **Measurement trusted** settings, so changing them changes scores.
- **Places.** Scaled down in proportion with syncs in fewer than 12 places; syncs within 5° of each other are one place, so syncing one star again adds nothing.
- **Set aside.** Syncs the model had to set aside as not fitting take it down: 1 in 10 takes off a fifth, half of them leaves 0.
- **0** with no fit, fewer than 3 syncs checked against a prediction (the eighth sync gives the third), a Suspect model or the wrong coordinates.
- **To be confirmed.** While the mount’s position is unconfirmed, as after connecting, the model in use keeps its score and says it is not yet to be relied on.
- A model is scored on its latest sync series that can be judged fairly (at least 6 places and half the sky asked for), so a few syncs on one patch do not take the score away. The card says when the score is from an earlier series. A reset, or keeping the model after a change of tube assembly, starts the score again.
- It is judged only against your own syncs: a mistake they all share can still score well. Compare models made for the same tube assembly and mount.

## When you move something

A **sync series** is the run of syncs taken without the mount or tube assembly being disturbed. It belongs to the mount: starting a new one, or taking one back, does so for every model of that mount. Old series are kept but never mixed with new ones. To remove one, open **History and compare** and press the trash can at the end of its row under **Sync series**. It asks first and cannot be undone: what was carried forward from it goes too. The current series has no trash can.

| What you did | Press |
| --- | --- |
| Adjusted the polar axis by hand | **Pole adjusted** |
| Moved the mount, re-aligned, or re-clamped the tube assembly | **New sync series** |

The card then says when the new series started, until its first sync.

### A series started by mistake

Until the new series has a score (about its eighth sync), the trash can on its row under **Sync series** takes you back to the series before. Syncs taken since move into that one. Do it only if the mount and tube assembly have not been moved and the polar axis has not been adjusted. Going back is offered on a series you started yourself. On one with nothing to go back to, such as the one that begins after the mount was switched off, the trash can deletes the syncs in it, and is greyed while there are none.

### Adding to an earlier series

The **Score** column under **Sync series** rates each series on its own, so you can see which is worth copying. A dash means there is nothing to rate it by yet.

A new series starts almost from nothing, so to raise a rating keep adding syncs to the one you have. To go back to an earlier one, press **Copy to New** at the end of its row under **Sync series**. A new series starts, and once 3 new syncs, at least 15° apart, agree with the old series (to about 2′, after allowing for where the axes now read zero, and with the polar axis not seen to have moved by more than about 3′) the old syncs are added to it. Only do this if the tripod and polar adjusters have not moved and the tube assembly has not been changed or re-seated; switching the mount off is fine. If the new syncs do not agree, the old ones are left out: set aside a poor sync, or press **Cancel copy** at the end of that old series’ row. The old series is kept either way.

## Questions and warnings

**"These syncs fit far better as the other kind of coordinates"**
Your program is sending J2000 to a mount set to Topocentric, or the reverse. The polar error is hidden. Correct one of the two settings, then press **New sync series**. The check needs at least 8 syncs spread over time: plate-solved syncs over half an hour are usually enough, rough ones may need hours, and syncs taken close together cannot be checked. So check the setting yourself before you start.

**"Did the mount move or get re-aligned, or was the tube assembly changed or re-seated?"**
Two syncs in a row missed the model the same way. Answer **Moved or re-aligned** or **Tube assembly changed**. After **Tube assembly changed** you can choose another model or **Keep this model**.

**"This sync series was started automatically…"**
You didn't answer the question and the syncs kept disagreeing, so a new series was started. If nothing actually moved, press **Undo new sync series**. The offer disappears if you choose another model, start another series or restart the app.

**"Reference unconfirmed: new syncs wait"**
The software can't be sure the mount hasn't moved, for example after reconnecting. Carry on syncing; the waiting syncs are used once they agree with the model.

**"This model was made on a different mount"**
The driver, steps per turn, alignment mode or hemisphere differ. Choose another model, or press **Use with this mount** to start a new series in this one.

**"This model's default site is …"**
The mount is set more than about 10 km from the site chosen for this model. It is only a reminder.

**"Unmodelled pattern — possibly flexure"**
What is left over follows a trend the six terms can't explain. Look for something loose or bending.

## Models and settings (back of the card)

Make one model for each tube assembly you use on the mount.

The back of the card has two halves, **Models** and **Settings for every model**; each folds away under its heading.

**Save model** writes the name, tube assembly, default site, note and **Permanent pier**. **Save settings**, at the foot of the card, keeps the settings and turns the card back; it stops if the model has changes that are not saved. **Cancel** drops what is not saved. Choosing the model in use and the other buttons act at once. Each button has a **?**, and all of the model buttons but Export and Import ask first.

- **Default site**: the saved site this model is meant for.
- **Permanent pier**: the model is kept through a power loss, and needs two sessions that agree before it is Measurement Trusted.
- **New model**: made and used. It takes the name typed above; if the box is empty or still holds the name in use, it gets the next letter: **Model 1a**, then **1b** to **1z**, then **2a**. These default names are the same in every language. **Copy**: a second model with the same syncs; the one in use does not change. A copy of a model that still has its default name also takes the next letter.
- **Reset model**: start afresh, keeping the name and settings.
- **Delete model**, and **Undo delete** to bring back the one chosen under **Deleted model**, for 30 days.
- **Export** and **Import**: take a model to a file and back.
- **Compare with**: this model's figures beside another's.

The settings below the models control how syncs are weighted and set aside, refraction, and what "trusted" requires. Each has a hint. The defaults are a sensible start, and **Reset to defaults** at the foot brings them back; press **Save settings** to keep that.

## If something looks wrong

Send the mount's session log for that night, from `Documents\GS.Mounts\Mount1Logs` (the number is the mount's). Lines containing `PointingModel|` record each sync, each exclusion, each fit and each new series (the log calls it a frame).

The model files are in `C:\ProgramData\GreenSwampMounts\PointingModels`.
