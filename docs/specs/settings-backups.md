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
  takes the next number. `Earlier` keeps the five highest numbers, and beside them the sets that are
  kept for good and any whose manifest is damaged: see the departures below. (Added as built.)
- If nothing differs, or only the server's own notes differ (`park.atPark`, `pec.lineage`, `pec.stepOffset`,
  `pec.lineagesEnded`), or only curves and models differ, the newest set is brought up to date in place and keeps
  its number. A night's syncs must not push out the earlier sets.
- A folder's first set is number 1. Numbers are per version and are never used twice. The higher is the newer.
- An earlier set's folder is named by its number alone, with no padding and no date. The date is in its manifest.
- A set is written whole or not at all, but for a curve or model that cannot be read: see the departures below. A
  failure is logged and holds nothing up, as today.
- A newest set in the running version's own folder that cannot be read, or that carries another version's line,
  is not written over. At the next write it moves to `Earlier` under the next number, so that it can be looked
  at, and the new set takes the number after. Where its manifest cannot give its number, the next number is one
  more than the highest in `Earlier`, or 1.
- The running version's own set that was not put in place at a change of version is never brought up to date in place.
  The next write files it in `Earlier`, where it is kept, unless it holds nothing new: see the departures below. (Added
  as built.)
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
again from them. If bringing the set forward fails or is stopped, the next start goes on with it: see the departures
below. (Added as built.)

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
  start sees whether the set went in. It can still be lost in rare cases: see "Known limits" below.
- **An unread notice is listed once**, not once for each start since.
- **It shows as a message in the corner of every page on the computer**, before any other message, until you close it
  or mark it read. The phone hand control shows no notices, as before. A mount's own pages show it too, and it shows
  though messages for warnings are not switched on. It is raised before any page is open, and the message of any other
  alert raised then is not shown: without this you would have seen a count and no words.
- **Closing its message marks it read**, so it is not raised at the next start, and it goes from the other pages.
  Closing the message of any other alert still leaves that alert unread.
- **What a start itself did is what it says**, though the notice's file is held then or still has an earlier text.
- **What changes while that file is held is kept beside it**, in `version-change.later.json`, until the file is free. So
  a notice that you closed meanwhile does not come back.
- **Settings that were put aside are told of at each start until you acknowledge it**, though a stop came first.

**When a set is written**

- **It is read a moment after `LatestSettings`.** The design said "from the same reading". The version's set is read
  from the live files again, just after.
- **Nothing is written when nothing has changed.** So "last saved" in the notice is when something in that set last
  changed, not when that version last ran.
- **Curves and models in the newest set are brought up to date file by file.** A new numbered set is put in place
  whole, but the newest one is not copied again at each save, which could take seconds with many models. A stop part
  way can leave a set with curves or models from two moments. The next write finishes it.
- **A curve or model that cannot be read stops nothing else.** The settings, the sites and the other curves and models
  are kept, and the set keeps the copy it had of that file. The copy counts as a failed one until the file can be read,
  and you are told so once. Filing the live files at a change of version is as strict as before: it fails if anything
  is left out.
- **A new numbered set has from the set before what cannot be reached or read just then**, so it is not lost when that
  set is removed in its turn. A live `Pec` or `PointingModels` folder that is gone altogether is not carried over: it
  takes nothing out of the newest set, but a new numbered set is made without it.
- **A version's own set that was not put back is set apart and kept.** This is so whatever the cause: the set could not
  be put in place, the live files could not be filed first, the set itself was held or damaged, the live settings.json
  was missing or damaged, or it could not be told which version the live files are of. The next write files it in
  `Earlier`, though only curves or models differ, as it may be the only copy of them. It is then never removed by the
  program and is not one of the five. Its manifest has the trigger `not-put-back`, by which it is known. A manifest that
  is damaged is replaced by one that says only that.
- **It is not filed again when nothing in it is new**: when the live files are the same, the curves and models too, or
  when any set that is kept for good has all that it has. The server's own notes, such as whether a mount is parked, do
  not count in the comparison with those sets. What cannot be compared counts as differing. If the server was stopped as
  it was about to file the set, and there proves to be no need to, its manifest no longer says that it is to be kept.
