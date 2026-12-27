# Software periodic error correction (PEC)

Date: 2026-12-08. Status: built, for the owner to try.

From the owner's text: each mount can create and play back a PEC model, on a tab of its own, capturing 1 to 5 worm
cycles, showing the capture periods as they are gathered, charting the curve, and showing playback's progress. The
owner's blueprint ("Option 2, Software PEC Engine") gave the design; GSServer's PEC code was not used.

Added by the owner while it was built (2026-12-08):

- Every model can be created, read, renamed and deleted.
- Import and export: this server's JSON, and EQMOD's PEC file, which PEMPro reads and writes on its EQMOD tab
  ("From File", "To File") and PECPrep makes.
- A flip card, with every PEC setting on its back, and a window of its own.
- A PEC on/off button on the Actions card, shown only when a chosen curve can be played.
- Warnings, always shown, that the mount must be parked before it is switched off and never moved by hand or with the
  clutches loose, or the curve no longer fits.
- Tonight's PEC: one button captures one worm turn, saves it as "Tonight …", chooses it and starts playing it.
- A Simulator worm period (Setup, Advanced; 0 keeps its 431 s worm, otherwise 20 to 1200 s), to try it all in minutes.
- The PEC tab is switched on in Setup with the other tabs, and is off to start with. Off, the Actions card has no PEC
  button, nothing is captured or played, and a curve playing stops. "Play on connect" starts nothing while the tab is
  off, and the session log says that it was passed over. (Changed 2026-12-24: until then a tab switched off after it
  had been on left "play on connect" working. The line in the log was added 2026-12-25.)

## How it works

- Phase is the right ascension motor's step count modulo the worm's steps (from the mount: `:s` or the advanced
  set's `X000E`, or from a worm period set in the card's settings). Slews keep it; a power cycle or a slipped clutch
  loses it unless the step count is kept by parking.
- A sync, or a position set, rewrites the step count without moving the worm. The difference is added up
  (`PecSettings.StepOffset`) and taken off the count wherever the phase is worked out. It starts again at nothing with
  a new lineage or an auto home, with the PEC tab on or off. A sync during a capture ends it.
- The offset is saved a moment after the count is written, and the position read is as old as the last poll, so for a
  moment one is from before the sync and the other from after. The engine hears of each write of axis 1's count from
  the pointing layer as it is made. A capture ends on the write or on the saved offset, whichever it sees first; until
  then a sync of the turns wanted or more passed for those turns made. Playback carries the worm on from where it last
  knew it to be, for 5 s at most, until the offset is saved and the position has been read again. (Added 2026-12-24.)
- A capture gathers (time, worm turns, error) samples. The error is west positive: how far the axis is ahead of where
  tracking should have it.
  - PHD2, guide output off: PHD2's right ascension distance, in arcseconds, turned to west positive (PHD2's is
    positive where it would pulse west, so the mount is east of where it should be) and divided by the cosine of the
    declination, to make it an angle of the axis. PHD2 is not used further than 70° from the celestial equator.
  - PHD2, guiding: that, less how far the motor itself has been moved ahead of pure sidereal tracking.
  - Simulator: its own periodic error (`periodicErrorArcseconds`, ±10″ by default, with 1/3 and 1/8 at 2× and 3×),
    plus the motor's own lead, seeing and a slow drift.
- A slew, tracking stopping, a rate other than sidereal or a disconnection ends a capture without a model. So does
  turning the PEC tab off, and so does a ReSync or a jump of the step count (see the lineage, below).
- A capture that is refused changes nothing: a curve playing keeps playing.
- A curve from Tonight's PEC that accounts for less than half of what was measured (`PecModel.Explained`) is kept and
  chosen but not played; the card says so. (Added 2026-12-23.) The share is kept with the curve, so no such curve,
  from Tonight's PEC or a capture, is started by "play on connect" at any later connection either: the session log
  says why. The owner can still play it with the button. (Changed 2026-12-24: until then the rule held only for the
  moment after the capture.) A curve read from a file is judged the same way: an EQMOD or PEMPro file is fitted as it
  is read and keeps what the fit left over, and a file of this server keeps the share it was saved with, so a noisy
  one is not started by "play on connect" either. (Corrected 2026-12-25, by the owner's decision: this said a file's
  curve had nothing to judge by and was not held back, which the code never did.)
