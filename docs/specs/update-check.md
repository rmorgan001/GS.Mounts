# GS.Mounts update check

Written by Rob Morgan, 17 December 2026. Amendments and rulings made while building are marked **Changed** or **Ruling**
and gathered at the end.

## Purpose and scope

Once a day, GS.Mounts checks whether a newer release exists and, if so, says so on the **Overview** page.

- **In scope:** one background check a day (and a manual "Check now"), a button on the Overview page next to the wizard
  button, a popover with the new version and a link to its release page, and a way to skip a version.
- **Out of scope:** downloading or installing anything. The user downloads the Inno Setup installer from the release page and
  runs it themselves.
- **Never blocks:** the check runs after the COM LocalServer and the UI are up, never delays mount connections, and never
  shows a modal. A failed check is silent apart from a log line.

## Where versions come from

The source of truth is the GitHub Releases of the public repository `rmorgan001/GS.Mounts`; there is no separate update
server.

| Item | Rule |
|---|---|
| Endpoint | `GET https://api.github.com/repos/rmorgan001/GS.Mounts/releases?per_page=100` (held in a constant in the build), and the pages after it that the answer's `Link: …; rel="next"` header names, ten pages (1,000 releases) at most |
| Other addresses | A redirect (301, 302, 307, 308) or a next page is followed only over `https` to `api.github.com` or `github.com`, five redirects at most; GitHub redirects a renamed repository. Anything else is a failed check, and nothing is sent there |
| Headers | `Accept: application/vnd.github+json`, `User-Agent: GS.Mounts/<version>`, `If-None-Match: <cached ETag>`; no token |
| Which releases count | Published, not draft. Pre-releases only when "Include pre-releases" is on |
| Pre-release | A release GitHub flags as a pre-release, or one whose version has a pre-release label (`1.5.0-beta.2`). The flag is what counts here: every tagged build has a plain number and is flagged |
| Version of a release | Its tag: an optional leading `v`, then three numbers `X.Y.Z`, optionally a fourth, optionally a pre-release label and build metadata, with nothing before or after (`1.4.0`, `v1.5.0-beta.2`, `0.1.04`, `1.2.3.4`). Leading zeros are read (`0.1.04` is 0.1.4) |
| Tags that do not parse | Ignored, with a log line: `latest-nightly`, `v2026`, `2026.12`, `v1`, `vv0.1.8`, `v0.1.8-`, a tag with a space in or round it |
| Running version | `AssemblyInformationalVersion` of the GS.Mounts host, build metadata (`+sha`) dropped. It is held to the form of a tag without the `v`; one that is not (`2026`, `1.2`, a space round it) is logged, and nothing is ever asked |
| "Newer" | The highest counted release whose SemVer is greater than the running version and which was not skipped; pre-release ordering per SemVer (`1.5.0-beta.2` < `1.5.0`) |
| Release page link | The release's `html_url`, when it is `https`, on `github.com` and under this repository (`/rmorgan001/GS.Mounts/`, case ignored); otherwise no link is shown |
| Installer name (for the popover) | The first asset ending in `.exe`; shown as text only, never downloaded |

A developer build skips the check entirely, so debugging in Visual Studio never shows the button (see Rulings).

## Daily check

GS.Mounts calls GitHub at most once every 24 hours: 30 s after startup if a day has passed since the last check, then every
24 hours while it keeps running. Each check takes at most 10 s.

1. Wait 30 s after the host has started, so COM registration, mount connections and the first UI load are not competing with it.
2. Skip if the check is turned off in Settings, or if GitHub answered less than 24 hours ago; in that case use the
   cached result.
3. Call the endpoint with a 10 s timeout and the cached ETag.
4. `304 Not Modified`: reuse the cached release list. `200`: parse, follow to the next page while there is one, then
   cache the list, the ETag and the time. A list of more than one page is cached without its ETag and asked for
   whole the next day, since the first page unchanged would not say that a later one is.
5. Of the counted releases newer than the running version, pick the newest that was not skipped.
6. Publish the result to the UI.

**Failures** (no network, DNS, timeout, 403/429 rate limit, bad JSON): log one line at Information level, keep any cached
result, show no error in the UI. A refusal or a bad answer counts as the day's check; when GitHub could not be reached,
it is tried again at the next hourly look.

**Rate limits:** unauthenticated GitHub API calls allow 60 per hour per IP address. At most one call a day keeps GS.Mounts far
below that. ETags save bandwidth but not quota: without a token a 304 still counts.

**Cache:** a small JSON file beside the other settings (`update-check.json`): last check time, ETag, the release list it saw
(each with whether it is a pre-release), and the skipped versions. Written atomically (temp file and rename). A file
written by an earlier version is read: its one skipped version is kept, and a version with a pre-release label is a
pre-release whatever the file says. If any release in the file cannot be read, it is dropped, the ETag and the time of
the last check are forgotten, and the list is asked for afresh at the next check, since a list with a piece missing is
not the list the ETag names.

