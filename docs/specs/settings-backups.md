# Settings backups by version (extends settings.md and SPEC.md section 14.1.5)

Owner's instructions, 2026-12-26, from a conversation after the first upgrade test. Not yet built. Read twice
against the code by a reviewer; what the second reading changed is marked "second reading".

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
- Curve and model files are copied as they are. A model file already says which version last wrote it, and that
  is not used here: the version of a set is that of its settings.json.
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
  left as it is. The live `Pec` and `PointingModels` folders are replaced by the set's. The owner's decision,
  2026-12-26, asked with the cost named: a curve captured or a model built under 0.1.15 is not in use under
  0.1.14, and stays in 0.1.15's folder until 0.1.15 runs again. The set stays whole so that the model named in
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
  acknowledged; it goes to the phone once, when first raised; and a second change of version before it is
  acknowledged replaces what is to be said, the log having both.
- The access code itself is in the secrets file and is not touched. If a set has network access on and no code
  is saved, nobody gets in from the network until one is set, as today.

## Formats of curves and models (second reading; included by the owner's decision, 2026-12-26)

The second reading found that the code does not do what pointing-model.md says of formats, and that PEC curves
carry no format number at all:

- A model file whose `schemaVersion` is not 1 is moved to `corrupt\`, with its .bak, and a new empty model is
  made in its place. There are no steps for bringing an older model up to date.
- A curve file has no version, and is written back in this build's shape.

Step 4 hands a newer version's live curves and models to an older build when the settings format is the same.
They are safe in the newer version's folder first, but the older build would then put them aside as damaged.
And the version that first has these rules cannot be changed once it is released. So that version must also:

- leave alone a model file in a format newer than it knows: not loaded, not moved, not written, and said, as the
  specification already asks;
- give curve files a format number, a file without one being the first format, and leave alone one that is newer
  in the same way;
- have the place where a step from an older format to a newer one goes, for each of the two, with the file from
  before kept, though no step exists yet.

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