- The fit is one ordinary least squares solution of c0 + m·t + Σ (aₙ sin nθ + bₙ cos nθ), n = 1 to 5 by default, with a
  small Gaussian elimination solver and one 3.5σ clipping pass. The drift (step A of the blueprint) is fitted with the
  harmonics rather than before them, so that a single turn is not bent by it.
- Playback looks every 250 ms, aims half a look ahead, and sends −gain · dE/dt as a separate PEC term of the pointing
  layer's tracking rate (`PointingLayer.PecRate`, arcseconds a second, west positive). ASCOM `RightAscensionRate` is
  left to the clients. Changes under 0.002″/s are not sent. It stands aside with no correction while slewing or not
  tracking, and ramps back over 5 s.
- Gain 0 to 1.2; phase shift −180° to 180°. A saved change reaches a curve that is playing, Reset to defaults
  included, which asks first.
- A curve chosen while another plays is checked as it would be before playing; one that is out of step or made for
  another worm stops playback instead.
- A curve that has no steps of its own (an EQMOD or PEMPro file, or one made from time alone) is played from this
  mount's worm steps, however playback comes by it: started, chosen while another plays, or renamed while it plays.
  Renaming the curve that is playing leaves its phase where it was. (Changed 2026-12-24: until then a rename put such
  a curve on a clock, and its phase jumped.)
- The server's playback or capture and the mount's own PPEC are never both on: each is refused while the other is.
  The mount training its PPEC counts as its PPEC being on: playback, a capture, a resync and "play on connect" are
  refused while it trains, as the controller goes on training from one connection to the next, and the refusal says
  whether the PPEC is on or being trained. A program that switches PPEC or its training on through the Sky-Watcher
  driver's own API (the mount API's `Extension`) is refused under a curve or a capture as the hand control is; off is
  always allowed. Raw commands (`SendRaw`) pass no such rule. (Changed 2026-12-24: until then training did not keep a
  curve or a capture from starting, and the driver's API passed no rule.)
- The live figure has a steady drift taken out. While playing, the card shows beside it the figure measured at this
  connection's last capture or resync. After a resync over less than a whole turn that figure is a whole turn's: the
  curve at the size the resync found, with what it left unexplained (`PecResync.WholeTurnRms`). (Changed 2026-12-24:
  half a wave measured by itself read low, most of it passing for offset and drift.)
- Models are `{data folder}\Pec\Mount{N}Logs\{name}.json`; the name is the file's. File names ignore case, and so do
  the names of models: a rename that changes only the case of a name writes the one file again under the new name.
  (Changed 2026-12-25: until then such a rename erased the file it had just written, and the curve was gone at the
  next start of the server.)
- A saved curve, and a JSON export, carries `"formatVersion": 1` (added 2026-12-26). A file with no number is format
  1, and is not rewritten until the curve is saved. The name of the number must never change.
  - A file in a newer format is left exactly where it is and is not listed. The alert `slot{n}.pec.files` says "The
    PEC curve file {name} was written by a newer version of GS.Mounts and is left as it is", naming all such files.
  - A file in an older format is brought up to date by steps (there are none yet), and the file from before is kept
    as `{file name}.v{n}.bak`, such as `M31.json.v1.bak`. If that cannot be done, the file is left and not listed,
    and the same alert says it could not be brought up to date.
  - The folder is read once in a run of the server, when the curves are first asked for, so the alert comes then, not
    at the start. At a later start, if there is no such file, the alert is cleared.
  - A file left alone that is then removed while the server runs is forgotten (added 2026-12-26). The disk is looked
    at before a name is held to be taken or a write is refused: the name is then free, and the alert names only the
    files still there, or is cleared. An alert that had been read is cleared and the shorter list raised quietly in
    its place. A file that cannot be asked after is taken to be there still.
  - The same look works the other way. A newer file found under a name being asked about is named in the alert again, or
    for the first time. A newer file, whatever its name, that has given way to one in a format this build knows is no
    longer called newer or named. The disk is looked at when a curve is saved, renamed, imported or deleted, so until
    then, or the next start, the alert goes on naming it. The file in its place is read into the list at the next
    start, not before, and until then its name stays taken. One that cannot be told (damaged or held) is still named.
    Only the file of the name asked about is waited for if another program holds it; the others are tried once.
  - A damaged file, or one another program holds at that reading, is left and not listed, and there is no alert. The
    log says that a file could not be read when it cannot be opened or is not sound JSON, which one with half a
    character in a property's name is not. The other curves are listed all the same. A file that reads as JSON
    but holds no curve (no harmonics) is passed over with nothing logged.
- No new curve, whether captured, the copy "before resync", imported or renamed, takes the name of a `.json` file in
  the folder that the program did not load: a newer one, a damaged one or a held one. No such file is written over or
  deleted. A new curve takes the next free name instead (beside such an `a.json`, an import named "a" becomes "a 2"),
  and a rename onto such a name is refused. (Added 2026-12-26: until then a new curve could write over a file that
  could not be read.)
- A curve file that another program has open is waited for when it is written, for about a second. If it still cannot be
  written, the capture or resync ends and says so, and the copy "before resync" made for it is removed. A rename whose
  old file cannot be deleted leaves the old name and no new file. (Added 2026-12-26: until then a resync tried again
  without end, and left a copy each time.)
- Import refuses a curve written in a newer format. An older one goes through the same steps, or is refused.

## Limits

- PHD2's right ascension sign was read from its source and has not been checked on a mount. If playback makes it
  worse, "Reverse PHD2's right ascension" is on the card's back.
- A new capture or a resync puts the phase shift back to 0.
- The EQMOD file's motor column is written from this server's step count; a curve read into EQMOD or PEMPro may need its
  phase shifted there, as PEMPro offers.
- PEC needs an equatorial mount.

## Resync and the home sensor (added 2026-12-08)

- Resync finds where along the worm the chosen curve now is from a half or one worm turn of fresh errors, from the
  same sources as a capture. Every whole degree is tried, with the offset, drift and size fitted by least squares at
  each, then the best is refined to a tenth of a degree. It is used only if the curve explains at least half of the
  error left once drift is out, at 0.4 to 2.5 times its size, right way up, and no place 30 degrees or more away fits
  within 15 % as well. Then the curve's phase zero is moved, the curve saved and played. The curve as it was is kept as
  "<name> before resync", with what its step count counted from.
- Each slot keeps what its step count counts from (`PecSettings.Lineage`): "sensor:" and the sensor's saved place after
  a successful auto home, kept through parked sessions, and a new name whenever the mount connects without being
  parked. Each curve keeps the same (`PecModel.Lineage`) from its capture or resync; "imported" for an imported one.
  A curve is in step while the two agree. A curve from before this was kept falls back to whether the mount was parked.
- Four things renew the slot's lineage, and nothing else: a connection made with the mount not parked (or a slot that
  has none yet), a successful auto home, a ReSync of the axes, and a jump of the position that no write of the step
  count through the server explains. The session keeps it, with the step offset, as each happens, whether or not the
  PEC tab is on: a curve is not taken as in step because PEC was off when the count started afresh. The first is saved
  before the connection is seen, so "play on connect" never plays against the last connection's lineage; the others are
  saved in turn with the syncs, a moment after they happen. (Changed 2026-12-24: until then the PEC engine kept the
  lineage, and missed the first three while its tab had been off since the server started.)