- **A set in `Earlier` whose manifest is damaged, gone or does not say why the set was written is never removed by the
  program**, and is not one of the five, as it cannot be told whether it was one to be kept. An ordinary set stays so
  too, until you delete it.
- **That it is still to be filed is marked on the disk**, in `.set-apart` in the version's folder, so that a later run
  does it if this one keeps nothing. If the mark cannot be written, the set is copied to `Earlier` at once; if that
  fails too, it is noted in `BackupSettings\set-apart.txt`. The mark goes when the set has been filed, or has been put
  back after all.
- **Links in the live folders are followed, but for two kinds.** One leads back to a folder it is in. The other points
  at `BackupSettings`, into it, or at a folder that it is in, such as the data folder: the sets would be copied into
  themselves. For either kind you are told that it is not followed, and why, and to remove it. While it is there this
  version's set is written without it and the copy counts as a failed one, and no change of version files the live
  files, so none puts a set back. Bringing a set forward goes on without it. What the link points at stays as it is. A
  link inside a set is never followed when a set is written, so nothing outside the set is changed or deleted through
  it.
- **More kinds of damage set the newest set aside**: a sites.json that cannot be read or carries another version's
  line, and a manifest with no number. Without this, that folder could never be written again.
- **A set that cannot be written raises the same alert as a failed copy** of the settings, and so does one that lacks
  curves or models that cannot be reached. It clears when both copies are up to date again, with nothing left out.

**The old dated folders**

- **They are removed whenever the version's set has been brought up to date**, after a save too, not only at a start.
- **Only folders named as the program named them are removed**: date, time and reason, such as
  `2026-12-25_193243_startup`. A folder you copied or renamed stays, since a deletion cannot be undone.
- **A copy that 0.1.13 was stopped in the middle of goes with them**: a folder named `.tmp-` and 32 hex digits, with
  nothing in it but settings.json, sites.json and manifest.json. With anything else in it, it stays.

**At a change of version**

- **Live files with no version line are never filed and never replaced.** If their format is newer than this version
  writes, they are read and not written.
- **Nothing is replaced unless the live files were filed first.** Putting a set back deletes the live curves and models.
  The filing waits only for a file that is held, as an antivirus often holds one for a moment, and for about two seconds
  in all. What waiting does not mend, such as a folder that cannot be listed, or a curve or model that Windows does not
  let the program read, fails it at once. It fails if any of the live curves or models cannot be reached.
- **A set with no `Pec` or `PointingModels` folder means that version had none, and the live folder goes.** It was
  filed first, in the other version's set, and is back when that version runs again. Otherwise a curve of one version
  would be in use under another, and be copied into its set. The cost is with a live folder that is absent: that takes
  nothing out of a set (above), so curves you remove by deleting the whole live `Pec` folder come back when that
  version's set is next put back.
- **If this version has a set it could use and cannot put it back, the notice says so.** The next start would not
  try again, and you would not otherwise know that the other version's settings are in use. It gives the place where
  the version's own set is filed, says that it may still be in the version's folder itself, and says that it is kept
  until you delete it. If that set is the same as the settings in use, the notice says so instead, and that nothing is
  missing.
- **When the notice does not tell of a set kept so, a warning does**: where it is, and why it was not put in place. That
  is so when the set is damaged or held, when the settings in use do not say which version wrote them, or when
  settings.json was missing, damaged or held at the start. It is raised only once it is known that the set is kept: at
  the start if the set can be compared then, and otherwise by the write that files it, which may be in a later run. It
  is not raised again at the starts after that.
- **A change left half done by a stop is finished or undone at the next start.** Anything saved in between is put
  aside in a folder in the data folder whose name begins `.gsmounts-kept-`, and the notice names it. If the change
  can be neither finished nor undone, nothing more is changed, and the notice says the files in use may be a mixture
  of two versions.
- **The `.bak` files are put right with the live ones**: put back when the change is undone, and not replaced by an
  older one when a save has made a newer. If a `.bak` is held at the time of the tidying, a later start puts it right,
  also after several changes of version. If one is held while a change is undone, it is kept in a `.gsmounts-kept-`
  folder, and only the log says so, as no settings were put aside.
