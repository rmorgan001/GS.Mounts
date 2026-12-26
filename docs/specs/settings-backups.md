# Settings backups by version (extends settings.md and SPEC.md section 14.1.5)

Owner's instructions, 2026-12-26, from a conversation after the first upgrade test. Built 2026-12-26 on the branch
`settings-backups`; not yet released. Read twice against the code by a reviewer before it was built; what the second
reading changed is marked "second reading". Where the program as built differs, see "Departures from this design as
built" near the end.

## Why

The owner will change the format of the settings file in coming versions, and installs older and newer versions
in turn while testing. Today an older version that meets a newer format reads it and can save nothing, and the
copies of the settings are twenty folders named by date in the user's Documents, among the logs. The owner wants:

- a standard way for any version to start with settings it can use, whichever version ran before it;
- one folder of copies for each version of GS.Mounts, named by the version, so the list can be read at a glance;
- the PEC curves and the pointing models kept with the settings, and brought forward to each new version;
- the copies out of the folder that is handed over for support.

## Goals

- Each version of GS.Mounts has its own copy of the settings, sites, PEC curves and pointing models, kept up to
  date while that version runs.
- A version that has run on the computer before starts again from its own set, whether the version that ran in
  between was older or newer.
- A version new to the computer carries on with what the last version left, and brings it up to date.
- A version only ever reads files it wrote itself, or files of an older version. It never has to save a format
  newer than its own.
- Nothing is lost at a change of version: what is replaced is kept first, and the user is told.

## Not goals

- A page or button for putting a set back. The help says how to do it by hand. (Suggested for later.)
- An entry in the tray menu for the folder. The owner said no.
- Anything for 0.1.13 and earlier. They do not know these rules and behave as they do today.
- A step that changes the format of a curve or a model. Only the place for one is made.
- Copies of the secrets file, notices.json, the Tls folder or a Logs folder. They stay as they are at a change of
  version. Tls is tied to the computer and the account and is never copied.

## What would make this a failure

- A change of version that leaves the only copy of some settings, curve or model overwritten.
- Settings that change at a start with nothing said.
- A set put back in a run with the data folder set on the command line, or with every mount simulated.
- A test that reads or writes the real data folder, or that trusts the clock (see CLAUDE.md).

## Where the copies are

```
C:\ProgramData\GreenSwampMounts\            the data folder, as now
    settings.json, sites.json               live, with their .bak files as now
    Pec\, PointingModels\                   live, as now
    BackupSettings\
        GSMounts-0.1.14\                    one folder for each version that has run
            settings.json                   the newest set of that version
            sites.json
            manifest.json
            Pec\
            PointingModels\
            Earlier\
                7\                          the five sets before it, by number,
                8\  9\  10\  11\            each with the same five things
        GSMounts-0.1.15\

Documents\GS.Mounts\                        as now, without BackupSettings
    ServerLogs\, Mount1Logs\ ...
    LatestSettings\                         the newest copy, cleared for support, as now
    GS.Mounts-Support-....zip
```

- The folder's name is `GSMounts-` and the version in three parts, as the manifest's `appVersion` is today.
- A development build is a version of its own (the owner's decision, 2026-12-26). A build made in the Debug
  configuration has the version of its three parts and `-dev`: `0.1.14-dev`, with the folder
  `GSMounts-0.1.14-dev`. It counts as newer than 0.1.14 and older than 0.1.15. So a development build that
  changes a format never writes it under a release's number, and going between it and the installed release is
  a change of version like any other: each has its own set, and the alert is raised at each change. A Release
  build made by hand is the release of its number, which is what the owner's two test installers are.
- A set is settings.json, sites.json, manifest.json and the `Pec` and `PointingModels` folders as they are, with
  the models deleted in the last 30 days and each mount's frame.json. Files being written (`*.tmp`, `.write-*`)
  are left out.
- A set is complete: the access code's line and the phone alert setup are left in, unlike `LatestSettings`. The
  live file beside it already holds both.
- `LatestSettings` and the support package are unchanged. The package is still built from `LatestSettings`,
  still clears it again as it packs, and holds no curves or models.
- Version folders are never removed by the program.

## The version in each file

- settings.json and sites.json carry `"appVersion": "0.1.14"` at the top level, beside `schemaVersion`. Every save
  writes the running version there. It is not a change of format and `schemaVersion` does not move for it.
- After a start, both live files carry the running version, unless the file is read-only.
- A settings or sites file in a version folder carries that folder's version, whatever the live file said when
  it was copied.
- manifest.json keeps what it has today and gains `sequence`, the set's number. Its `appVersion` is the version
  the set belongs to, which is the folder's.
- Curve and model files are copied as they are. They do not say which version wrote them: the version of a set is
  that of its settings.json. (Corrected as built: this said a model file names the version that last wrote it.)
- A version that does not know the line (0.1.13 and earlier) keeps it as it found it when it saves, like any line
  it does not know. So the live file can say 0.1.14 after 0.1.13 has saved it. This is accepted.

## When a set is written

Whenever `LatestSettings` is written today, the running version's folder is written from the same reading of the
live files: at start, after a save has paused five seconds, before a format upgrade, at a clean exit, for a
support package, and when a save of the server's own notes brings `LatestSettings` up to date.

- If a setting differs from the folder's newest set, that set moves to `Earlier\<its number>` and the new one
  takes the next number. `Earlier` keeps the five highest numbers.
- If nothing differs, or only the server's own notes differ (`park.atPark`, `pec.lineage`, `pec.stepOffset`,
  `pec.lineagesEnded`), or only curves and models differ, the newest set is brought up to date in place and keeps
  its number. A night's syncs must not push out the earlier sets.