- The jump is the state poll's (`MountStateService.PositionJumped`, the rate test of pointing-model.md): a position
  further off than the mount's rate could have taken it, by more than the position jump allowance, that three reads
  agree on. It is how a step count that started again under a connection is known: the controller lost its power and
  the link got over it by itself, or something wrote the counter behind the server. It is taken as a ReSync is: a new
  lineage, the step offset at nothing, a capture or resync under way ended without a curve, a curve playing stopped,
  and the curves made or resynced during the connection no longer taken as in step for the rest of it. The session log
  says why.
  - A jump of either axis counts. The poll does not say which axis jumped, and what set one counter afresh may have
    moved the other by less than the allowance, which can be a good part of a worm turn.
  - The server's own writes of the count (a sync, a ReSync, an auto home, the position set at connect) are not jumps:
    the poll's check starts again at each. A sync still only adds its size to the offset.
  - A mount slewed fast from outside the server, as with its own hand control, shows as the same jump, though its
    count ran on with the worm: the server cannot tell the two apart, and the curves are taken as out of step.
  - Not known of: a change smaller than the allowance, and a counter that starts again in the few polls before a sync,
    whose write starts the poll's check again.

  (Added 2026-12-25: until then such a jump renewed nothing. A curve went on playing at a phase that meant nothing,
  a capture took the jump for worm turns made, and at later parked connections every curve of the old lineage still
  counted as in step.)
