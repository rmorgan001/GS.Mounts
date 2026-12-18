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
6. **Translations are mine**, not a translator's. They use each language's own existing words for tabs, menus and buttons (looked up from the resx files), but the sentences need a native reader's review.
7. **The settings checkbox sits in the Server settings card beside the voice switch**, not in a card of its own.

## Not done in this slice

- Tours for the Charts, Snap, 3D Model, PEC, Setup and Stats tabs, and for Sites, Settings, Logs and Notices.
- A full tour that chains pages and pop-out windows.
- Reading the tour aloud in the browser for people viewing from a phone.
- Seeing it on screen: only the server side, the strings and the markup are tested. The lit part, the card's position and the speech have not been looked at or heard.