## The Overview page

**Changed:** the update check is on the Overview page only. There is no icon in the top bar.

The Overview has the wizard button at the top. **Changed:** the top of the Overview is now a row of three buttons, each with an
icon that matches it: the wizard (a wand), the update check (an arrow into a tray) and **Create support package** (a box).
The support package button does what the one in Server Settings does (`ISupport.CreatePackage`, disabled when it cannot copy,
with the same tip and the same "Support package written to ..." line); the one in Server Settings stays. The update check
sits between them:

| State | Overview shows |
|---|---|
| Up to date, or the check failed | The "Check for updates" button only |
| Check turned off | Neither button |
| Developer build | The "Check for updates" button, **disabled**, with the tip "Updates are not checked in a developer build." |
| Newer release | "Update available: 1.5.0" beside the button, with an accent dot |
| Newer release that is a pre-release | Same, no dot, tooltip "Pre-release available" |

- Tooltip: "GS.Mounts 1.5.0 is available (you have 1.4.2)".
- Clicking "Update available" opens a popover anchored to it:
  - Title "Update available: 1.5.0", the release date, and a "Pre-release" tag when it is one.
  - The release name and the first 10 lines of its release notes as plain text (Markdown stripped), with "More..." if longer.
  - The installer file name, if an `.exe` asset exists.
  - Buttons: **Open release page** (opens `html_url` in a new browser tab), **Skip this version**, **Close**.
- "Check for updates" ignores the once-a-day limit, runs the check at once and updates the button.
- **Skip this version** skips exactly that version, and no other. The newest remaining release that is newer than the
  running version and allowed by "Include pre-releases" is then offered, whether it is older or newer than the skipped
  one; so a skipped pre-release never hides an older full release, with "Include pre-releases" on or off. If nothing
  remains, the button is hidden until a release that was not skipped appears. Each version skipped stays skipped until
  **Clear**. Saved in the cache file, so it survives restarts.
- Mounts running: the popover adds one line, "Park and disconnect all mounts before installing", when any slot has a connected
  client.
- The phone pages (`/hc`) never show it.

## Settings

A small "Updates" group in Server Settings, stored in the existing settings JSON.

| Setting | Default | Notes |
|---|---|---|
| Check for updates daily | On | Off = no network call at all, button never shown |
| Include pre-releases | Off | On = betas and release candidates count as newer |
| Skipped version | (none) | Shown read-only with a Clear button; when several were skipped, all of them (`0.1.8, 0.1.7`), and Clear clears them all |
| Last checked | none | Time and result ("Up to date", "1.5.0 available", "Failed: timeout") |

## Implementation notes

- `UpdateCheckService`: waits 30 s, checks if 24 hours have passed since the last answer, then looks again every hour; exposes `CheckNowAsync()` for the Overview button.
- HTTP: an `HttpClient` with a 10 s timeout and the headers above. No token is stored or sent.
- Versions: NuGet.Versioning (`NuGetVersion`, which orders pre-releases correctly and also reads 0.1.04 and 1.2.3.4). A
  tag is first held to the form in the table above, since `NuGetVersion` alone also reads `2026`, `1.2` and a tag with
  spaces round it. The running version is parsed once at startup.
- State: an `UpdateState` (Status, LatestVersion, IsPreRelease, PublishedAt, HtmlUrl, Notes, InstallerName, LastChecked,
  LastError) with a `Changed` event; the Overview subscribes, so every open page updates when a check finishes.
- Release notes are rendered as plain text only, never as HTML, since release text comes from the network.
- Logging: one line per check through the existing session log: result, HTTP status, time taken, and `X-RateLimit-Remaining`.
- No auto-download: nothing in the service writes to disk except the cache file, and nothing launches a process.
- Release side: releases need tags in `vMAJOR.MINOR.PATCH[-pre]` form and the code-signed installer attached as an `.exe`
  asset; the check depends on that naming. The build workflow already publishes tags that way, as pre-releases, to be
  promoted by hand.

## Acceptance tests

Use a test repository or a mocked endpoint so tags can be created freely.

- [ ] Running 1.4.2, latest release 1.5.0: the button appears about 30 s after startup; tooltip shows both versions.
- [ ] Running 1.5.0, latest 1.5.0: no "Update available".
- [ ] Latest is 1.6.0-beta.1, pre-releases off: nothing. Turn pre-releases on, Check now: the button, without the dot.
- [ ] Draft release 1.7.0 exists: ignored.
- [ ] Tag `latest-nightly` (not SemVer): ignored, one log line.
- [ ] Skip 1.5.0: gone, still gone after restart. Publish 1.5.1: it returns.
- [ ] Running 0.1.6, pre-releases on, 0.1.8 flagged pre-release and 0.1.7 full: 0.1.8 is offered. Skip it: 0.1.7 is
  offered, and still is with pre-releases off. Skip that too: nothing, and 0.1.8 does not come back.