- A folder's first set is number 1. Numbers are per version and are never used twice. The higher is the newer.
- An earlier set's folder is named by its number alone, with no padding and no date. The date is in its manifest.
- A set is written whole or not at all. A failure is logged and holds nothing up, as today.
- A newest set in the running version's own folder that cannot be read, or that carries another version's line,
  is not written over. At the next write it moves to `Earlier` under the next number, so that it can be looked
  at, and the new set takes the number after. Where its manifest cannot give its number, the next number is one
  more than the highest in `Earlier`, or 1.
- The running version's own set that was not put in place at a change of version is never brought up to date in place.
  The next write files it in `Earlier`, where it is kept: see the departures below. (Added as built.)
- While the live settings are in a format this build cannot save, and so are read and never written, no set is
  written to the running version's folder: there is nothing of its own to keep. (Second reading.)
- A folder that this version has written and then finds gone is not made again in that run. The user has deleted
  it, and the next start deals with it (below). (Second reading.)

## At a change of version

Done by the server before it loads the settings, when the data folder is the usual one, not every mount is
simulated, and the live settings.json can be read as far as its `schemaVersion` and `appVersion`. "Was" is the
version the live settings.json carries; "now" is the running version. Versions are compared part by part as
numbers, and of two with the same parts the one ending `-dev` is the newer. A version line that is missing or
cannot be read as a version counts as older than any.

If was is the same as now, nothing is done, but for a folder the user has deleted (below). Otherwise the live
files are filed, and then the first of steps 2 to 4 that applies is taken:

1. **File what is there.** If was is a version, the live files become the newest set of was's folder, by the rule
   above. Live files with no version line are not filed. The set already there is compared by what it holds and
   is not judged by whether this build could use it: a newer version's set is never set aside by an older build.
   If this filing fails, nothing is replaced: the live files are loaded as today.
2. **Own folder.** If now's folder holds a newest set that can be used, and was is a version, that set replaces
   the live files. This is so whether was is older or newer.
3. **The live settings or sites format is newer than this build writes.** The nearest set that can be used
   replaces the live files, and is then loaded as any older file is. Nearest is the newest set of the highest
   version below now, or, with none there, of the lowest version above now. If no version has one, the file is
   read and never written, with the warning there is today; that is accepted, and what the newer version had is
   safe in its folder.
4. **Otherwise.** The live files are kept. They are loaded as today, brought up to date if their format is older,
   and become now's first set, or its next set if its folder exists.

(Second reading: steps 3 and 4 were in the other order, which let a newer format become now's first set; and
step 3 looked only below now, which passed over a usable set of a version between the two.)

**A version's folder deleted by the user.** The owner's way, 2026-12-26, for someone who went back up to a
version and does not want the old set it put back: stop the server, delete that version's folder, start it. So,
when was is the same as now, now's folder is gone though it had been written, and another version's folder holds
a set that can be used, the nearest such set (as in step 3) is brought forward: it replaces the live files, is
loaded as any older file is, and becomes now's newest set. The same alert is raised.