- **A set with no sites.json leaves the live sites as they are**, as the design says. If those are in a newer format,
  the settings are put back but the sites are still read and not written.
- **A live `Pec` or `PointingModels` folder that is a link becomes an ordinary folder** when a set is put back. What
  the link pointed at is left alone.
- **After you delete a version's folder**, the new folder holds the files that were live as `Earlier\1`, and the set
  brought forward as number 2. The notice says those settings "were restored and are now in use".
- **A set that could not be brought forward, or a start that was stopped in the middle of it, is seen to at the next
  start**, and at each one after that until it is done or another version has run. If the live files have changed since
  they were filed, they are filed again first, so the numbers can then be higher. Each time it cannot be done
  the notice says so, that the settings in use are unchanged, and that it will be tried again. If another version's
  folder cannot be read just then, the deleted folder is not forgotten. A curve or model that is held is waited for, for
  about two seconds, as when the live files are filed, and one that may not be read is not waited for.
- **Tries that fail do not fill `Earlier` with copies.** The live files are kept for good again only if they have
  something that no set kept for good has. If only the server's own notes differ, they are filed as an ordinary set, one
  of the five. The set that waits to be put in place is not kept there a second time.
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
- **What cannot be written to a pointing model just now is kept and written later**: a sync, or a change to a model. If
  it still cannot be written when the mount disconnects, a notice says what was lost.
- **A rename, delete, undo or other request about a pointing model that is refused says why on the page**, and one that
  is stopped part way does not part a model from its syncs.
- **A pointing model that is held when the mount connects is not replaced by a new, empty one.** Another model is used
  and named, or the mount connects without the pointing model.
- **What is said of a newer PEC curve file follows the disk.** One that is removed while the server runs is forgotten
  and its name is free; one that is put back is named again.
- The detail of these four is in [pointing-model.md](pointing-model.md), section 10.3, and [pec.md](pec.md).

**Versions and the version line**

- **A number with a leading zero is not a version** (`0.1.014`). The program never writes one, and two folders would
  otherwise be the same version.
- **A file that does not exist is not created only to carry the version line.**
- **Writing the line at a start is an ordinary save.** If it cannot be written, the usual warning that the file could
  not be written shows at that start.

**The settings and sites files**

- **When a load leaves out something you wrote, the file as it was is kept first**, as
  `settings.dropped-<date>-<time>.json` (`sites.dropped-...` for sites.json), and the warning names it. That is so for a
  mount entry with a repeated or impossible number, one that is reset whole to defaults, and mounts or sites that are
  not a list. Until it can be kept, the settings are not saved. A single value that is reset is only said in its
  warning, with the value it had.
- **No value in settings.json or sites.json can stop the server starting.** A number too large to read is reset alone. A
  file that cannot be read for any other reason is a damaged one: it is renamed, and the newest `.bak` or the defaults
  are used. A damaged file in a newer format is left in place, and nothing is saved over it, if its format number can
  still be read: the number has to come before the damage. The mounts and sites of a good backup are used meanwhile, or
  the defaults if there is none. A damaged `.bak` of that kind is not written over either: if another backup is used, or
  the defaults, nothing is saved in that run, and the warning says so and, unless a program holds another backup,
  how to save changes again. That is so of `settings.json.bak` and `sites.json.bak` only: no save writes over a copy
  from before an upgrade, so a damaged `settings.v<n>.bak` of a newer version does not stop saving.
- **The copy made before an upgrade is on the disk whole before the file is replaced.** If `settings.v<n>.bak` cannot be
  written, the settings are used as they are, in memory; nothing is saved in that run, and the warning names the copy.
  An older `.bak` that is recovered from is copied in the same way. A copy of that name that is already there is
  replaced, without judging which of the two is the better: the new one is always of a file that could be read, and the
  earlier settings are in the versions' sets.

### Marks the program keeps for itself

You may leave all of these alone. Do not copy them into a set, or with a set when you put one back by hand.

In a version's folder in `BackupSettings`:

- `.set-apart`: the newest set was not put in place, and the next write is to file it in `Earlier` and keep it. It goes
  when that is done, when nothing in the set proves to be new, or when it has been put in place after all.
