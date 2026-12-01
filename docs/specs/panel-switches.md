# Switching sections on and off

Date: 2026-11-30. Status: built, for the owner to try.

From the owner's text "Switch sections on/off". The owner first had folding panels built, removed them, and then chose
on/off only: no folding, no summaries, no Collapse all.

Narrowed by the owner after trying it (2026-11-30):

- The actions, hand control, gauges and 3D model can be switched off; everything else always shows. (The owner added
  the actions and hand control on 2026-12-01, though they hold stop buttons: STOP ALL stays at the top of every page.)
- Switching the hand control off stops what its buttons set moving.
- The "Show" bar sits above the cards of the Main tab, and on no other tab. The 3D model's own tab always shows it.
- Off, a panel is not rendered: the 3D viewer is disposed and the gauges are drawn no more.
- No "Use this layout for all mounts" button (removed by the owner): each mount is chosen for itself.
- Kept by each browser, `gsmounts.panels.{slot}.{panelId}`, "Expanded" or "Off". If storage fails all are on, except
  the 3D model on a window narrower than 900 pixels.
- The coordinates bar writes each name in front of its figure.

## Limits

- On a narrow window with nothing kept, the 3D viewer starts and is disposed once the browser has answered.
- Windows broken out of the page always show their card.
