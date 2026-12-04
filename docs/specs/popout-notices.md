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
- The badge and its counts stay in the pop-out. Clicking it no longer opens a panel there. It opens the panel in the
  window that opened the pop-out, or leaves it open if it already is.
- The corner messages stay in the pop-out. Their "more" button does what the badge does.
- With no main window to use (closed, gone to another site, or the pop-out's address opened directly), the Notices page
  opens in a full-size window. Further clicks reuse that window.
- The main window is asked to come to the front. A browser may refuse, leaving it behind the pop-out.

## Constraints and what is left to the builder

- A new window must be opened directly from the click in the browser, not after a trip to the server, or the browser may
  block it as a pop-up. So the click is expected to be handled in script (`theme.js`).
- How the pop-out tells the main window to open its panel is the builder's choice.
- The help's Notices section says what a pop-out's button does, in all five languages.

## Checks

- Automated: a pop-out's button no longer draws its own panel; the main window's still does.
- In a real browser: panel opens in the main window; the pop-out is unchanged; the fallback with the main window closed;
  whether the main window comes to the front.
