# Notices from pop-out windows

Short design, 2026-12-04. Status: approved by the owner, 2026-12-04.

## Intent

Clicking the notice button in a pop-out window covered the actions: the notices panel is as wide as a narrow window.
A pop-out's controls must stay in view, and the notices show in the main window.

**Not wanted:** moving the main window off the page it is on; changing how notices work in the main window.

## Approaches

| | Approach | Trade-off | |
|---|---|---|---|
| A | Open the notices panel in the main window | Keeps the main window's page; the panel has less room than the page | **Chosen by the owner** |
| B | Send the main window to the Notices page | Full width, details and export; loses the main window's place | |

## Behaviour

- Applies to every window with the floating notice button (`HelpLayout`): hand control, actions, coordinates, charts,
  3D view, snap ports and help.
- The badge and its counts stay in the pop-out. Clicking it sends the window that opened the pop-out to the Notices
  page: since `notices.md` took the panel away, the badge has none to open, so "not wanted: moving the main window"
  above no longer holds. It does so whether or not that window shows a badge of its own (2026-12-24): each mount
  chooses which levels its pages show, so a mount's page may have no badge while a pop-out has one.
- The corner messages stay in the pop-out. Their "more" button does what the badge does.

## Constraints and what is left to the builder

- A new window must be opened directly from the click in the browser, not after a trip to the server, or the browser may
  block it as a pop-up. So the click is expected to be handled in script (`theme.js`).
- How the pop-out tells the main window is the builder's choice.
- The help's Notices section says what a pop-out's button does, in all five languages.

## Checks

- Automated: a pop-out's button is handled in script, so that no window it opens is blocked.
- In a real browser: the Notices page shows in the main window; the pop-out is unchanged; the fallback with the main window closed;
  whether the main window comes to the front.
