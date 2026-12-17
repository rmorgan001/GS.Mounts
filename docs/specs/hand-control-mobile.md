# At-the-scope hand control (phone and tablet)

The spec is the one pasted on 2026-12-17 ("GS.Mounts at-the-scope mobile hand control spec"). It is built in three
stages. This note records what each stage built, the rulings made on the way, and what is left.

## Stage 1: network access, PIN, and the page (built)

- **Network access.** Server Settings has a Network access switch and a PIN field. With the switch on, the server
  listens on every address of the port (default 5050) instead of loopback only. It takes effect at the next start; the
  page says so. A restart note shows while the saved switch differs from the one in use.
- **What the network reaches.** `LanGuard` is the first thing in the pipeline. This computer is never asked for
  anything. From the network only these are served: `/hc` and `/hc/{slot}`, the Blazor circuit (`/_blazor`), the
  framework's and the pages' scripts and styles (they hold nothing), and `POST /hc/pin`. Every other page, including
  the full user interface, answers 404. Without the cookie `/hc` shows the PIN keypad (a page of its own, so it needs
  nothing the PIN guards) and `/_blazor` answers 401, so a circuit cannot be opened and Hold, Release, Stop and Park
  cannot be called.
- **PIN.** Three digits, kept with the other secrets (DPAPI). A right PIN is answered with an HttpOnly,
  SameSite=Strict cookie (Secure over HTTPS) good for 30 days, signed with a key that is made again whenever the PIN
  changes, so every phone is asked again. Five wrong PINs from one address shut it out for 5 minutes; every wrong PIN
  is logged with its address (never the PIN). **Ruling:** fifty wrong PINs from all addresses together within five
  minutes shut the whole network out for five minutes, so that rotating addresses cannot walk through all 1000 PINs.
  `ServerSettings.AccessCodeHash` is kept as the marker the validator asks for (a hash of the PIN typed); the PIN
  itself lives in the secret store.
- **Pages.** `/hc` lists the configured mounts (one mount redirects to it; the last mount used is reopened;
  `/hc?choose` always lists). `/hc/{slot}` has the status strip, the four rate chips (1x, 16x, 128x sidereal, and the
  mount's fastest, each mapped to the mount's nearest rate), the pad, Park and Tracking, Stop, per-device Reverse N/S
  and E/W and Red mode (in the browser), and the park picker. Layout is by CSS only: portrait stacks, landscape puts the
  pad left.
- **Safety.** `handcontrol.js` owns the pointer events and sends a heartbeat every 100 ms for each held axis.
  `HandControlSession` lets go of an axis that has been quiet for 300 ms and logs "HandControlHeartbeatLost". Page
  hidden, blur, pagehide, `pointercancel` and lost capture release in the browser; a dropped circuit releases on the
  server (`ConnectionWatch.Lost`) and the page shows a red "Disconnected, mount stopped" banner, found by a one-second
  ping and by any failed call. Stop acts on pointer down, not on release.
- **Rulings.**
  - The park picker's choice sets the mount's chosen park position (`ChoosePark`) before parking, because the panel has
    no "park at this position once". The spec wanted it remembered per device only.
  - The pad is disabled while parked or slewing; limit-blocked directions are not yet disabled (the mount layer still
    stops the axis at a limit).
  - The PIN keypad's words are English only.
  - Windows Firewall may ask once when the server first listens on the network.

## Per-mount phone access (built after stage 1)

- Each mount's setup page has a **Phone access** switch, in the Visible tabs card, saved as `SlotSettings.PhoneAccess`. **Off to
  start with**, for new and existing mounts alike: a mount is used from a phone only after it is ticked.
- It adds to the server-wide switch and PIN; it does not replace them. This computer is never affected.
- A mount that is off: `/hc/{n}` answers 404 from the network (to a phone without the cookie it is the same keypad as for
  a mount that is on, so the PIN page tells nothing), it is not in the `/hc` list, and a phone that has its page open is
  sent back to the list within a second (`Ping` answers false; whatever it held is let go).
- A page open on a phone makes no request when it moves to another, so the request guard cannot see it. `Routes` keeps
  the same rule inside the circuit (`PhoneAccess`): where the circuit's first page came from is seen while it is drawn
  and carried to the circuit; a circuit whose origin was never seen is taken for a phone's. A phone's circuit can open
  `hc` pages only.
- **Limit:** a doctored browser that keeps a page open can still send the page's other commands (Tracking, Unpark, the
  park picker) for the second or so before its ping is answered false; Hold and Park (hold) are refused at once.

## Stage 2 (not built): HTTPS on the LAN

Local root CA (name-constrained to the PC's names and addresses), server certificate, HTTPS port 5443, `/ca.crt`,
Screen Wake Lock, manifest and home-screen install, PFX of the user's own.

## Stage 3 (not built)

Overview page QR codes (page and CA), the emergency all-stop dialog (hold Stop 2 s), the Overview warning for shut-out
addresses, per-mount rate defaults in Server Settings, limit-blocked pad buttons with the limit name, a Guiding active
banner, and "Slew started by client".

## By hand, on a phone and a real mount

The acceptance list of the pasted spec: hold N and kill Wi-Fi, power button, kill the browser, two fingers, Stop
against a queued client, PIN lockout and cookie, portrait / landscape / tablet fit, and the red mode screenshot.