- `.bring-forward`: the newest set was brought forward from another version after you deleted the folder, and is still
  to be put in place. It goes when it is, or when another version has run.
- `.brought-forward`: beside the one above when that cannot be deleted, to say that it is done with.

In `BackupSettings` itself:

- `written.txt`: the version folders that have been written, by which one you deleted is told from one never made.
- `set-apart.txt`: does the work of `.set-apart` for a version whose mark could not be written, if the set could not be
  copied to `Earlier` either. A version's line goes when its set has been seen to, and the file with its last line.

In the data folder:

- `version-change.json`: what the notice has to say. It goes when you acknowledge the notice, unless the saved ntfy
  token is still to be removed.
- `version-change.later.json`: what changed while that file was held or could not be written. It is made part of it, and
  goes, as soon as that can be done.
- `.gsmounts-put-...`: the work folder of a set being put in place. It goes when the set is in place, or the change has
  been undone and nothing was saved meanwhile. After a stop, or with a file held, it stays until a later start.
- `.gsmounts-kept-...`: what was saved while a change of version was half done, or a `.bak` that could not be put back.
  The program never removes it. You can delete it once you have what you want from it.
- `.told`, an empty file in such a folder: you have acknowledged being told of it, or no settings that were saved
  meanwhile are in it, only a `.bak`. It stays as long as the folder does.
- `settings.dropped-<date>-<time>.json` and `sites.dropped-<date>-<time>.json`: the file as it was before something in
  it was left out. The program never removes one. You can delete it when you no longer want it.

## Known limits

These are limits, and not faults that wait to be mended. Most need two faults at once, a stop at one instant or a state
that only an older version leaves, or turn on something that cannot be known. None loses a file.

- A curve or model that another program holds for longer than about two seconds puts bringing a set forward off to the
  next start. Nothing is lost, and the notice says so.
- While Windows refuses access to a live curve or model, a change of version cannot file the live files, and they stay
  in use. A set cannot be brought forward either until it can be read.
- A live curve or model that is waiting to be deleted while another program still has it open is taken for one that
  Windows refuses access to, and is not waited for. At a change of version in that moment this version's own set is not
  put back, and the next start does not try again: the other version's settings stay in use. The notice says so, and
  that the set is kept, and where. Nothing is lost.
- A settings.json or sites.json of a newer version that is damaged before the place where it gives its format number is
  taken for an ordinary damaged file and renamed. The file is kept.
- If the server is killed, or the power goes, within a quarter of a second of your acknowledging the notice, it is shown
  once more at the next start. Two faults at once, a stop and a held file, can still lose or repeat the notice.
- If the server is killed in the instant between filing a set that is kept for good and raising the warning of it, the
  warning is not shown. The set is in `Earlier` and is kept, and the log usually says so.
- If a settings.json of a newer version is damaged but can still say which version wrote it, and this version's own set
  is not put back, the notice can say that the settings of the newer version are in use. The alert says, rightly, that
  the contents come from `settings.json.bak`.
- A newer PEC curve file that is made usable while the server runs is named in the alert until a curve is next saved,
  renamed, imported or deleted, or the server is started again.
- The reasons the server gives when it refuses to rename, delete, copy or choose a pointing model are in English in
  every language, as those of a refused import are.
- After a stop part way through the delete of a pointing model, a spare copy of its points log can stay in the `deleted`
  folder for good. One can stay in the mount's own folder too, and a new model of that name is then called "Mine (2)".
  Nothing is lost.
- If 0.1.13 or earlier was stopped part way through the undo of a deleted pointing model, and there is a copy of that
  model, a second undo brings it back without its syncs, and only the log says so. They are still in the points log it
  left, which the log names, and in the copy.
- When a mount connects again while its pointing model is still busy or starting, the number of lost syncs in the alert
  can be too high: if the model they were for was made on another mount, or if the mount had just been switched on and
  the model was still starting. The model's files had not been read, so it cannot be known.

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
- Added with the mending of the small faults: a stop at every step of putting a set in place and of bringing one
  forward, the `.bak` files after each, a curve that cannot be read, a link to the sets, a mark that cannot be written,
  a filing that waits no longer than it should, and a bad value in every place of settings.json and sites.json.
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
