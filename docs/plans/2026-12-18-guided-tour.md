# Guided Tours Implementation Plan

**Goal:** A Tour button in the top bar that walks through a page: the page is dimmed, one part is lit, and a card says what the part is for. Optionally the steps are read aloud. The whole feature can be switched off in the server settings (default on).

**Architecture:** `TourSteps` (WebUI) lists the steps of each tour by CSS selector and a text key. `TourButton` (a layout component) chooses the page's tour, gives the browser the steps already in the page's language, and speaks through the server's `ISpeech`. `wwwroot/tour.js` draws and runs the tour; `tour.css` styles it with the theme's own colours. The setting is `ServerSettings.GuidedTours`.

**Scope of this slice:** the setting, the window tour (top bar and menu), the Overview tour (the window, then its own parts) and a mount's Main tab tour, in all five languages. Other tabs and pages have the window tour until they have their own.

## Global Constraints

- A tour is read-only. While it is open `.shell` is `inert`, so nothing under it can be pressed, tabbed to or read out; a tour never connects or moves a mount.
- Switched off in the server settings: no Tour button, no offer, no way to start a tour.
- Every new string is in all five resx files. The button and offer are in the header and the settings checkbox is in a `FieldHelp`.
- Colours are the theme's variables only, so night stays red.
- Help stays last in the header, with the version before it; the Tour button is between them.
- The running app holds build outputs: build and test in a fresh copy under the scratchpad.
- Do not commit or push unless the owner asks.
- Record any departure from this plan in this file.

## Differences from the first proposal

1. **Read aloud uses the server's voice**, not the browser's: `ISpeech.Say` with the computer's usual voice at full volume, and only while "Voice on for all mounts" is on. Sound comes from the PC the server runs on, so it is not heard on a phone viewing the pages over the network.
2. **`ISpeech.Silence()` added** (a default no-op; `WindowsSpeech` cancels everything), so Skip, Finish and turning Read aloud off stop the voice. There was no way to stop speech before.
3. **The window tour is not a tour of its own on the Overview page**: it is the first five steps of the Overview tour. Pages without a tour of their own (other tabs, Setup, Sites, Settings, Logs, Notices) get the window tour alone.
4. **The offer is made once ever** in a browser (`gsm-tour-offered` in local storage), not once per page: the owner asked that it not appear on each page. After that only the Tour button remains. The first design was one offer per tour.
5. **German uses "Rundgang"** for tour. The word "Tour" is the same as English, and the German file was already at the limit of texts identical to English that `LanguageTests` allows.
6. **Translations are mine**, not a translator's. They use each language's own existing words for tabs, menus and buttons (looked up from the resx files).
7. **The settings checkbox sits in the Server settings card beside the voice switch**, not in a card of its own.

## Topic tours (added after the first slice)