- [ ] Tags `v2026`, `2026.12`, `v1`: ignored, one log line each.
- [ ] Network unplugged at startup: nothing, no error in the UI, one log line, mounts connect normally.
- [ ] Endpoint returns 403 rate limited: same as no network.
- [ ] Restart three times in one day: only the first startup calls GitHub. Leave it running 25 hours: exactly one more check runs.
- [ ] Settings: check turned off: no request leaves the PC (confirm with a proxy or Fiddler).
- [ ] Two browsers open, Check now in one: the button appears in both without reload.
- [ ] Release notes containing `<script>`: shown as plain text.
- [ ] Debug build in Visual Studio: no check, no button.
- [ ] Popover with a connected mount: shows "Park and disconnect all mounts before installing".

## Changed after the review of 2026-12-23

- The list asked for is 100 releases, not 10, so that a full release behind many pre-releases is seen. An answer over
  5 MB is refused.
- Versions with a leading zero or four parts are read. Releases are numbered without leading zeros from 0.1.4, as 0.1.3
  cannot read them.
- A change of the Updates settings is followed at once.
- A skipped pre-release does not hide an older full release.
- A cache or settings file with wrong content is set aside; release names are cut to 200 characters and notes to 1,500
  shown.

## Changed after the fix reviews of 2026-12-24

- A release is a pre-release if GitHub flags it or its version has a label. Before, a skipped release was judged by its
  version text alone, so skipping a flagged pre-release with a plain number (as every build here is) hid older full
  releases.
- Skipping applies to exactly the version skipped, and every skipped version is kept, not only the last. Before, only
  the single newest release was ever considered, so a skipped newest release left an older one unoffered.
- A tag is a version only with at least three numbers. Before, `v2026` or `v1` was offered to every install as 2026.0.0
  or 1.0.0.
- A cache file from which an entry had to be dropped forgets its ETag and is fetched afresh.
- The release page is made a link only when it is under this repository on GitHub.

## Changed after the low findings of 2026-12-24

- Pages after the first hundred releases are read (`Link`, `rel="next"`), up to ten. GitHub lists releases newest
  first in practice, though its API reference does not promise an order; as every build here is flagged a pre-release,
  a full release more than a hundred releases back was not seen by an install with pre-releases off. Reading every
  page also means the order no longer matters, up to a thousand releases. All pages share the one 10 s limit.
- The checker's client follows no redirect by itself; the checker follows one only to GitHub over https. Before, a
  redirect was followed to any https host, with the User-Agent and ETag.
- The running version is held to the form of a tag. Before, a build numbered `2026` or `1.2` asked every day and was
  always told it was up to date, and a version with a space round it made every check throw.

## Rulings and changes made while building

- **Changed (by Rob):** the check is on the Overview page, beside the wizard button, and nowhere else. The top-bar icon of the
  first draft is gone.
- **Ruling: developer build.** The first draft skipped builds ending in `-dev`. This app's builds are `0.1.0+<sha>` even in
  Visual Studio, so that rule would never skip one. A build is a developer build when it is built in the Debug configuration,
  when a debugger is attached, or when its version ends in `-dev`.
- **Changed (by Rob):** in a developer build the "Check for updates" button is shown disabled, with the reason as its tip, so it
  is known to be there. The first draft showed nothing. The check itself still never runs in a developer build.
- **Added (by Rob):** the Overview row has two more buttons after the support package: "GreenSwamp website" (link to https://greenswamp.org,
  new tab, `noopener noreferrer`, globe icon) and "Quick start guide" (flag icon; opens a window of its own at `/quickstart`, like the gauges window, so it stays open beside the work; five steps: wizard,
  site and home position, Connect, choose the ASCOM telescope, park and disconnect). Neither sends anything anywhere until clicked.
- **Ruling: no `BackgroundService`.** The server builds its services by hand (as for phone alerts) and has no generic host, so
  `UpdateCheckService` is a plain class with a `PeriodicTimer`, made and disposed in `Server.cs`.
- **Ruling: LAN browsers.** Since stage 1 of the hand control a browser on the network may open only the `/hc` pages, so only
  browsers on this computer see the Overview. "Two browsers" means two windows here.
- **Ruling: pre-releases.** Every tagged build is a pre-release until promoted by hand, so with "Include pre-releases" off
  nobody is told of an update until it is promoted. That is intended; Off stays the default.
- **Changed (by Rob):** a "Create support package" button is on the Overview beside the update check, and the three buttons at
  the top of the Overview have icons that match them. The Server Settings button stays.
- **Ruling: SemVer.** NuGet.Versioning (MIT), which the first draft allowed, in place of a comparer of our own.