- A curve that is out of step is told why, as far as the server knows (`PecOutOfStep`, in `PecPanelState.OutOfSyncWhy`
  and `PecStatus.OutOfSyncWhy`). The reason is a sentence of its own, put before the rest of what is said
  (`PecOutOfStepText`): in the note under the curve on the PEC tab, in the question asked before such a curve is
  played all the same (on the PEC tab, the Actions card and the phone's Actions page), in the refusal when playback
  is asked for without that question answered, and in the session log when "play on connect" holds the curve back.
  - Not parked: "The mount was not parked when it connected."
  - A jump: "The mount's step count jumped during this connection, as when its controller starts again or it is
    slewed fast from its own hand control."
  - A ReSync: "A ReSync has set the mount's step count afresh during this connection."
  - An auto home: "An Auto Home has set the mount's step count from the home sensor during this connection."
  - Imported: "The curve was imported, so where it starts on this worm is not known." The PEC tab's question for an
    imported curve is its own, as before: resync it first, or use it anyway.
  - Not known: "The mount's step count has started afresh since the curve was made."

  The same four at an earlier connection than the present one (`NotParkedEarlier`, `JumpedEarlier`, `ReSyncEarlier`,
  `AutoHomeEarlier`):
  - "The mount was not parked when an earlier connection was made."
  - "The mount's step count jumped during an earlier connection, as when its controller starts again or it is slewed
    fast from its own hand control."
  - "A ReSync set the mount's step count afresh during an earlier connection."
  - "An Auto Home set the mount's step count from the home sensor during an earlier connection."

  The reason given is what ended the curve's own lineage. The session notes each lineage that ends and what ended it
  in the same save as the new lineage, with the PEC tab on or off: `PecSettings.LineagesEnded`, in the slot's
  settings, oldest first. A connection made with the mount not parked is noted as what ended the lineage there was,
  like the other three. So a curve that was in step until a jump is told of the jump, though the mount was not parked
  when it connected, at that connection and at every later one, parked or not; and a curve that went out of step at
  the start of an unparked connection is told of that for good, whatever has happened since.
  - The last 64 are kept (`PecSettings.MostLineagesEnded`), and the oldest forgotten beyond that. A lineage is listed
    once, with what ended it the last time: a count set from the home sensor can come to count from the same place
    again, and is not listed while it does.
  - Which of them ended during the present connection the session keeps in memory only: that alone tells "during this
    connection" from "during an earlier connection".
  - Not known is left for a curve whose lineage has nothing saved against it, at a connection that was parked: it
    ended under a version before these were saved, or more than 64 have ended since. No reason is claimed. At a
    connection that was not parked such a curve is told that the mount was not parked when it connected, as before.
  - A curve from before lineages were kept is out of step only when the mount was not parked, and is told so.
  - An entry that cannot be read is dropped alone when the settings are loaded; one whose reason this version does
    not know claims none.

  (Changed 2026-12-25: until then every one of these was told that the mount was not parked when it connected, an
  imported curve and a parked connection included. Changed again the same day: until then the reasons were kept in
  memory for the present connection only, an unparked start was not noted, and at the next parked connection a curve
  was told only that the count had started afresh.)
- The lineage, the step offset and what ended the lineages before say how the mount stands and has stood, and are no
  one's choice: nothing that imports or resets settings changes them. The one exception is a version's kept set put
  back at a change of version ([settings-backups.md](settings-backups.md), added 2026-12-26). It brings back the
  lineage, the step offset and the list of ended lineages as that version last saved them, and with them that
  version's curves, the whole set of them as it stood, or none if it had none. If the mount's step count has
  since been rewritten, as by a sync under another version, a curve can count as in step and be at the wrong place on
  the worm: resync it. A
  mount's settings file read onto a slot
  (`ISettingsFiles.ImportSlot`) keeps that slot's own, whichever mount the file was written from; the import from
  another mount or a file (mount-import.md) and its Undo take nothing of PEC; Reset to defaults keeps them. (Changed
  2026-12-24: until then a mount's file brought back the lineage and offset it was written with, and a curve of that
  lineage counted as in step at a phase off by the syncs made since.) A file's list of ended lineages is of the mount
  it was written from, and its names mean nothing here: it is written to the file with the rest and left out when the
  file is read.
- So a curve captured after an auto home comes back in step after any later start, parked or not, at the next auto
  home, with no resync. An auto home stops a curve playing that does not count from the sensor.