The Tour button now opens a small menu: **This page** (the page's tour, as before) and each topic. The first topic is **How to use the phone**, five steps that go from a mount's Setup tab (Phone access, then its QR code) to the Settings page (network access and PIN, the trust-this-server code, Phone alerts). A topic's step names the page it is on; `tour.js` asks the server (`Go`) to navigate and carries on when the page has been drawn (`arrive`), in either direction.

8. **The Tour button opens a menu** instead of starting the page's tour directly. The offer's "Show me" still starts the page's tour.
9. **The phone topic uses the mount the reader is on, else mount 1.** If mount 1 does not exist its steps are passed over.
10. **A step that is passed over is not counted**, so "Step 2 of 4" never counts what was not shown. Steps on another page are counted until reached.
11. **Parts are lit by their card, not their checkbox**: a collapsed card hides its checkboxes. The Phone access step lights the "Visible tabs" card, which holds it.
12. **"How to use the phone" covers both** the phone's hand control (access, QR code, PIN, trust) and phone alerts. The owner's words were only "How to use the phone".

13. **A voice for the tours** (`ServerSettings.TourVoice`, a "Tour voice" drop-down beside the Guided tours checkbox, listing the installed voices; empty is the computer's usual one). It is the voice of the tours' read aloud only. `VoiceTests.The_pages_have_the_options` used to say the server page lists no voice names; it now says the names are only in the tour voice list, and that the page still has no volume or test button.

14. **The phone topic goes to the real hand control page** (`hc/{slot}`), which has its own layout with no top bar. A tour that crosses into or out of that layout is handed to the Tour button of the new layout (a hidden one, in `HandControlLayout`): `gsmTour.resume`. The tour holds `.hc-page` still, as it does `.shell`, so the real move pad cannot be pressed during a tour.
15. **The setup wizard has a guide, not a tour**: a card for the step shown (`TourWizardCoach{Step}`), with the step's part ringed, that moves on with the steps. Unlike a tour it dims nothing and holds nothing still, since the page is being filled in. "Got it" hides it until the next step; "Hide guide" until the wizard is left. It has its own switch, **Wizard guide**, beside Guided tours, and is off when Guided tours is off. It reads aloud only if the tours' Read aloud is on. The Back button shows the card again for the step it returns to.
16. **The quick start window points to the Tour button** with one line under its five steps (not a sixth step: a test holds five), only while guided tours are on.

17. **A "The server's tray icon" topic** (`Tray`): five steps about the GreenSwamp Mounts icon in the Windows tray and its right-click menu (the icon, the menu, Stop All Movement, opening the pages, Support and Exit). The tray is not on any page, so these steps have **no selector**: `tour.js` shows such a step as a card in the middle of the dimmed page (a zero-size spot whose shadow dims it all, no ring), and the card may carry a picture (`TourStep.Image`). The first step shows the server's icon (`greenswamp.ico`), the second the owner's own screenshot of the real menu (`wwwroot/images/tray-menu.jpg`, from `GS_Mounts_Tray1.jpg`). Only this icon is covered, not other tray items or Windows' tray in general. The menu entries are named as each language's tray names them.
18. **The tray text is mine in German, French, Italian and Chinese**, as with the other tours.

19. **A "How the log files work" topic** (`Logs`): seven steps on the files and folders in `Documents\GS.Mounts`: where they are and how long they are kept, the folder of each mount and `ServerLogs`, the session log, the error log, the monitor and chart logs, the copies of the settings (`LatestSettings`, `BackupSettings`) and the support package. Like the tray topic its steps light no part: each is a centred card, and all show the owner's Explorer screenshot of the folder (`wwwroot/images/log-folder.jpg`, from `GS_Mounts_Logs1.jpg`). What each file holds was read from the code (`LogFiles`, `MountMonitor`), not from memory. The chart logs are described only as "the numbers behind the charts".
20. **The logs text is mine in German, French, Italian and Chinese**, using each language's own names for the settings it mentions.

21. **A "How notices work" topic** (`Notices`): nine steps. The badge in the top bar, then (on `notices`) the Unread/All tabs, the two filter lists, a card on reading a notice (no part to light: it is there to read even when the list is empty), a mount's group of notices, "Mark all read", "Export CSV"; then (on `settings`) the card that chooses pop-ups and Windows notifications, and a card with the tray menu's screenshot on its Notices entry and the tray icon's marks. Steps whose part is not there (no badge, no notices) are passed over as usual. The words are each language's own names for the buttons and settings.
22. **The notices text is mine in German, French, Italian and Chinese**.

23. **The card on reading a notice shows an example notice** (`TourStep.Sample`), since the list is often empty. It is drawn by `tour.js` in the card, labelled "Example", from the words the Notices page uses (severity, time, ×3, Ended, and the three actions). A made-up notice is **not** put in the real list: the tray, the badge and the phone alerts would take it for a real one.

24. **A "How the Logs page works" topic** (`LogsPage`): nine steps on the Logs page: the source, the slot, devices, category and types filters, Live view, Live view to file, the Monitor button and its dialog, and the table of lines. The parts are lit by marks added to the page (`data-filter` on each filter in `MultiPick`, `data-live` on the two heading boxes). The page test holds only the marks the test page draws.

25. **A "How the Settings page works" topic** (`SettingsPage`): eight steps: the open-all and close-all buttons, then each card (server, notices/voice/beeps/clock/tray, updates, phone alerts, gamepad, ASCOM registrations) and the row that saves, imports and exports. The gamepad card is only on a computer that has one, so its step is passed over otherwise.

26. **Topics for the Charts, Stats, Snap, 3D Model and PEC tabs** (`ChartsTab` 5 steps, `StatsTab` 2, `SnapTab` 4, `ModelTab` 5, `PecTab` 8). Each tab is its own topic, not one tour of the mount's tabs, because a topic stays on one tab. Their first step names the tab as its page (`mount/{slot}?tab=charts`, and so on).

27. **The tour tells a mount's tabs apart** (`TourSteps.Place`). The tabs share one path and differ only in `?tab=`, and the tour compared pages by path alone, so a topic could not have gone to a tab, or from one tab to another. Pages are now compared by path plus the tab (the main tab counts as the mount itself). `TourSteps.Normal` is unchanged and still drops the query. `PageOf` and the Tour button's idea of where the page is now use `Place`. The test that every page a topic goes to is a real route now ignores the query. This replaces item 3's rule only for these tabs: other pages without a tour of their own still get the window tour alone.

28. **Parts the tours light were marked where there was no hook**: `pec-curve-part` and `pec-models-part` on the PEC card, and the `data-filter` and `data-live` marks on the Logs page. A test for each tab and page checks that the markup still has what its steps light.

29. **The tab topics need a connected mount.** The Charts, Snap, 3D Model, PEC and Stats tabs are shown only for a connected mount, so with no mount connected their steps find nothing to light and are passed over. The options on the back of a card (charts, snap, 3D, PEC) are described in one step each, not lit one by one, because they are hidden until the card is turned over.

30. **The texts are mine in German, French, Italian and Chinese**, using each language's own labels for the buttons they name (looked up from the resx files). Where a step title came out the same as English in a language, it was reworded, since the language test caps identical texts.

31. **The Setup tour is "SetupPage" and goes through every card of a mount's Setup page** (16 steps: the card buttons, the 14 cards, the save row), on page `mount/{slot}/setup`. A test checks that the steps match the page's cards in order, so a new card without a step fails it. The text for each card was written from the labels the card holds, not from a spec.

32. **The Sites tour is "SitesPage" (10 steps).** The form's steps (GPS, name and place, horizon, points, import and export, save) light parts that exist only while Add or Edit has the form open, so they are passed over while it is closed. A step with no selector says so. Three classes were added to Sites.razor for it: `sites-add`, `site-gps` and `site-save`. The step on the GPS button has the title "GPS" in every language, so it is on the language test's list of words that stay the same.

33. **The phone topic was put in the order things must be done (2026-12-25, release 0.1.13).** It began at a mount's Setup tab (Phone access, then its code) and came to network access, the PIN and the restart only after the phone's own page. A mount's code is not on its Setup page until the server has been restarted with network access on, and a step whose part is absent is passed over without a word, so a reader who had not yet restarted was shown no code and not told why. The order is now: network access and PIN (with the restart), the trust-this-server code, Phone access, its code, the phone's own page, Phone alerts. The first step says to start there and that nothing for the phone shows until the restart; the Phone access step says when the code appears. The owner asked on trying it: "when do the bar codes show after checking the pin setup?"

## Not done in this slice

- ~~Tours for the Setup tab and for the Sites page.~~ Built 2026-12-19 (see 31 and 32).
- A full tour that chains pages and pop-out windows.
- Reading the tour aloud in the browser for people viewing from a phone.
- The phone topic checked on a real mount: in a browser test with stand-in parts the menu, the jump from page to page and back, the counter and Esc all worked, but the Setup and Phone alerts cards are not in that test host, so the five real steps have not been seen.
- Seeing it on screen: only the server side, the strings and the markup are tested. The lit part, the card's position and the speech have not been looked at or heard.
