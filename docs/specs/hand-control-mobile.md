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
  the full user interface, answers 404. The scripts and styles are told by where they are kept (`/_framework/`,
  `/_content/`, and `/hc.webmanifest` beside them), read by GET or HEAD only, and never by how a name ends: until
  2026-12-24 any address ending `.js`, `.json`, `.dat` and the like was let through, so `/export/pec/1/x.json` reached
  the application with no PIN. A test asks for every route the server has from the network, with and without the PIN.
  An export that finds nothing to export writes no line to the log and is not told to the client watchdog as someone
  at the pages. Without the cookie `/hc` shows the PIN keypad (a page of its own, so it needs
  nothing the PIN guards) and `/_blazor` answers 401, so a circuit cannot be opened and Hold, Release, Stop and Park
  cannot be called.
- **PIN.** Three digits, kept with the other secrets (DPAPI). A right PIN is answered with an HttpOnly,
  SameSite=Strict cookie (Secure over HTTPS) good for 30 days, signed with a key that is made again whenever the PIN
  changes, so every phone is asked again. The new key is saved before the new PIN (and in clearing, the PIN is removed
  before the key), so that a save that fails half way leaves the old PIN with a new key, or no PIN. A PIN found with
  no key lets no cookie in, and the log says to type the PIN again in Server Settings (2026-12-25; before, such a PIN's
  cookies were signed with an empty key, which anyone could do, and a changed PIN whose key could not be saved left
  the old cookies good). Five wrong PINs from one address shut it out for 5 minutes; every wrong PIN
  is logged with its address (never the PIN). **Ruling:** fifty wrong PINs from all addresses together within five
  minutes shut the whole network out for five minutes, so that rotating addresses cannot walk through all 1000 PINs.
  Since 2026-12-23 a hundred wrong PINs within a
  day, however slowly, stop any PIN being taken for a day or until it is changed; guessing is slowed to days, not ruled
  out. Since 2026-12-24 twenty wrong PINs from one address within a day shut that address out for a day, and what it
  sends meanwhile is not counted: one device that keeps guessing shuts itself out long before it can shut out every
  phone, and the hundred is left as the backstop against many addresses. A right PIN clears the address's count. A PIN
  posted by a page of another site (its `Origin` is not this server's address) is refused with 403 and counted against
  nobody, so a web page open on the server computer or on the network cannot use up the hundred. So is a PIN posted
  under a name that is neither an address nor one of this computer's own (its name, `<name>.local`, `localhost`): a
  page of another site that has given its own name this server's address (DNS rebinding) posts from the very name it
  asks for, and its origin says nothing against it. A phone is given the server by its address (the links and the QR
  codes) or by the computer's name, plain or secure, and these are taken as before; under any other name the keypad
  is still shown, and says that the PIN is not taken under that name (2026-12-25; before, such a page's guesses were
  taken and counted against the device it was open on, and could shut it out for a day). Typing the PIN in
  Server Settings and saving, the same one or a new one, clears every lock (and asks every phone again); the Overview
  and Server Settings list the addresses shut out, for five minutes or for a day, or say that every phone not yet let
  in is shut out, and in both cases say how they are let in again. The keypad says "Try again later", no longer
  "Wait 5 minutes". The counts are kept in memory: a
  restart of the server clears them. A changed PIN also sends a page already open back to the keypad within a second;
  a phone's page that never said which PIN it was let in by (started without what the server sent with the page) is
  treated as one let in by an old PIN. A request from this computer
  under a name that is not its own (another site's, pointed here) is treated as from the network.
  `ServerSettings.AccessCodeHash` is kept as the marker the validator asks for (a hash of the PIN typed); the PIN
  itself lives in the secret store.
- **Pages.** `/hc` lists the configured mounts (one mount redirects to it; the last mount used is reopened;
  `/hc?choose` always lists). `/hc/{slot}` has the status strip, the four rate buttons (each one of the mount's move
  rates, named for it, with its speed under the name; see Rates), the pad, Park and Tracking, Stop, per-device Reverse N/S
  and E/W and Red mode (in the browser), and the park picker. Layout is by CSS only: portrait stacks (the pad grows with the width, and on a short phone takes the
  height that is left); landscape puts the pad left and the rest on the right, made to fit a screen as short as 360 px.
  Columns can shrink below their text so nothing is wider than the screen. Checked at 390x844, 360x640, 844x390, 667x375
  and 640x360.
- **Safety.** `handcontrol.js` owns the pointer events and sends a heartbeat every 100 ms for each held axis.
  `HandControlSession` lets go of an axis that has been quiet for 300 ms and logs "HandControlHeartbeatLost". Page
  hidden, blur, pagehide, `pointercancel` and lost capture release in the browser; a dropped circuit releases on the
  server (`ConnectionWatch.Lost`) and the page shows a red banner saying that moves by hand stop but a slew, park or tracking
  carries on, found by a one-second ping (unanswered for 3 s counts) and by any failed call. The Actions, Gauges and Settings
  pages show it too, each with a Stop of its own (2026-12-24; before, Gauges and Settings had neither). It is drawn above
  every sheet, question and the offer to turn tracking off, and under nothing but the Stop that floats over a sheet.
  Stop acts on pointer down, not on release, on every page (2026-12-24; before, on the Actions page it acted on release).
  A ping unanswered for 3 s is given up and another is sent, so that the banner goes when the server answers again, with
  no reload: the answer to a ping written to a dead socket may never come. The pings are numbered, and a late answer to
  one given up is ignored. While the banner is up, anything pressed is let go within a second. (2026-12-24; before, no
  new ping was sent while one was unanswered, and the page could stay lost until reloaded.)
- **Rulings.**
  - The park picker's choice sets the mount's chosen park position (`ChoosePark`) before parking, because the panel has
    no "park at this position once". The spec wanted it remembered per device only.
  - The picker lists Default first with its degrees, then the saved positions (2026-12-29; before, Default was not in it,
    and a phone could not go back to it). Picking Default saves no name (`Park.Name` null). The button, the question and
    "Parking to ..." call it Default in every language. With Default alone, the picker says that more positions can be
    added on the full pages.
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
- Every command of the pages (Hold, Stop, Park, the park picker and its choice, the answer to a question, the Actions)
  looks again at whether the phone is still let in, and is refused at once when it is not; the list of mounts names
  none to it and asks the server again, which shows the keypad. (2026-12-24; before, the park picker and the list did
  not look.) **Limit:** the watchdog's Keep going button in the status bar does not look; the page is sent away within
  a second all the same.
- The guided tours' voice is the server computer's speakers, and the tour's button is on every page, the phone's too
  (hidden, to carry a tour on). Only a page open on the server computer can have a tour spoken or stop what is being
  said (`TourSpeech`); a phone's page, one let in by an old PIN and one whose first request was never seen cannot.
  (2026-12-25; before, a phone's page could have the server say any words.)
- Park, Unpark, tracking, Connect, Disconnect, the park picker's choice and every command of the Actions page wait for
  the mount away from the page's own thread, so that Stop, a button let go and the ping are never held up behind one.
  What a command is refused for is shown when the page is next drawn, within a quarter of a second. (2026-12-24;
  before, Park, Unpark and tracking held the page up while they waited.)
- A Stop touched after an answer is not followed by what was answered. The stops the mount has been given are counted
  where the answer is given (`MountDashboardViewModel.UnlessStoppedSince`): a command still waiting for its thread
  when the mount is stopped, from this phone or anywhere else, is not given, and nothing is said of it. One that a
  stop overtakes between that look and the mount is stopped again as soon as it has gone, and tracking that it turned
  on is turned off again, as for the direction buttons. An unpark overtaken so stays unparked, stopped and not
  tracking; what moves nothing (a sync, a park position chosen, PEC) stays done. On the Actions, Gauges and Settings
  pages Stop itself goes to the mount from another thread, so there the stop counts from when it reaches the mount.
  (2026-12-25; before, a park, unpark or tracking confirmed just before Stop could reach the mount after it and
  carry on.)

## Stage 2: HTTPS on the LAN (built)

- **Secure port** `ServerSettings.HttpsPort`, 5443 to start with, listening on every address, and only while network access
  is on. With the secure pages on, the plain port sends `/hc` to them (stage 3); with them off, it serves the pages.
  Over plain HTTP the screen cannot be kept awake and the page cannot be put on the home screen: both need the secure one.
- **Local authority** (`LocalCa`): ECDSA P-256, good for ten years, named `GS.Mounts Local CA - <computer>`, path length 0,
  and **name-constrained and critical** to `localhost`, the computer's name, `<name>.local`, and the private IPv4 ranges
  (127/8, 10/8, 172.16/12, 192.168/16, 169.254/16). A certificate it signed for any other site would be refused by a phone,
  so a stolen key is no use against the internet. Its key is kept under Windows' own protection (DPAPI, current user) in
  `<data>\Tls\ca.dat`; only the public half (`ca.crt`) leaves the computer. It is never added to the Windows store.
  An unreadable file is kept aside as `ca.dat.unreadable` and a new authority made (phones then have to trust it again).
- **Server certificate**: signed by it, 397 days (the longest phones accept), the names above and every private address the
  computer has. It is made again at once when an address comes or goes (looked at every five minutes, and chosen at each
  connection, so no restart) and 30 days before it runs out. Addresses that are not private are left out, as the authority
  could not vouch for them.
- **`/ca.crt`**: the authority's certificate, public, GET only, on both ports, with no PIN: a phone needs it before it can
  trust the secure page that asks for the PIN.
- **Settings page** shows the secure address and where to fetch the certificate, and has the secure port, a certificate
  file of the user's own, and its password. A file of the user's own (PFX) is used instead of the authority's when it can
  be read, has a private key and has not run out; otherwise one line is logged (never with the password) and the local
  authority is used. Its password is kept with the secrets, not in the settings file. All of these are used from the next start.
- **Phone side**: the screen is kept awake while a hand control page is shown (Screen Wake Lock, asked for again when the
  page comes back); `/hc.webmanifest` (public, `start_url` and `scope` `/hc`, standalone) and icons let it be put on the
  home screen; the cookie is Secure on the secure port.
- **Rulings**: the PIN keypad and the plain pages do not yet tell a phone about the certificate (it is on the settings page,
  to be typed or scanned from there; QR codes are stage 3); the authority is made on the first start with network access
  on, not before; one authority per computer, not per user.

## Stage 3 (built)

- **Stop and tracking off.** Stop acts the moment the finger goes down (Space or Esc on a keyboard the same) and
  leaves tracking as it was. If tracking was on, a full-screen red dialog then offers *Stop and tracking
  off* and *Keep tracking*. It closes itself after 10 s (`EmergencyPrompt`). *Stop and tracking off* does the mount's own
  emergency stop (tracking off, moves and pulses not yet sent given up), lets go of what the page holds, and the status
  reads **Emergency stop** in red until tracking is turned on again. The log says which device and address
  (`HandControlEmergencyStop`). This mount only. (2026-12-23; from 2026-12-19 Stop had asked before stopping.)
  *Ruling:* another phone's page is not told directly; the mount has stopped, a heartbeat does not start a move again, and
  its status shows the mount's own state.
- **Limit-blocked buttons.** When the nearest limit is reached and acts, the page names it under the pad ("Flip angle E limit
  reached"). The E or W button is disabled and outlined red for a hour-angle limit, which has one direction: the button
  disabled is the one that would turn axis 1 further past the limit, and the other, the way back, is left. Which that is
  comes from the mount (`LimitHeadroom.Axis1Into`, the way axis 1 turns into the limit) and from the button's own sign
  with Reverse E/W and the setup's Flip E/W (`HandStatus.PadBlocked`), not from the limit's name: south of the equator
  the east limit is where the west one is in the north. (2026-12-24; before, the south greyed the way back.) *Ruling:* the
  horizon and axis-travel limits have no one direction in what the mount reports, so they are named but no button is disabled
  (the mount layer still stops the axis there).
- **Stop over a sheet.** While the park picker or a question (park, unpark, tracking, connect, disconnect, switch mount,
  turn RA to home, a notice) is open on the main page, a second Stop is shown at the top right, above it, as on the
  Actions page: the park picker covers the Stop at the bottom. It acts on pointer down and is never disabled.
  (2026-12-24.) It is shown over the full-screen offer to turn tracking off too, so that a plain Stop is one touch
  away if another client starts a slew while the offer is up. The pad under the offer is disabled while it is shown and
  for three quarters of a second after it has gone by itself (`EmergencyPrompt.PadQuiet`), and a press in that time is
  refused by the server too: a finger coming down for the offer just as it goes does not move the mount. The Reverse
  N/S and E/W buttons and the rate list wait with the pad, greyed and refused alike, as they too lie under the offer
  and act with no question (2026-12-25; before, a tap as the offer went could reverse the pad). Closed by one of its
  own buttons, the pad and they are usable at once.
- **Guiding active** banner whenever a pulse guide is in progress, and the status shows the client count with "guiding".
- **Slew started by** the client most recently heard from (or "a client"), under the pad, while a GoTo that a phone did not
  ask for runs; what the page still held is let go of (the mount layer ended the move, the page's dead-man has nothing left).
- **Rates.** Each mount's setup page, in the Move rates card, lets each of the four buttons be set to one of the mount's own
  move rates (Rate 1 to 10, as the card lists them). Until one is chosen a button is the move rate nearest (by ratio) to what
  it was before: 1, 16 and 128 times sidereal, and for Slew the fastest. **The phone's buttons are named for the rate**
  ("Rate 4"), with its value in the tooltip and in the status. *Ruling:* on the mount's setup page and not Server Settings:
  they are per mount, and that page holds the mount's rates. A choice is a rate number, so editing the rates changes what the
  button moves at.
- **QR codes.** *Changed:* they are no longer on the Overview. A mount's code is on **its setup page, beside the Phone
  access switch** (shown when Phone access is on); the "Trust this server" code (the certificate, over HTTP) is on **Server
  Settings**. Each shows only the code and its title; the addresses and what the code is for are all in a help button beside
  it. The codes are drawn here (`Net.Codecrete.QrCodeGenerator`, MIT, no dependencies) and carry no PIN. The Overview keeps
  only the warning of addresses shut out for wrong PINs.
- **No code, and why (0.1.13).** A mount's code is drawn only when the server has an address a phone could open, which
  it has only once it has been started with network access on. Until then the place of the code was empty, and nothing
  said why. Ticking Phone access with no address now raises a pop-up that says the first thing that is missing
  (`PhoneLinks.Missing`): network access is off in the saved settings; it is on but the server has not been restarted
  since; or this computer has no network address. OK or Esc closes it, and the tick stays to be saved. Unticking says
  nothing, and so does a page opened on a mount already let in. **Ruling (owner, 2026-12-25):** the pop-up only. A
  warning on the page in the code's place was built first and taken out again.
- **Server Settings cards.** *Changed:* Voice, beeps and clock are in the Notices and tray card (now "Notices, Voice, Beeps,
  Clock, Tray"); the separate card is gone.
- **Plain to secure.** With the secure pages on (`HttpsEnabled`, on to start with; off in Server Settings) a phone that asks
  for `/hc` over HTTP is sent to HTTPS (307). The certificate, the manifest, the icons and the scripts stay on HTTP, so a new
  phone can fetch the certificate first. This computer is never redirected.

## By hand, on a phone and a real mount

The acceptance list of the pasted spec: hold N and kill Wi-Fi, power button, kill the browser, two fingers, Stop
against a queued client, PIN lockout and cookie, portrait / landscape / tablet fit, and the red mode screenshot.