The live files it replaces are kept first, as set 1 in `Earlier` of the folder begun again, and the set brought
forward is number 2. The alert names that place. (Second reading: as first written they were kept nowhere, so
that anyone who deleted the folder for any reason, to tidy up for one, lost every setting, curve and model since
the other version last ran.) With no other version's folder, the live files are kept and the folder is begun
again from them.

This must never be set off by a folder that was never written. A copy that failed to write, at one start or at
many, leaves the live files alone: the program has to be able to tell "deleted" from "never made", and when it
cannot, it does nothing.

A set can be used when its settings.json reads as an object, carries the version of the folder it is in, and has
a `schemaVersion` no higher than this build writes; and the same for its sites.json if it has one. A folder whose
set cannot be used is said in the log and in a warning, and is treated as not there for steps 2 and 3. Whether a
set can be used is asked only of a set about to be put in place.

Curve and model files are not judged at this point: see "Formats of curves and models" below.

**The same version with another format.** Two development builds from different branches are both
`0.1.14-dev`, and an installer made by CI from any commit carries the last release's number. With was the same
as now nothing is done, so a newer format written under the same name is read and never written, as today. This
is accepted: a change of format is given a new version number, and the warning says what has happened.
(Second reading.)

When a set replaces the live files:

- settings.json and sites.json are each replaced whole, as a save replaces them. A file the set does not hold is
  left as it is. The live `Pec` and `PointingModels` folders are replaced by the set's. A set without one of the two
  is of a version that had no curves, or no models, and the live folder goes: see the departures below. The owner's
  decision, 2026-12-26, asked with the cost named: a curve captured or a model built under 0.1.15 is not in use
  under 0.1.14, and stays in 0.1.15's folder until 0.1.15 runs again. The set stays whole so that the model named in
  the settings, and the frame, are in step with the models.
- Whether each mount is parked, PEC's note of what its step count counts from, and each mount's frame.json come
  back as the set has them. The owner's decision, 2026-12-26: the last state that version saved is good enough
  and the rest is the user's responsibility. This is unlike a file recovered from a .bak, which is still not
  taken to be parked.
- The saved ntfy token is removed if the ntfy server in the set differs from the one in the files replaced, or
  if that cannot be told. It is for the server it was saved for and is not sent to another, as when the server's
  settings are imported.
- One alert is raised and logged: which version's set was put back, when that set was last saved, and where the
  replaced one is. For example: "The settings of GS.Mounts 0.1.14, last saved 20 December 2026 21:04, were put
  back. The settings 0.1.15 had are in BackupSettings\GSMounts-0.1.15. Check where each mount stands before
  moving it." The last sentence is there because the parked record comes back as it was saved. Its text is made
  as other alerts' texts are, which today is English.
- The alert stays until it is acknowledged, through restarts. No alert does that today (second reading: every
  lasting alert is resolved at each start), so it is a new kind: what is to be said is kept in a file of its own
  in the data folder, not in notices.json, which 0.1.13 would clear; it is raised again at each start until
  acknowledged, which closing its message does too; it is not sent to the phone (changed as built: see the
  departures below); and a second change of version before it is acknowledged replaces what is to be said, the log
  having both.
- The access code itself is in the secrets file and is not touched. If a set has network access on and no code
  is saved, nobody gets in from the network until one is set, as today.

## Formats of curves and models (second reading; included by the owner's decision, 2026-12-26)

The second reading found that the code, as it then was, did not do what pointing-model.md said of formats, and that
PEC curves carried no format number at all:

- A model file whose `SchemaVersion` was not 1 was moved to `corrupt\`, with its .bak, and a new empty model was
  made in its place. There were no steps for bringing an older model up to date.
- A curve file had no version, and was written back in the build's own shape.

Step 4 hands a newer version's live curves and models to an older build when the settings format is the same.
They are safe in the newer version's folder first, but the older build would then put them aside as damaged.
And the version that first has these rules cannot be changed once it is released. So that version must also:

- leave alone a model file in a format newer than it knows: not loaded, not moved, not written, and said, as the
  specification already asks;
- give curve files a format number, a file without one being the first format, and leave alone one that is newer
  in the same way;
- have the place where a step from an older format to a newer one goes, for each of the two, with the file from
  before kept, though no step exists yet.

The names of the format numbers: pointing model files and frame.json have `SchemaVersion`, with a capital S, and
PEC curve files have `formatVersion`. (settings.json and sites.json have `schemaVersion`.) A model file, frame.json
or curve file with no number is format 1. The names are matched exactly and must never change: in such a file a number
that is not found is taken to be 1.

## The old dated folders

At each start of a version that has this, once a set has been written, the dated folders in
`Documents\GS.Mounts\BackupSettings` are deleted, and so is that folder if it is then empty. (At each start,
second reading: 0.1.13 run afterwards makes them again.) The same for the
folder's earlier name, `Snapshots`. They are not sorted into version folders: they were cleared when made and
could not be put back. Each Windows account's Documents is cleaned when that account starts the server.

## The installer

- The "Remove my settings when uninstalling" box is taken out, with its five messages, its registry value and the
  uninstaller's reading of it. Uninstalling always keeps the data folder and so the copies.
- The installer still passes `/KEEPSETTINGS` to the uninstaller of the version it removes: one of 0.1.13 or
  earlier, installed with the box ticked, would otherwise delete the settings during an upgrade.
- The installer still never reads or writes anything in the data folder.

## Help, tour and documents

- Help, in five languages: where the copies are now, what a set holds and that there is one folder for each
  version; that a change of version can put that version's own set back; how to put a set back by hand; how to
  remove everything after an uninstall (delete `C:\ProgramData\GreenSwampMounts` and `Documents\GS.Mounts`); and
  to send a support package, never the BackupSettings folder, which holds the access code's line and the alert
  topic.
- Putting a set back by hand is given for the running version's own folder only, its newest set or one in
  `Earlier`: stop the server, copy the set's files and two folders into the data folder, start it. A set copied
  from another version's folder carries that version's line, so the next start takes it for a change of version
  and puts the running version's own set back. The help says so, and gives the way to have the version before's
  set under this one: stop the server, delete the running version's folder in BackupSettings, start it.
- The Logs tour's text on the copies (`TourLogSettingsBody`), in five languages.
- settings.md: the installer line, the rule on what is taken to be parked, and a pointer here. pec.md and
  pointing-model.md: that a set put back at a change of version brings the lineage and the frame with it.
- CHANGELOG, and new entries in docs/mount-tests-to-run.md for the owner's test below.

## Approaches considered

- **The server does it when it starts (chosen).** It knows which account's Documents is in use, it already reads
  and checks the files, and the part that makes the copies today can write the version folders. The owner agreed.
- **The installer does it.** Dropped: it runs as administrator, which may be another account; its script would
  have to read JSON and compare versions; and an older installer cannot be changed.
- **A live settings folder for each version, with no copying.** Dropped: 0.1.13 and earlier look for the file
  where it is now and would find none, and everything else in the data folder would have to move with it.

## Departures from this design as built (2026-12-26)

What the design said or left open, what was built instead, and why.

**The notice**

- **It is not sent to the phone.** The design said it goes there once. Only alerts that are in one of the phone alert
  groups are sent, and what has been sent is remembered only while the server runs, so "once" would have needed a
  second mechanism. The warning about the settings file is not sent either.
- **It normally outlasts a stop.** What is to be said is written to `version-change.json` in the data folder before
  the kept set is put in place, and stays there until you acknowledge it. If the server stops in between, the next
  start sees whether the set went in. It can still be lost in rare cases: see "Known small faults" below.
- **An unread notice is listed once**, not once for each start since.
- **It shows as a message in the corner of every page on the computer**, before any other message, until you close it
  or mark it read. The phone hand control shows no notices, as before. A mount's own pages show it too, and it shows
  though messages for warnings are not switched on. It is raised before any page is open, and the message of any other
  alert raised then is not shown: without this you would have seen a count and no words.
- **Closing its message marks it read**, so it is not raised at the next start, and it goes from the other pages.
  Closing the message of any other alert still leaves that alert unread.
- **What a start itself did is what it says**, though the notice's file is held then or still has an earlier text.

**When a set is written**

- **It is read a moment after `LatestSettings`.** The design said "from the same reading". The version's set is read
  from the live files again, just after.
- **Nothing is written when nothing has changed.** So "last saved" in the notice is when something in that set last
  changed, not when that version last ran.
- **Curves and models in the newest set are brought up to date file by file.** A new numbered set is put in place
  whole, but the newest one is not copied again at each save, which could take seconds with many models. A stop part
  way can leave a set with curves or models from two moments. The next write finishes it.
- **A version's own set that was not put back is set apart and kept.** This is so whatever the cause: the set could not
  be put in place, the live files could not be filed first, the set itself was held or damaged, or it could not be told
  which version the live files are of. The next write files it in `Earlier`, though only curves or models differ, as it
  may be the only copy of them. It is then never removed by the program and is not one of the five. Its manifest has
  the trigger `not-put-back`, by which it is known. A manifest that is damaged is replaced by one that says only that.
  It is not filed if the live files are the same, the curves and models too: there is then nothing to lose. What cannot
  be compared counts as differing.
- **That it is still to be filed is marked on the disk**, in `.set-apart` in the version's folder, so that a later run
  does it if this one keeps nothing. The mark goes when the set has been filed, or has been put back after all.
- **A curves or models folder that is gone or cannot be reached takes nothing out of the newest set.** A new numbered
  set made at that time lacks those files, and the set before keeps its own. Links in the live folders are followed,
  except one that leads back to a folder it is in. A link inside a set is never followed when a set is written, so
  nothing outside the set is changed or deleted through it.
- **More kinds of damage set the newest set aside**: a sites.json that cannot be read or carries another version's
  line, and a manifest with no number. Without this, that folder could never be written again.
- **A set that cannot be written raises the same alert as a failed copy** of the settings, and so does one that lacks
  curves or models that cannot be reached. It clears when both copies are up to date again, with nothing left out.

**The old dated folders**

- **They are removed whenever the version's set has been brought up to date**, after a save too, not only at a start.
- **Only folders named as the program named them are removed**: date, time and reason, such as
  `2026-12-25_193243_startup`. A folder you copied or renamed stays, since a deletion cannot be undone.

**At a change of version**

- **Live files with no version line are never filed and never replaced.** If their format is newer than this version
  writes, they are read and not written.
- **Nothing is replaced unless the live files were filed first.** Putting a set back deletes the live curves and
  models. The filing is tried for about a second, as an antivirus often holds a file for a moment. It fails if any of
  the live curves or models cannot be reached.
- **A set with no `Pec` or `PointingModels` folder means that version had none, and the live folder goes.** It was
  filed first, in the other version's set, and is back when that version runs again. Otherwise a curve of one version
  would be in use under another, and be copied into its set. The cost is with a live folder that is absent: that takes
  nothing out of a set (above), so curves you remove by deleting the whole live `Pec` folder come back when that
  version's set is next put back.
- **If this version has a set it could use and cannot put it back, the notice says so.** The next start would not
  try again, and you would not otherwise know that the other version's settings are in use. It gives the place where
  the version's own set is filed, says that it may still be in the version's folder itself, and says that it is kept
  until you delete it. A set of its own that is damaged, or held all through the start, is only reported in the log,
  though it is kept in the same way.
- **A change left half done by a stop is finished or undone at the next start.** Anything saved in between is put
  aside in a folder in the data folder whose name begins `.gsmounts-kept-`, and the notice names it. If the change
  can be neither finished nor undone, nothing more is changed, and the notice says the files in use may be a mixture
  of two versions.
- **A set with no sites.json leaves the live sites as they are**, as the design says. If those are in a newer format,
  the settings are put back but the sites are still read and not written.
- **A live `Pec` or `PointingModels` folder that is a link becomes an ordinary folder** when a set is put back. What
  the link pointed at is left alone.
- **After you delete a version's folder**, the new folder holds the files that were live as `Earlier\1`, and the set
  brought forward as number 2. The notice says those settings "were put back".
- **That `Earlier\1` is never removed by the program**, and is not counted among the five kept. It holds the only copy
  of the curves and models made under the version since the other one ran, and five saves would have removed it. Its
  manifest has the trigger `folder-deleted`, by which it is known. The notice says it is kept until you delete it. (To
  be confirmed by the owner.)
- **A live link that leads nowhere does not stop a folder being begun again**, though it stops a filing. The link goes
  when the other set is put in place, and the notice names what could not be reached and is in no set.

**The ntfy token**

- **The saved token is removed whenever it cannot be told that the ntfy server is the same**, including when a file
  was held at that moment. A token must not reach another server. The cost is that you may have to enter it again.
  The log says when one was removed, and one you save afterwards is kept.

**Curves, models and frames**

- **The file kept before an older curve or model is brought up to date carries the whole file name**:
  `{file name}.v{n}.bak`, such as `M31.json.v1.bak`. The PEC folder can hold two files that differ only in their
  ending, and a curve is a night's work.
- **A file another program holds is not written over, and neither is a damaged one.** It is left where it is. Only a
  pointing model or frame.json that was read and found damaged is moved to `corrupt`, as before. No new PEC curve
  takes the name of a `.json` file that the program did not load.

**Versions and the version line**

- **A number with a leading zero is not a version** (`0.1.014`). The program never writes one, and two folders would
  otherwise be the same version.
- **A file that does not exist is not created only to carry the version line.**
- **Writing the line at a start is an ordinary save.** If it cannot be written, the usual warning that the file could
  not be written shows at that start.

## Known small faults left for later

- A live curve that another program holds with no sharing stops the whole set, settings included, until the next
  write.
- Files left out while a folder could not be reached are in no set after five newer numbered sets.
- The first start of a new version drops a mount entry with a repeated or out-of-range number from the live settings.
  Where the file had no version line, the original is only in settings.json.bak.
- A `.tmp-` folder left by an interrupted 0.1.13 keeps the old `Documents\GS.Mounts\BackupSettings` folder.
- If bringing a set forward after a deleted folder fails or is stopped, the next start does not try again. Delete the
  folder once more. If another version's folder could not be read just then, the live files are used to begin again.
- A failure to bring a set forward is told only in the log, not in the notice.
- If a version's own set was not put back, the mark for it could not be written, and nothing is kept in that run, a
  later run can write over its curves and models. The log warns of it.
- With the live settings.json missing or damaged at the start, and a .bak from another version with the same settings,
  the running version's own set can be written over with that version's curves and models.
- If another program holds the live settings.json all through a start, or it has no version line and cannot be
  written, and something in it, a curve or a model has changed since the version's set was last written, or a folder
  among the curves or models cannot be reached, that set is kept in `Earlier` for good, at each such start, although
  it may not have been another version that changed it. Only the log says so.
- If a version's own set was not put back and is the same as the live files, it is not filed. The notice still says that
  it is kept until you delete it, though later saves bring it up to date like any other newest set.
- A link in the live `Pec` or `PointingModels` folder that points into `BackupSettings` would copy a set into itself.
- A change of version that cannot file the live files can delay the start by ten seconds or more.
- In rare cases, with a file held or a stop at the wrong moment, the notice is lost or is not raised again at the next
  start, is shown once more after it was acknowledged, or says a set was put back when it was not.
- A settings.json.bak or sites.json.bak can be older than expected after a half-done change is put right.
- The copy kept before settings.json or sites.json is upgraded is not forced to disk, so a power cut could lose it.
- A pointing model rename, delete or undo that is refused shows only in the log.
- An edit to a pointing model whose file another program holds for longer than about a second, while the mount is
  connected, is dropped with nothing said.
- A model saved beside a backup that is newer or held keeps no new backup, with nothing said.
- A model file held for a moment at connect can leave another, or a new empty, model in use, and the alert does not
  say so.
- A frame.json left as it is can raise two alerts and delay the connection twice. One first found at a save is silent.
- After a newer PEC curve file is removed while the server runs, a refusal can still speak of it as there.
- The help says a file written by a newer version is "read but not changed", which is now too broad.

## Tests

- Automated, with folders of the test's own and a clock the test controls: each rule above, each case at a
  change of version in both directions, a development build and the release of its number, a set in the wrong
  folder, a damaged set and its mending, a missing folder, a usable set only above the running version, a folder
  deleted by the user (with the server stopped, and while it runs) and one that never could be written, a live
  file with no version line, a filing that fails, a newer version's set not set aside when filed to, the
  numbering and the five kept, no set while the file is read-only, curves and models copied and put back, a model
  and a curve in a newer format left alone, the token, the alert and its lasting through a restart, the old dated
  folders at a later start, nothing done with the data folder overridden or every mount simulated, and the
  installer script without the box.
- Each new test is seen to fail with the behaviour it covers broken.
- By the owner: two installers built on the development computer from the same code, numbered 0.1.14 and 0.1.15,
  unsigned and not released. Install 0.1.14 and change a setting; install 0.1.15 and change another; install
  0.1.14 again and see its own set and the alert; install 0.1.15 again and see its own.

## Left to the builder

- Where in the code the version line is written and the change of version is handled, and how the secrets file
  is reached at that point.
- Whether a save is judged against `LatestSettings`, as today, or against the version folder.
- How the two folders are copied without copying what has not changed, and while a model's points file may be
  being added to.
- How a version folder that was deleted is told from one that was never written.
- The names of the manifest's new fields beyond `sequence`, and the trigger name for a set filed at a change of
  version.
