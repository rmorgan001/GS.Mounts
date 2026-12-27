# GS.Mounts pointing model spec (stage 1: measure only)

Dec 21, 2026 · @rob

## Revision 2

Revision 2 adds the engineering review’s requirements: raw-frame integrity, explicit coordinate conventions, a QR/SVD solver with identifiability, robust outlier handling, recorded atmospheric conditions, a standalone engine, versioned storage, model management, stricter status levels, Stage 2 preparation and an expanded test set. Stage 1 stays measurement-only.

### Conflicts and how they are resolved

| # | Revision 1 said | Review asks | Resolution |
| --- | --- | --- | --- |
| C1 | Trusted = 5 points, six terms determined, RMS < 60″, prediction RMS < 90″ | 12 points, 4 h HA, 40° Dec, condition < 100, both RMS < 60″, drift agreement, multi-session stability (Permanent pier only) | New thresholds adopted as **Measurement Trusted** (section 6). They are starting values, to be checked with simulator and real data |
| C2 | Near-duplicate syncs replace the older point | Preserve every original measurement | The older point is kept, marked excluded with reason `superseded` |
| C3 | 100 points per frame; oldest dropped | Preserve every measurement | All points are kept in the file. The fit uses the newest 100 included points; older ones are marked `agedOut`, never deleted |
| C4 | Older frames kept 30 days | Preserve every measurement | Frames are kept in the model’s files until the user deletes them or the model |
| C5 | Outlier = residual over 3× RMS or 10′ | Robust (Huber/Tukey) fitting, per-axis evaluation, uncertainty-aware | Robust IRLS fitting replaces the 3× RMS rule; the 10′ gross-error limit stays |
| C6 | Equations had −MA cos h tan δ and +MA sin h | Review equations under documented conventions | Re-derived in section 5 under the conventions of section 2. The MA terms change sign so that MA > 0 means the mount pole is east of the true pole. Signs are still confirmed by simulator tests |
| C7 | Revision 1 said CH and NP need a Dec spread because sec δ and tan δ look alike near the equator | Address CH–NP correlation | Corrected: near the equator the strong correlation is **CH with IH** (sec δ ≈ 1); CH with NP correlates near the poles. Both handled by measured correlations (section 6) |
| C8 | Frames start automatically after unanswered move detection | Never switch **models** automatically | No conflict: frames may still start automatically in Stage 1, now driven by position-reference integrity (section 3); models are never switched automatically |
| C9 | Review’s suggested folders mention Avalonia | Use existing architecture | GS.Mounts’ UI is Blazor; no Avalonia work. The engine must simply not depend on any UI framework |

### New assumptions

- A1: Sky-Watcher controllers lose their step counts on power loss, and GS.Mounts already detects that state (`lost power; connect it again`). Other drivers report the equivalent through the driver interface or are treated as “integrity unknown” at every connect.
- A2: Moving the mount by hand with clutches released, or a clutch slipping, changes nothing the controller can report. Only sync predictions can detect it (section 3).
- A3: Sync targets reach the model as topocentric apparent coordinates (JNow). Whether refraction is already in them depends on the slot: with the coordinate system set to J2000 and Refraction on (the default), `PointingLayer.ToTopocentric` adds it during conversion. Each measurement therefore records whether its target was already refracted (section 8), and the model never assumes either way.
- A3a (added Dec 23): a program may send the other kind of coordinates from the slot's setting. Precession then passes for a polar error of about 9′. With at least 8 syncs the host fits them both ways, as read and as the other kind; if the other reading's RMS is better by more than 1.5 times and 5″, the model is Suspect (`Coordinates`), the trusted levels are withheld and no polar figure is shown. Syncs close together in time fit either way and are not accused; the card states which coordinates are needed until Polar Trusted.
- A4: Plate-solve syncs are accurate to a few arcseconds; manual centring syncs to tens of arcseconds. Default uncertainties per source are in section 7 and are settings.
- A5: A fit of up to a few hundred points with six unknowns runs in well under 10 ms on the N100, so refits can run after every point.

### Revision 2.1: code review

A review against the GS.Mounts code (written against revision 1) raised the points below. Where revision 2 already covered one, that is noted.

| Point | Change |
| --- | --- |
| `MountSync.Apply` reads the position twice (`current`, then `stopped` after stopping) | Measurement uses `current`; offset uses `stopped` (sections 3.1, 4) |
| Counters are also rewritten by `SyncToAltAz`, ReSync to home or park and auto-home | Hook every counter write via `redefine` and the ReSync path, not `ToEquatorial` (section 3.1, 3.3) |
| Switching off loses offsets, so an old frame would be wrong when switched back on | Switching on starts a new frame; CH/NP carried forward (section 3.3) |
| 3 measurements give zero degrees of freedom | Fitted needs at least 5 measurements (4+ degrees of freedom) (section 6) |
| “Polar error after 2–3 syncs” contradicts the hour-angle spread rule | MA/ME determined only with a 3 h span; headline waits for spread (sections 6, 11) |
| Simulator using the fitter’s formulas would prove nothing | Simulator errors built as real geometry (section 15) |
| `SupportedActions` is a fixed list in `PerformanceFigures` | `ActionNames` and `IsAction` become switch-aware; byte-identical when off (section 12.4) |
| Move detection too sensitive | Already in revision 2: floor of 120″ (2′) (section 7.4) |
| Outlier flags could flip-flop | Decided once per fit on leave-one-out residuals, minimum 8 measurements, kept until new data (section 7.3) |
| `SyncLimitDegrees` can be off | Large syncs reach the record and are excluded as `gross` (section 7.3) |
| Model is first order | Validity stated; status capped above 30′ (section 5.3) |
| CH/NP lost if old frames deleted | Permanent per-model CH/NP summary (section 11.2) |
| Dropping the oldest point can lose coverage | Thinning keeps coverage extremes (section 7.3) |
| File layout differs from PEC | `PointingModels\Mount{N}\{name}.json`, name cleaning, duplicates (section 10.1) |
| Missing work in the build order | Five languages, help, tour step, tooltips, and the `GSSERVER-GAPS.md` update added (section 16) |
| No notices tie-in | Information notices for move detection and Suspect (section 12.5) |
| Equations match TPOINT’s form | Noted in D1: revision 2’s MA convention is probably TPOINT’s negative |

The reviewer did not check the UI, FlipCard, PolarTab or PEC code in detail; those parts of the spec remain unchecked against the code.

### Revision 2.2: second pass

| Point | Change |
| --- | --- |
| Polar figure ignored CH and NP held at 0 | CH and NP enter every fit as weak priors (carried forward, or 0 ± 15′), with identifiability judged on data rows only (fourth pass), so their uncertainty reaches MA and ME; headline labels the assumption (sections 6, 12) |
| Portable mounts could never reach Measurement Trusted | Two-session rule for Permanent pier only; Portable relies on drift agreement. Adjusting the pole starts a new frame, and the drift card’s final residual after adjusting is that frame’s drift reference (revised in the fourth pass) (section 6.5) |
| Gap when the switch is turned on with the mount connected | New frame starts at once from the current counts; tracking runs whatever the per-slot Record measurements setting says (sections 3.3, 12.4) |
| Whole file rewritten on every counter write | Small model file, append-only points log, tiny per-slot frame state; writes off the sync thread (section 10) |
| Crash consistency could not be promised | Clean-exit flag; after a crash the frame is Uncertain, not Valid (section 10) |
| No SVD in the .NET base library | Self-written one-sided Jacobi SVD; LAPACK reference fixtures generated offline (section 6) |

**Third pass.** Refraction: each measurement records whether its target was already refracted (J2000 with Refraction on), and the model adds refraction only when it wasn’t (A3, section 8). Gross errors: judged against the current robust fit with the measurement left out, at max(10′, 6 × robust scale), so a real large polar error is not excluded (section 7.3). Simulator tolerance: scaled by the first-order model error the test computes itself, with a strict 1″ band only for small terms and Dec up to +70° (section 5).

**Fourth pass.** Priors are used in every fit, never switched by determination; rank, condition number, term-set choice, “condition < 100”, the term-determined tests and s² all come from the data rows only (section 6.2). The portable drift check uses the drift card’s final residual after adjusting as the reference for the new frame (section 6.5).

**Fifth pass.** Move detection runs only once the model is Fitted; it is off while Collecting and when integrity is Invalid. While Uncertain, only the Resolving Uncertain check runs, against the last fit made while Valid; if the frame was never fitted, a new frame starts. The UI and log say when move detection is unavailable, and tests cover each case (section 7.4).

**Sixth pass.** The determined test uses the prior-inclusive standard error, with rank, condition and correlations kept on data only (section 6.2). New Polar Trusted level for MA and ME so portable users can get “Polar error suitable as a measurement” (section 6.5). The drift comparison has a sign mapping and a drift standard error from PHD2’s fit (section 6.5). The clean-exit flag is cleared synchronously during connect (section 10).

**Seventh pass (revision 2.4).** The drift reference’s uncertainty limit is absolute (1′), not relative to the slope, so the small final residual can be used (section 6.5). A frame that never reached Fitted and is Uncertain resolves by an IH/ID-only self-consistency check instead of starting a new frame at every connect (section 7.4). CH and NP have sign definitions (section 5). The clean-exit flag is also set on logoff, shutdown, service stop and update restart (section 10). The CH/NP prior width is a new open decision with a Monte Carlo gate, D9 (section 17).

**Eighth pass (revision 2.5).** An independent review by a second model, checked against the code, found four blockers and a longer list of smaller faults; this revision addresses them. (1) Fitted no longer needs all six terms: a single-target night cannot separate IH, CH and NP, so Fitted needs only the four-term set {IH, ID, MA, ME} and CH and NP stay at their priors (sections 6.2, 6.5). (2) The correlation test no longer applies to IH and ID, and both pier sides are the stated cure for the strong IH–CH and ID–ME correlations (sections 6.3, 6.4). (3) The drift cross-check is made in drift-rate space, with the refraction bias, because the drift card gives no signed result (section 6.5). (4) The connect and power-loss rules now say what the code does today and what must change (section 3.3). Also: prior statistics, the 30′ cap exempting IH and ID, Suspect and Uncertain exits, one χ² test instead of stacked 2σ tests, robust-scale floors, the capture design, refraction routine, Stage 2 transform directions, move-detection direction, clean-flag clearing, and systematic noise. Several figures quoted from the review (condition numbers, correlations, the 3.9′ refraction bias, the TPOINT sign recollection) are from its own scripts and memory, not yet checked here; each has a test or release gate.

**Ninth pass (revision 2.6).** A second independent review of revision 2.5, with its own numerical runs, confirmed the equations, signs and code descriptions and found one blocker introduced by the four-term fallback. (1) The fit that is reported and used for predictions now always has six columns plus the CH/NP priors; the ladder of term sets (now with a five-term rung) only decides what may be called determined, and s² uses degrees of freedom 2n − rank of the data rows. Otherwise a meridian flip or a second declination, which constrain CH + NP sin δ, left a four-column fit biased and every post-flip prediction missing (sections 6.1, 6.2). (2) Misses are judged against the prediction’s own uncertainty, and the prediction RMS counts only informative predictions (sections 13, 6.5). (3) The systematic noise floor is applied after the data are rescaled, so it is no longer cancelled (6.1, 7.1). (4) The drift reference needs a final verify pass on both stars, the absolute value is taken after adding the refraction rate, and the limit is a rate (6.5). Also: leave-one-out at 3 SE with hysteresis, an equator-point condition, F tests with stated degrees of freedom, a combined “moved or telescope changed?” prompt, a Suspect latch, a commanded-rate bound for the unhooked-write test, the hook at `SetAxisPosition`, advisory correlations from the six-term solve, carry-forward pooling rules, corrected Stage 2 iteration figures and several smaller fixes. Figures from the review (condition numbers, false-reject rates, the 12-point pass rates) are from its own scripts and are checked again by the tests named.

## 1. Purpose and scope

Stage 1 keeps every sync as a measurement and fits a small physical model of the mount’s pointing errors to them, **for display only**.

- **Measurement-only rule (binding)**: Stage 1 must never change mount movement, GoTo calculations, tracking rates, pulse guiding, sync behaviour, coordinates reported to clients, park or home positions, or axis limits. Every requirement below is subject to this rule.
- **Why**: GSServer’s alignment model never worked correctly and was removed from its UI, and `docs/GSSERVER-GAPS.md` records leaving alignment out of GS.Mounts. This spec relaxes that only for measuring.
- **What the user gets**: cone error, axis non-perpendicularity and polar-axis error with uncertainties, each measurement’s leftover error, and clear statements of what is and isn’t yet determined. Polar figures come from syncs that plate-solving apps already make.
- **How it differs from GSServer**: a least-squares fit of named physical terms over all measurements, not a local correction from the nearest points, so every figure has a meaning that can be checked another way (for example polar error against the Polar tab’s drift alignment).
- **Mounts**: equatorial only. Alt-az slots record nothing.
- **Stage 2** (correction) is not implemented. Section 14 documents what it would need, so Stage 1’s data and engine fit it later.
- **Server switch**: the whole feature is off by default (section 12).

## 2. Coordinate conventions

The engine uses one set of conventions everywhere. All are fixed here; any change needs a schema version bump (section 10).

| Quantity | Convention |
| --- | --- |
| Internal angles | Radians, `double`. Steps are `long`, unwrapped (section 3) |
| Stored and displayed term values | Arcseconds in files and the `gs` action; the UI shows arcminutes at 60″ and above |
| Sky coordinates | Topocentric apparent (JNow) right ascension α and declination δ, as used by `SyncToCoordinates`; refraction handled separately (section 8) |
| Hour angle h | h = LAST − α, wrapped to (−π, π\]; **positive west** of the meridian |
| Declination δ | Positive north |
| Mechanical coordinates (hₘ, δₘ) | Derived from the raw axis angles by the existing `AxisGeometry`. In the normal orientation hₘ = h and δₘ = δ. In the flipped orientation (telescope through the pole) hₘ = h + π (wrapped) and δₘ = π − δ, so δₘ runs past the pole to 180°. Which ASCOM `SideOfPier` value is “flipped” comes from `AxisGeometry`, never hard-coded in the engine |
| RA axis direction | The engine never sees motor directions: `AxisGeometry` maps axis-1 raw angle to hₘ increasing westward, including the hemisphere-dependent turning sense |
| Measurement error | Δh = hₘ(raw) − hₘ(target), wrapped to (−π, π\]; Δδ = δₘ(raw) − δₘ(target). Positive means the mount’s own reading is ahead of the sky |
| On-sky error | eₓ = Δh · cos δₘ (great-circle error in the RA direction), eᵧ = Δδ; reported in arcseconds |
| Polar terms | MA > 0: mount pole **east** of the true pole. ME > 0: mount pole **above** the true pole. Both relative to the elevated pole |

**Mechanical vs sky errors.** IH, ID, CH and NP are mechanical: they belong to the axes and keep their meaning on both pier sides when the fit is done in (hₘ, δₘ). MA and ME are a rotation of the whole sky frame; section 5 shows their equations keep the same form in mechanical coordinates, so all six are fitted in one frame. Converting a mechanical error to a sky error is the on-sky row above.

**Southern hemisphere.** The fit works in the sky’s own frame in both hemispheres, so its MA and ME are those of the north end of the mount’s axis. For a southern site both are turned about before anything shows or reports them (`RaisedPole`), so that they are of the elevated pole as above (decision D2; confirmed with the simulator at a southern site, 2026-12-23).

## 3. Raw frame and position-reference integrity

Today `MountSync` redefines the axis positions (on Sky-Watcher it rewrites the controller’s step counters). Measurements from different syncs can only be fitted together if they share one fixed mechanical reference, the **raw frame**. This section defines how that reference is kept, checked and given up.

### 3.1 Raw coordinates

1. **Unwrapped counts.** For each axis the driver reports the controller count c and the counter modulus M (2²⁴ for Sky-Watcher). The frame keeps an unwrapped count U (`long`): on each read, U ← U + wrap(c − c\_previous), where wrap maps into (−M/2, M/2\]. Rollover therefore never makes a jump.
2. **Every counter write updates the offset.** Syncs are not the only thing that rewrites the position counters: `SyncToAltAz`, ReSync to home, ReSync to park and auto-home do too. The frame hooks the one place all of them go through, `IAxisActuator.SetAxisPosition`, where the exact counts exist (it has two call sites, `MountSync.Set` and `PointingLayer.SetPosition`). `PointingLayer.Redefine(Action)` is not enough because it carries no counts, and `ToEquatorial` is the wrong place. `MountSync.Apply` also writes axis 1 back to `stopped` when axis 2 fails; the hook nets that rollback out. Each write reports the counts just before and just after it, and the frame adds the change to an accumulated offset O (`long`, steps) for that axis: O ← O + (c\_after − c\_before). Offsets are never kept as degrees. A counter write that doesn’t come through this hook (a driver or controller doing it on its own) sets the integrity to Uncertain. **How the counts are known without extra reads (revision 2.5).** Reading the controller before and after costs serial round-trips inside the sync and would break the 1 ms budget, so c\_before is the `stopped` reading `MountSync.Apply` already holds (the ReSync and `Start()` paths don’t read the position today, so they gain one read as the first step of the write; they are outside the sync budget), and c\_after is the value the write sets. **Detecting an unhooked write.** Between two reads the unwrapped count may change by at most the commanded rate (stopped, tracking or slewing, as the pointing layer knows it) × the elapsed time plus a margin; the maximum slew rate would pass a foreign sync of a few arcminutes unseen. A larger change that no hooked write explains sets Uncertain; small foreign writes are left to move detection (section 7.4). Without this test the rule above could never fire. **Modulus.** The driver states each axis’s modulus and count representation and the engine never assumes 2²⁴: Sky-Watcher counts are 24-bit, but in the advanced-positioning mode positions are signed 32-bit values scaled by the resolution. A new driver member provides it.
3. **Which reading is which.** `MountSync.Apply` reads the position twice: `current` before stopping the axes (when the sync’s sidereal time was taken), and `stopped` after the axes have stopped (up to 5 s later), just before writing. The **measurement** uses `current`, which matches the target’s time. The **offset** uses `stopped` as c\_before, since that is what the write replaces.
4. **Raw count** = U − O. **Raw angle** = (U − O − R) · 2π / stepsPerRev, where R is the frame’s reference count: the count the geometry maps to its zero angle, recorded in the frame when it starts so a later setting change can’t move it silently.
5. **Meridian flips** are ordinary axis motion: the counts change continuously and the raw frame is never re-based at a flip. The flip appears only in the mechanical mapping (section 2).
6. Frame id, U, O, R, the last counts read and the integrity state are written together in one atomic write (section 10) after each counter write, at park, and at disconnect.

### 3.2 Integrity states

| State | Meaning | New measurements |
| --- | --- | --- |
| **Valid** | The reference is known to be continuous | Added to the frame |
| **Uncertain** | The reference may have changed but there is no proof | Added to the frame marked `provisional`; not fitted until resolved |
| **Invalid** | The reference is known to be lost | A new frame starts |

### 3.3 What sets the state

| Event | Result |
| --- | --- |
| Connect: controller still initialised, mount was parked or homed at disconnect, counts equal the saved counts within 0.05° | **Valid** |
| Connect: controller still initialised but the mount was not parked (it may have tracked or been slewed by another program) | **Uncertain** |
| Connect: controller lost power (counts reset; GS.Mounts already detects this) | Portable model: **Invalid**. Permanent pier model: **Uncertain**, with the reference re-established from the park or home position the driver uses |
| Sync, `SyncToAltAz`, ReSync to home or park, auto-home, through the hook | Offset updated; stays **Valid** |
| Counter write not seen by the hook | **Uncertain** |
| Server switch turned on (counter writes made while it was off were not tracked) | **Invalid**: a new frame starts at once from the current counts if the mount is connected, or at the next connect if it isn’t, so there is never a period with no frame; older frames are kept and CH/NP are carried forward |
| Mount type, steps per revolution, geometry or hemisphere setting changed | **Invalid** |
| User presses **New setup** | **Invalid** |
| Two consecutive sync predictions agree (below) while Uncertain | **Valid**; provisional points join the fit |
| Move detection fires (section 7.4) | **Uncertain**, then **Invalid** if unanswered (section 11) |

**Connect order, and what the code does today (revision 2.5).** `PointingLayer.Start()` writes the position counters at every connect: to the park position when the mount is parked, or to the home position when both counters are within 0.1° of zero, through the same `Redefine` that syncs use. At initialisation the Sky-Watcher driver silently re-energises an axis that has lost power; the “lost power” text exists only in the mid-session line check (`MountLost`), not at connect. So as the code stands the first three rows above have no input, and a power-cycled parked mount would be rewritten to its park position “through the hook” and stay Valid, with wrap(0 − c\_previous) added as if it were motion. Required: (1) the driver reports at initialisation whether an axis was un-initialised or the counters read zero (a new member; “not reported” keeps integrity Uncertain, as D8 says); (2) the connect rules above are evaluated before `Start()` writes anything; (3) `Start()`’s write is then a hooked write like any other and updates the offset, except that when the connect rule gave Invalid or a lost-power Uncertain, the reference is re-established from the written position and no offset is computed from the pre-write counts. A mid-session power loss (the `IOException` from `MountLost`) is handled the same way at the next connect.

**Manual movement while disconnected.** Motor moves (a hand controller, another program) change the counts and are caught by the parked-counts check above. Moving the telescope by hand with clutches released, or clutch slip, changes nothing the controller can report (assumption A2); it is detected only by sync predictions (section 7.4). The Portable / Permanent pier setting is therefore one input among several, never the only test of validity.

**Resolving Uncertain.** The first two syncs after entering Uncertain (kept as `provisional`) are predicted with the last valid fit. When the frame has no Fitted model to predict with, there is nothing to contradict and the provisional syncs join the fit at once (as built; the earlier text left this case open). If both on-sky prediction errors are under the miss limit (section 13), the state becomes Valid. If both exceed it with their mechanical (Δh, Δδₘ) errors in directions within 45° of each other, move detection runs (section 7.4); the mechanical frame is used because the on-sky eₓ changes sign with the pier side, so a clutch slip seen on opposite sides would point 180° apart. Otherwise the test repeats on the last two syncs, each new sync replacing the older; if no two consecutive syncs agree after 4 provisional syncs, the frame becomes Invalid and a new frame starts.

**Acceptance**: reconnecting a parked, powered mount keeps the frame; a power cycle on a Portable model starts a new one; rollover of the 24-bit counter in the simulator gives continuous raw angles; a meridian flip gives no step in raw counts; frame id, offsets and counts are always consistent after a crash mid-write (section 10).

## 4. Measurement record for each sync

A measurement is captured inside `MountSync.Apply` for `ToEquatorial` syncs only, after the write has succeeded. Its raw position is the **`current`** reading taken before the axes stop, which is the same moment as the sync’s sidereal time; the later `stopped` reading is used only for the offset (section 3.1). `SyncToAltAz` and the ReSync paths update the offset but make no measurement. Refused syncs and syncs while the server switch is off make no record. Capturing is a copy of values already in hand; the fit runs later on the engine’s own thread (section 9), so a sync is not slowed. Capture comes after the write, not after the checks: `StopAxes` and the write can both throw and `Apply` rolls back on a partial failure; a rolled-back sync makes no record, and an exception raised inside the write, once the first counter write has begun, sets integrity Uncertain, since the controller may have been written; refusals (`SyncRefusedException`) and stop timeouts before any write change nothing. `Apply` today holds neither the sidereal time, the topocentric target nor the source and client name, and `PointingLayer.Sync` is not given the client name; they reach the capture through an additive, optional context object that changes no behaviour (section 15.5).

| Field | Type / unit | Value |
| --- | --- | --- |
| `id` | GUID | Unique per measurement |
| `utc` | ISO 8601 | Time of the sync |
| `frameId` | GUID | Frame it belongs to |
| `siderealRad` | radians | Local apparent sidereal time (the LAST of section 2) used by the sync |
| `targetClient` | RA hours, Dec degrees | As the client sent them |
| `targetTopocentric` | radians | α, δ the sync used (`ToTopocentric`) |
| `rawCounts` | steps (`long`) | U − O for both axes (section 3) |
| `rawAngles` | radians | Raw axis angles for both axes |
| `mechanical` | radians | hₘ, δₘ of the raw position and of the target, and the orientation (normal / flipped) |
| `pierSide` | ASCOM value | As reported at the time |
| `altAz` | degrees | Target altitude and azimuth |
| `atmosphere` | °C, hPa, %, source | Section 8 |
| `targetRefracted` | bool | True when the conversion `PointingLayer` actually performed for this sync applied refraction (section 8) |
| `refraction` | arcsec | Correction applied, and the formula version |
| `source` | enum + text | `ascom` (with client name if known), `webUi`, `phone`, `mountApi` |
| `uncertaintyArcsec` | arcsec | From the source default (section 7.1) unless the caller provides one |
| `integrity` | enum | `valid` or `provisional` (section 3) |
| `inclusion` | enum + reason | `included`, or excluded with reason: `user`, `outlier`, `gross`, `superseded`, `agedOut`, `belowAltitude`, `nearPole`, `provisional` |
| `prediction` | arcsec | The model’s prediction of this point before it was added, when one existed (section 13) |

**Simultaneous syncs.** Sync calls on one slot are already serialised by the pointing layer’s command lock; measurements are appended to a single-writer queue per slot in call order, so two clients syncing at once produce two ordered, complete records.

**Acceptance**: a sync’s duration with recording on is within 1 ms of recording off (p99, 1,000 syncs on the simulator); every included field is present and in range for every record.

## 5. Model terms and equations

Six terms with TPOINT’s names. Values are small angles: radians in the engine, arcseconds in files and the `gs` action.

| Term | Kind | Meaning, with its sign under section 2 |
| --- | --- | --- |
| IH | Mechanical | Index error in hour angle; IH > 0: the mount’s h reads more westerly than the sky |
| ID | Mechanical | Index error in declination; ID > 0: the mount’s δ reads more northerly |
| CH | Mechanical | Cone (collimation) error: optical axis not square to the Dec axis; CH > 0: in the normal orientation the mount’s h reads CH · sec δ more westerly than the sky (defined by its effect, as IH and ID are. The simulator’s exact geometry ties it to a physical tilt, checked on both pier sides: in the normal orientation CH > 0 is the optical axis tilted towards the east of square to the declination axis) |
| NP | Mechanical | RA and Dec axes not square to each other; NP > 0: in the normal orientation the mount’s h reads NP · tan δ more westerly than the sky (defined by its effect, like CH. Physically, checked against the simulator’s exact geometry on both pier sides: in the normal orientation NP > 0 is the west end of the declination axis tilted towards the pole) |
| MA | Sky rotation | Polar axis in azimuth; MA > 0: mount pole east of the true pole |
| ME | Sky rotation | Polar axis in elevation; ME > 0: mount pole above the true pole |

### 5.1 Equations

With h and δ the **target’s** mechanical coordinates (hₘ, δₘ), the true position and not the raw reading, and errors defined as in section 2:

```latex
\Delta h = IH + CH\sec\delta + NP\tan\delta + (MA\cos h + ME\sin h)\tan\delta
```

```latex
\Delta\delta = ID + ME\cos h - MA\sin h
```

The engine fits the **on-sky form**, which has no sec δ or tan δ and stays finite at the pole:

```latex
e_x = \Delta h\cos\delta = IH\cos\delta + CH + NP\sin\delta + MA\sin\delta\cos h + ME\sin\delta\sin h
```

```latex
e_y = \Delta\delta = ID + ME\cos h - MA\sin h
```

### 5.2 Why these signs

The polar terms come from tilting the pole by a small vector: ME towards the zenith and MA towards the east. A star’s declination about the tilted pole changes by ME cos h − MA sin h, and its hour angle by (MA cos h + ME sin h) tan δ (first-order rotation; derivation to be kept in `docs/specs/pointing-model-derivation.md`). Revision 1 had the opposite sign on both MA terms; it is corrected here.

**Both pier sides.** In the flipped orientation hₘ = h + π and δₘ = π − δ, so cos h, sin h and tan δ all change sign and Δδ does too. Substituting shows the MA and ME equations keep the same form in mechanical coordinates, while IH, ID, CH and NP are mechanical by nature. So one set of six terms fits both sides with no extra terms.

**Relation to TPOINT.** The names match TPOINT; the signs are GS.Mounts’ own, defined by the equations above. Whether each matches TPOINT’s sign is open decision D1, settled before any figures are compared with TPOINT output.

### 5.3 Numerical safety

- Measurements whose sky polar distance (90° − |δ|) is under 0.5° are excluded (`nearPole`): hour angle is undefined there. Between 0.5° and 5° they are kept but count as low-information for coverage.
- Every value is checked finite before it enters the design matrix; a non-finite row excludes the measurement with reason `invalid` and logs it.
- Columns are scaled to unit length before solving (section 6), and the scale is undone for reporting.
- The arcsecond factor is 206264.806247; no single-precision arithmetic anywhere in the engine.
- **Small-angle validity**: the equations are first order and hold for terms up to a few tens of arcminutes. If any fitted CH, NP, MA or ME exceeds 30′, or MA/ME together exceed 30′ (IH and ID are exempt: they are offsets of the raw angles, exact rather than small, and routinely degrees after an eyeballed home position), the status cannot rise above Fitted and the card says “Polar error over 30′ — figures are approximate; use the pole-star clock or drift alignment first”. A portable mount a degree off the pole will show a growing leftover pattern, which is expected.

**Acceptance**: from noise-free synthetic data generated with these equations (any mix of the six terms up to 30′ each, both pier sides, Dec from −30° to +85°), the fit recovers every term within 0.1″. Against the simulator’s exact geometry (section 15) the equations are only first order, so the tolerance scales with what they leave out: (a) with every term up to 2′ and Dec from −30° to +70°, every recovered term is within 1″ of the injected value; (b) for larger terms or Dec up to +85°, the test first computes the model error directly, as the largest difference between the exact geometry and the first-order equations at the test’s own points, and every recovered term must be within 1″ + 2 × that model error. That error is about 16″ for 30′ terms, multiplied by tan δ near the pole, which is also why section 5.3 caps the status above 30′. A test that passes only by widening (b) beyond this formula is a failure.

## 6. Solver, identifiability and status levels

### 6.1 Solver

- **Rows**: two per included measurement (eₓ and eᵧ from section 5.1), each divided by that measurement’s uncertainty σ and multiplied by the square root of its robust weight (section 7), so the weight enters the sum of squares once.
- **Columns**: all six terms, each scaled to unit length before solving. A column that is exactly zero (NP when every δ is 0) is dropped and its term reported as not supported, since scaling it would give NaN.
- **Method**: singular value decomposition of the scaled design matrix. Normal equations (AᵀA) are never formed. SVD gives the solution, the rank and the condition number in one step. The engine references only the .NET base library, which has no SVD, so the solver is self-written: a one-sided Jacobi (Hestenes) SVD, which is short, numerically robust and fast for six columns and a few hundred rows. No third-party maths package is added. Its results are checked against reference solutions computed offline with LAPACK (NumPy’s numpy.linalg.lstsq and svd), checked into the test project as fixture files together with the script that made them; solutions must match within 1e−9 relative, singular values within 1e−10 relative. A QR solve may be used for speed only if it passes the same fixtures.
- **Rank**: singular values below max(rows, columns) · machine epsilon · largest singular value count as zero. A rank-deficient term set is never reported as a solution.
- **Normalised condition number** = largest ÷ smallest singular value of the column-scaled matrix.
- **Covariance and priors**: s² is the weighted residual variance of the **data rows** over degrees of freedom (2n − rank of the data rows, n included measurements), found first from the six-column fit of section 6.2. The data rows are then rescaled by s (their σ become s·σ, with the systematic noise floor of section 7.1 added after the rescaling, σ′² = (s·σ)² + floor², so the rescaling does not cancel it) and the fit is solved again with the CH/NP prior rows left in absolute units, so a mount that scatters less than its stated σ does not shrink the priors with it (a true scatter of 2″ against σ = 10″ would otherwise report a 15′ prior as 3′). The covariance of that solve (unscaled back to arcsec²) is the reported one. With fewer than 4 degrees of freedom, no uncertainties are reported and no term counts as determined.
- **Outputs** for every fit: rank, condition number, values, standard errors, the full covariance and correlation matrices, weighted and unweighted RMS (total, RA, Dec), per-measurement eₓ/eᵧ residuals and robust weights, degrees of freedom.

### 6.2 Which terms are fitted

Term sets form a ladder that decides what the data **supports**: {IH, ID} → {IH, ID, MA, ME} → {IH, ID, CH, MA, ME} → all six. **The fit itself always has six columns plus priors (revision 2.6).** The values, standard errors, residuals and predictions reported and used everywhere come from one fit with all six columns and the CH/NP prior rows, so a CH or NP that the data does constrain (after a meridian flip, or with a second declination, CH + NP sin δ is no longer constant) is estimated and never left at a wrong fixed value. The ladder only decides which terms may be called determined. A review run showed that fitting four columns with CH and NP held fixed leaves ME biased by tens of arcseconds and every post-flip prediction missing by the cone error, and that taking s² from a four-column fit inflates every standard error until MA and ME can never be determined. **Priors in every fit.** CH and NP always enter as weak prior rows: the carried-forward value and its standard error (section 11) when the model has one, otherwise 0 ± 15′ (a setting; the default is provisional, see D9). The prior is never switched on or off by whether a term is determined; it is simply always there, so reported values and their ± always include what is known about CH and NP, and the polar figure never ignores them.

**Determination is judged on the data alone.** Prior rows would make every term set look well conditioned, so every identifiability figure is computed from the data rows only, in a second solve without the priors: the rank and condition number that choose the term set (largest set full rank with condition number under 1,000), the “condition < 100” rule for Measurement Trusted, and the “term determined” tests (standard error under 60″, absolute correlation under 0.95, leave-one-out stability). So the ladder still stops at the four-term (or five-term) rung when this frame’s data can’t separate CH and NP, and a carried-forward CH with a small standard error never counts as determined without this frame’s own data. The residual variance s² comes from the six-column fit’s data-row residuals, with degrees of freedom = 2n − rank of the data rows (not 2n − 6: when the data can’t separate IH, CH and NP the rank is lower); prior rows add nothing to the point count or the degrees of freedom.

**Which standard error the determined test uses.** Rank, condition number and the term-set choice come from the data-only solve, as above, and so do the correlation and leave-one-out tests. The *standard-error* test (under 60″) uses the reported, prior-inclusive standard error, the same one the headline shows. When the data can only support four terms, the data-only standard error of MA and ME ignores what CH and NP could be doing; the prior-inclusive one doesn’t, so MA and ME are never called determined on a smaller ± than the user sees. CH and NP themselves count as determined only when they are in the data-only term set and pass all three tests.

**What Fitted needs (revision 2.5).** On the on-sky equations the IH, CH and NP columns are cos δ, 1 and sin δ, which are constants for a single target on one pier side, so six terms are not solvable from one target (exactly degenerate: a condition number of 1e16 to 1e18 in floating point), and a second pier side of the same target separates IH but leaves CH and NP degenerate. A portable night on one target is the case Polar Trusted exists for, so Fitted cannot need six terms. Fitted needs only that the term set chosen from the data-only solve include {IH, ID, MA, ME}: full rank, condition number under 1,000, at least 5 included measurements and 4 or more degrees of freedom. Terms outside the set (CH and NP when the data can’t separate them) are not fitted from data: they are estimated only as far as their priors allow, are shown as “carried forward” or “prior-dominated”, and are never determined. Predictions, move detection and Polar Trusted key off this Fitted status. Collecting means even the four-term set is not supported (rank deficient or condition number over 1,000). A short hour-angle span does not by itself cause it: the engine build found six syncs in 20 minutes on one target give a condition number of about 120 and status Fitted, with MA and ME standard errors of several arcminutes, so it is the standard-error and 3 h span tests of section 6.3 that withhold the polar figures. Likewise IH is not determined on a single-target night, because it is confounded with CH and only the CH prior pins it.

### 6.3 Three levels, kept apart

| Level | Means | Test |
| --- | --- | --- |
| **Solvable** | A unique solution exists | Full rank for the term set; at least 3 included measurements for six terms (zero degrees of freedom, so no uncertainties). Shown as estimates (“≈”), and the status stays Collecting until Fitted |
| **Term determined** | This one term is pinned down | Status at least Fitted (4 or more degrees of freedom); the term is in the data-supported set; prior-inclusive standard error under 60″ (section 6.2); for CH, NP, MA and ME, absolute correlation with each other of these under 0.95 (IH and ID are exempt: the standard error already carries their correlation, and a correlation of 0.99 with a good standard error is not a failure; the cure is a point on the other pier side, section 6.4); every leave-one-out refit stays within 3 standard errors (2 would fail 8% to 13% of perfect 12-point datasets, and the test is repeated at every fit); a term loses “determined” only after failing in 2 consecutive fits, so the status does not flicker; MA and ME also need an hour-angle span of at least 3 h |
| **Measurement Trusted** | The whole model is fit to report as a measurement | All the conditions in 6.5 |

A solvable system is never shown as trustworthy; three measurements make six terms solvable but not determined.

### 6.4 Correlations to watch

| Pair | When it is strong | Measurement that breaks it |
| --- | --- | --- |
| IH – CH | All measurements near the equator (cos δ ≈ 1), or all on one pier side | A point on the other pier side (there cos δₘ is negative while CH’s column is still 1), and not a spread in Dec alone: on one pier side even Dec −30° to +70° left IH–CH at −0.98 to −1.00 in the review’s runs |
| CH – NP | All measurements near the pole (sin δ ≈ 1) | Points near the equator |
| NP – MA/ME | Narrow hour-angle spread | Points 3 h or more either side of the meridian |
| ID – ME | Narrow hour-angle spread, or all on one pier side | Points 3 h or more either side of the meridian, or a point on the other pier side (cos hₘ changes sign there) |

The card names the strongest correlation over 0.9 and the measurement that would break it. A review run found that one pier side alone, even over Dec −30° to +70° and 8 h, can leave IH–CH near −0.99 and ID–ME near −0.94, while the same points split across both sides gave every correlation under about 0.5. **Advisory correlations** (the card text above, and the 0.9 list in the `gs` action) are computed from the six-term data-only solve whenever it has full rank, whatever term set the ladder chose, so CH–NP and IH–CH are named even when they are not in the set. At Dec near 0 on one side, ME’s standard error is 160″ to 220″ at 3 h and MA–ME correlate 0.93 to 0.98 off the meridian; Polar Trusted there needs the flip, and the card says so. So “both pier sides” is the card’s standing advice and a condition of Measurement Trusted (section 6.5); the figures are checked in section 15.1.

### 6.5 Status levels

| Status | Set when |
| --- | --- |
| **Collecting** | The four-term set {IH, ID, MA, ME} is not yet supported by the data (section 6.2) |
| **Fitted** | The data-supported term set includes at least {IH, ID, MA, ME}, with at least 5 included measurements (4 or more degrees of freedom), so the RMS and standard errors mean something; CH and NP are fitted only if the data supports them, and some terms may still be estimates |
| **Measurement Trusted** | At least 12 included valid measurements, with at least 3 on each pier side; hour-angle span ≥ 4 h; declination span ≥ 40° with at least one point within ±20° of the equator (CH and NP separate poorly without one: CH–NP was about −0.97 over Dec 20° to 70°); all six terms determined; condition number < 100; post-fit RMS < 60″; prediction RMS < 60″ over the last 6 predictions (a frame reaches Fitted at 5 measurements, so 12 give 7); MA and ME agree with the drift reference (below); and, for a Permanent pier model only, every determined term agrees across at least two sessions of this frame. Each agreement is **one combined F test** per comparison at the 99% level, not a separate 2σ test per term: eight stacked 2σ tests would fail a perfect mount about 30% of the time. It is F and not χ² because s² is estimated (a χ² at the “99%” level would falsely reject 2.6% to 6.1% of perfect fits). Cross-session: each session’s data-only fit (so a shared prior does not correlate them) is compared with the previous session’s over the terms determined in both, T = ΔᵀC⁻¹Δ with C the sum of the two covariances, rejected when T / k exceeds the 99% point of F(k, ν), k the number of terms and ν the smaller of the two fits’ degrees of freedom; sessions are compared in pairs, each with the one before. Drift: the same form with k the number of verified stars (1 or 2) and ν the model’s degrees of freedom; the drift run’s slope standard error is taken as known. A Portable model starts a new frame at nearly every setup, so it relies on the drift agreement instead and can reach Measurement Trusted within one session |
| **Suspect** | A flag on a Fitted or higher model. Set by: two prediction misses in a row, each over the miss limit (section 13) (the floor keeps periodic error alone from tripping a tight model); or post-fit RMS more than doubled and up by over 30″ against the post-fit RMS at the last time the model was not Suspect (a latched reference, so the trigger doesn’t clear itself at the next fit), with at least 8 degrees of freedom; or integrity Uncertain. Predictions continue while it is set, because they are how it clears: it is cleared when integrity is Valid, the next 2 predictions are both under the miss limit and the RMS is back within twice the latched reference. When Uncertain resolves through two agreeing syncs (section 3.3), those two syncs are the 2 predictions; no further ones are demanded |
| **Correction Eligible** | Stage 2 only. The field exists in results and files and is always false in Stage 1 |

**Polar Trusted.** Measurement Trusted needs all six terms from this frame’s data and a 40° declination spread, which a portable night on one target almost never has. So MA and ME have a level of their own, **Polar Trusted**, reached when all of these hold: integrity Valid; MA and ME determined (prior-inclusive standard error under 60″, section 6.2); hour-angle span at least 3 h; at least 10 included data measurements (so that 5 predictions exist); prediction RMS under 60″ over the last 5 predictions; and agreement with this frame’s drift reference (below), by the F test above. Polar Trusted says nothing about CH, NP, IH or ID. Measurement Trusted implies Polar Trusted. Like every threshold, these are settings.

A session is a run of measurements with no gap over 6 hours. Spans are measured on the circle (hour angle) and as max − min (declination). All thresholds are settings with these defaults, to be confirmed with simulator and real data.

**Drift alignment and pole adjustment.** Drift alignment exists to move the pole, and moving it changes MA and ME. In a normal portable night the user drift-aligns first and then images for hours, so the drift reading taken before the adjustment belongs to a frame with no syncs and can’t be compared with anything. Instead: when the user adjusts the pole (the drift helper’s adjust step is confirmed, or **Pole adjusted** is pressed on the card), a new frame starts with reason `poleAdjusted`, CH and NP carried forward. The drift card’s **final residual**, measured after the last adjustment and before imaging, is stored as that new frame’s drift reference. MA and ME fitted from the night’s syncs in that frame are compared with it as in the next paragraph. Only a residual measured after the last adjustment counts; pressing Pole adjusted again discards it until a new residual is measured.

**Comparing the drift figure with MA and ME (revised in 2.5).** The drift card’s result is not signed: its polar error in arcminutes is never negative (`PolarError.Arcminutes`), the sign of a drift sample depends on the camera, and direction comes from a nudge test (keep turning, turn the other way). There are no “turn east, raise” figures to convert, and the card’s division by cos Dec does not follow from section 5, where eᵧ = ME cos h − MA sin h has no declination dependence. So the comparison is made in **drift-rate space**, where no sign is needed. From the fitted MA and ME predict the declination drift rate at the drift star’s hour angle and declination, |dδ/dt| = |ω (ME sin h + MA cos h) + the refraction rate| (ω the sidereal rate; the signed time derivative of eᵧ, with the signed refraction-rate term below added **before** the absolute value is taken), and compare it with the measured |slope| ± `SlopeStandardError` of the drift run (`DriftFit` already has it). The two stars of the drift method (altitude and azimuth) are two comparisons, joined in the one F test; the star away from the meridian also picks up MA cos h, which the formula includes. **What the card must provide.** `polar-tab.md` ends each star at its own last re-measure, so the azimuth star’s residual is measured before the altitude adjustments, and only a residual after the last adjustment counts. The comparison therefore needs a final verify pass on both stars after the last adjustment, a change to the Drift alignment card to be specified with it; with one verified star only that star’s comparison is made (k = 1). A signed comparison needs the card to report the sign, a further change; until then the test is sign-blind and cannot tell MA from −MA, and the card says so. In the southern hemisphere the formula comes from the D2 derivation, and the D2 release gate checks it in the simulator.

**Refraction in the drift reference.** A nulled drift is nulled on the refracted sky, while MA and ME refer to the true pole. A review estimated the effect at about 3.9′ of equivalent ME at latitude 45° and an hour angle of ±4 h (altitude about 21°), so a “final residual ≈ 0” reference would reject a correct model. The predicted rate therefore includes a refraction-rate term, computed with the routine of section 8 at the star’s altitude, and the reference is the measured rate, not zero. The derivation goes in the derivation note and the size is checked in the simulator with refraction on.

The drift card must also give an uncertainty. Each drift axis is a straight-line fit of PHD2’s declination drift against time, so the standard error of its slope, kept as a rate (arcseconds per minute; no conversion to arcminutes, whose division by cos Dec this section rejects), is the drift figure’s standard error. If a run is too short or too noisy to give one (fewer than 20 guide steps, or a slope standard error above 0.26″/min, about 1′ of polar error at the 3.81 arcminutes per arcsecond-per-minute of `DriftMath`; the card’s `Noisy` flag, R² < 0.5, is always true for a nulled drift and plays no part here; the limit is absolute, a setting, and not a fraction of the slope, because the final residual after adjusting is small by design, so its slope is near zero and a relative test would reject exactly the reading this reference needs), the drift result is shown but can’t be used as a drift reference. The predicted rate’s standard error comes from the MA/ME covariance, and the comparison uses √(predicted-rate SE² + drift SE²).

**Measurement Trusted never means the model may change pointing.**

## 7. Outliers and measurement quality

Every measurement is kept forever (until its model or frame is deleted by the user); exclusion only changes whether it enters the fit, and always records why.

### 7.1 Measurement uncertainty

| Source | Default σ (each axis) | Why |
| --- | --- | --- |
| ASCOM client sync | 10″ | Usually a plate solve |
| Web UI or phone sync | 60″ | Usually centring by eye |
| Mount API sync | 10″ | Scripts and tools |

Defaults are settings; a per-client override list (by ASCOM client name) can set, for example, 5″ for a known plate-solving app. No σ below 2″ is used. **Systematic noise.** Periodic error (about ±15″ for a typical worm, correlated over minutes) and declination backlash after GoTos from different directions (up to arcminutes) are the main noise in eₓ and eᵧ and are not independent between syncs, so standard errors from independent σ are optimistic. A **systematic noise floor** (a setting, default 15″, provisional) is added in quadrature to every measurement’s σ **after** the rescaling by s of section 6.1 (before it, the rescaling would cancel the floor, since only σ ratios would matter). The “within 30% of the scatter” test of section 15.1 applies to independent noise only; a second run with injected periodic error and backlash checks that the floor keeps the reported standard errors from being more than 2× too small.

### 7.2 Robust fitting

- Iteratively reweighted least squares around the SVD solver of section 6.
- **Huber** weights by default (tuning constant 1.5); **Tukey biweight** (4.685) as a setting.
- RA and Dec residuals are standardised **separately**: each is divided by the measurement’s σ to give z, then by that axis’s robust scale s\_r, in σ units: s\_r = max(1.4826 × median absolute deviation of z, 0.5). The floor keeps a noise-free run (simulator, synthetic data) from collapsing the scale to zero and making every weight arbitrary or NaN.
- Until 8 measurements are included, s\_r is fixed at max(1, 30″ ÷ σ), so a few bad early points can’t set the scale.
- Huber weight w = min(1, c / |u|) with u = z / s\_r and c = 1.5, or Tukey’s biweight with c = 4.685. The two weight curves differ, so the outlier limit below is stated in scale units, not as a weight.
- Stop when no weight changes by more than 1e−4, or after 20 iterations (logged if reached).

### 7.3 Exclusion rules

| Rule | Reason recorded | Undoable by user |
| --- | --- | --- |
| Error over max(10′, 6 × s\_r × σ) from the current robust fit with the largest determined term set, the measurement itself left out (needs at least 6 included measurements). With fewer, only errors beyond the sync size limit, or 5° when that limit is off, count as gross. A real polar error of 30′ or more is absorbed by MA and ME in that fit, so it is never mistaken for a gross error | `gross` | Yes |
| Leave-one-out standardised residual |z| / s\_r over 4 in either axis, a setting and the same for Huber and Tukey (a weight under 0.1 would mean 15 scale units for Huber but 3.9 for Tukey); needs at least 8 included measurements | `outlier` | Yes |
| User excludes it | `user` | Yes |
| Target below the lowest altitude setting | `belowAltitude` | No (change the setting) |
| Polar distance under 0.5° | `nearPole` | No |
| A newer measurement within 1° and 10 min | `superseded` | Yes |
| Over the fitted-measurement limit (newest 100), thinned to keep coverage (below) | `agedOut` | No (raise the limit) |
| Taken while integrity is Uncertain | `provisional` | Resolved by section 3 |

**Stable exclusions.** Outlier flags are decided once per fit, after the robust iterations converge, using each measurement’s leave-one-out residual (its error against a fit made without it), so excluding one point can’t flip others in and out. A flag stays until the next new measurement or a user action. No `outlier` flag is set below 8 included measurements; until then only `gross` applies.

**Large syncs.** The sync size limit (`SyncLimitDegrees`) can be off, so a sync of any size can reach the record. A wrong-star sync is caught by the `gross` rule and kept, excluded, with its reason.

**Thinning.** Over the limit, the oldest measurement is aged out, except that the measurements holding the extremes of coverage are never aged out: the most easterly and most westerly hour angle on each pier side and the highest and lowest declination. Hour-angle and declination spans therefore never shrink by thinning.

### 7.4 Four kinds of disagreement, treated differently

| Kind | How it shows | What happens |
| --- | --- | --- |
| **Isolated bad sync** | One measurement far off; its neighbours fit | Down-weighted and, if needed, excluded as `outlier` |
| **Systematic model error** | Residuals trend with h or δ (absolute correlation over 0.6 across 10 or more measurements), stable over time | Not outliers. Card shows “Unmodelled pattern — possibly flexure” with the residual plots; nothing excluded |
| **Mechanical configuration change** | New measurements need different CH/NP while MA/ME fit as before (a refit on the newest 6 differs from the model by over 3 standard errors in CH or NP only) | Card asks “Telescope changed or re-seated?” and offers **Switch model**. Never switches by itself. This row catches a slower change found by a fit made while Valid; a sudden change arrives through the combined prompt of the next row |
| **Position reference change** | The first 2 syncs after connecting, or 2 in a row at any time, both miss their prediction by over the miss limit (section 13) in mechanical (Δh, Δδₘ) directions within 45° of each other (not the on-sky eₓ, whose sign flips with the pier side). The 120″ floor keeps normal night-to-night jitter on a well-fitted mount from triggering it | Integrity becomes Uncertain and move detection runs: one combined prompt, “Mount moved or re-aligned, or telescope changed or re-seated?”, with two answers: **Moved or re-aligned** (a new frame) and **Telescope changed** (offers Switch model, never automatic), because a cone change of over 2′ produces the same two same-direction misses as a clutch slip and the two can’t be told apart from the misses alone; if unanswered after 2 more disagreeing syncs, a new frame starts (section 11) |

**When move detection runs.** Move detection compares a sync with the model’s prediction, so it needs a prediction worth trusting. Before the model reaches Fitted there is none (prediction rules, section 13), and a miss can’t be told apart from an unfinished fit.

| Model status and integrity | Move detection |
| --- | --- |
| Collecting (any integrity) | Off. Measurements are still recorded. Card and log: “Move detection unavailable: model not yet fitted” |
| Fitted or Measurement Trusted, integrity Valid | On, using the current fit and its prediction RMS. Until 3 predictions exist the threshold is the 120″ floor alone |
| Integrity Uncertain, the frame reached Fitted while Valid | Only the Resolving Uncertain check of section 3.3, using the last fit made while integrity was Valid. The model is not treated as reliable: new points are provisional, status cannot rise, and nothing is reported as a measurement until the frame is Valid again |
| Integrity Uncertain, the frame never reached Fitted | No prediction exists, so the frame resolves by self-consistency instead of starting a new one at once. New syncs stay provisional and the frame stays open. After 2 provisional syncs, an IH/ID-only fit is made to all the frame’s measurements, the earlier valid ones and the provisional ones together. If every leftover is under max(3σ, 180″) the frame becomes Valid and the provisional points join it; a move between sessions shows as a step between the two groups and fails the test. If any leftover is over it, the frame becomes Invalid and a new frame starts, taking the provisional points with it (CH and NP carried forward). The floor is 180″, not the 120″ of section 7.4, because the IH/ID-only fit also leaves a few arcminutes of any real polar error. A permanent-pier user who never parks therefore keeps one frame across sessions instead of starting a new one at every connect. The test can call an unmoved mount “moved” when its cone or polar error is over about 3′ and the two groups sample different parts of the sky; that fails safe, because the cost is a new frame (continuity lost) and never a false Valid, and how often it happens is part of the acceptance |
| Integrity Invalid | Off |

A change in whether move detection is available is logged once (`PointingModel|MoveDetection|On` or `Off` with the reason) and shown as a line on the card, never as an alert.

**Acceptance**: in the simulator, a clutch move while the model is Collecting raises no move-detection prompt and no notice, and the card says move detection is unavailable; the same clutch move after the model reaches Fitted raises the prompt within 2 syncs; a clutch move while Uncertain in a frame that was Fitted is caught by the Resolving Uncertain check; a power loss before the first fit starts a new frame at the next sync without a prompt (Portable), or makes the frame Uncertain and resolves by the self-consistency check (Permanent pier); for a frame that never reached Fitted and is Uncertain after a connect, 2 syncs on an unmoved mount make the frame Valid and keep one frame, while the same 2 syncs after a simulated clutch move of 5′ in hour angle start a new frame holding those 2 syncs.

**Acceptance**: with 3 deliberate 20′ bad syncs among 20 good ones, all six terms stay within their tolerance and the 3 are marked `gross` or `outlier`; with 2 bad syncs as the first two of a frame, the final fit matches the fit without them within 2 standard errors; a simulated flexure term produces the “Unmodelled pattern” flag and no exclusions.

## 8. Refraction and atmospheric conditions

The sky is refracted; a sync target may or may not be. Uncorrected, refraction looks like a polar elevation error (it lifts everything towards the zenith), and adding it twice does the same in the other direction. So it is handled explicitly and exactly once.

- **Already refracted?** Each measurement records targetRefracted: true when the conversion PointingLayer actually performed for that sync applied refraction (J2000 coordinate system with Refraction on), false otherwise. It is taken from the call that was made, not worked out afterwards from the settings. The model adds refraction only to measurements where targetRefracted is false; where it is true, the correction recorded is 0 and the routine’s own value is stored for reference only. Changing the slot’s Refraction or coordinate-system setting never alters stored measurements.
- **Same routine as GS.Mounts, run in the host**: refraction is computed in the host (Core or Infrastructure), never in the engine, which references only the base library. The routine is the one `PointingLayer` already uses on the J2000 path (ASCOM’s `Transform` through `AscomCelestialTransform`), not the separate Meeus refraction class the pole-star clock uses, so one formula serves everywhere. The host hands the engine the corrected target with the correction recorded. The routine’s name and version are stored with each measurement.
- **Recorded per measurement**: temperature (°C), pressure (hPa), relative humidity (%) when known, the source of each (site setting, standard atmosphere, or a future weather device), target altitude, targetRefracted, and the refraction correction the model applied (arcsec, 0 when the target was already refracted).
- **Defaults**: the site’s temperature and pressure if set; otherwise 10 °C and pressure from site elevation by the standard atmosphere; humidity 0% when unknown. A measurement on defaults is marked `atmosphereEstimated`.
- **Applied** to the target before the error is computed, as a correction towards the zenith in (h, δ).
- **Reproducible**: refitting old measurements uses their recorded atmosphere and routine version, never today’s settings, unless the user chooses **Recompute refraction** for a frame (logged, and the previous values are kept in the file).
- **Low altitude**: measurements below the lowest-altitude setting (default 15°) are excluded (`belowAltitude`). Between that and 30° their σ is multiplied by 1/sin(altitude) / 2 (at least 1), so refraction and seeing errors there carry less weight.
- **Refraction off** setting stays for users whose plate-solving app already corrects for it; changing it requires a refit and is logged.

**Acceptance**: a simulator run with refraction on in the simulator and off in the model shows a spurious ME within 20% of the first-order equivalent the test computes from the simulator’s own refraction (not a pure ME: about k·cot φ near the pole plus a tan z pattern that may raise “Unmodelled pattern”); with both on, ME is recovered within 2″; with J2000 targets and Refraction on in the slot (target already refracted) plus refraction in the simulator, ME is recovered within 2″ and no correction is applied twice; the same run with targetRefracted wrongly forced false shows the spurious ME of the expected size, so the test can tell the two apart; refitting a stored frame after changing the site temperature gives identical results unless Recompute refraction is chosen.

## 9. Architecture: standalone engine

The mathematics is a standalone engine with no dependency on the UI, ASCOM, COM or mount communication, so it can be unit-tested alone and reused by the simulator and GS.TestHarness.

```text
GS.Mounts.PointingModel            (new project; references only the .NET base library)
  Models/        PointingModelDefinition, PointingModelFrame, PointingModelPoint,
                 PointingModelResult, AtmosphereRecord, ModelStatus
  Mathematics/   PointingModelEquations, LeastSquaresSolver (self-written one-sided Jacobi SVD), CovarianceCalculator,
                 ResidualCalculator, RobustWeights (Huber, Tukey), Identifiability
  Validation/    ModelValidator (levels and status), PredictionValidator, AnomalyClassifier

GS.Mounts.Infrastructure/PointingModel   (existing project)
  PointingModelService    one per slot; owns the worker thread and the current result
  FrameManager            raw frame, unwrapping, offsets, integrity states (section 3)
  PointingModelStorage    files, schema migration, atomic writes, backups (section 10)
  PointingModelFitter     runs the engine on the worker thread

GS.Mounts.Core/Pointing   (existing)  capture hook in MountSync / PointingLayer.Sync
GS.Mounts.LocalServer     gs.pointingmodel action
GS.Mounts.WebUI           PointingModelCard (Polar tab), history and compare views, phone line
```

- **Dependencies** point one way: Infrastructure, Core hook, LocalServer and WebUI may use the engine; the engine uses none of them. A build check (an architecture test) fails if `GS.Mounts.PointingModel` references anything beyond the base library.
- **Threads**: the capture hook copies values and posts them to the slot’s service queue, nothing more. All fitting, classification and file writing run on one background worker per slot at below-normal priority, never on COM, link, pulse or UI threads. Fits are coalesced: if several measurements arrive during a fit, the next fit uses all of them.
- **Results** are immutable `PointingModelResult` objects swapped in atomically; the UI and the `gs` action read the latest without locks shared with mount control.
- **Names** follow GS.Mounts’ existing conventions (one public type per file, `I*` interfaces only where a fake is needed in tests).

**Acceptance**: the engine’s test project runs with no GS.Mounts project other than the engine referenced; the architecture test passes; thread-name assertions in tests show fitting never runs on `Link-*` or `Pulse-*` threads.

## 10. Storage, versioning and data integrity

### 10.1 Files

- Same layout as PEC (a folder per mount): `PointingModels\Mount{N}\{name}.json`, the model file: the model’s own fields (section 10.2). It is small and is rewritten (atomically) only when one of those changes, never on every sync. Beside it, {name}.points.jsonl: an append-only log, one JSON line per measurement and per later change to one (excluded, included, superseded). It is rewritten only when a series is deleted, so a sync costs one short append however long the history. And one frame.json per slot holding the live frame state (U, O, R, last counts, integrity), a few hundred bytes.
- **File names**: the model name with characters invalid in Windows file names replaced by `_`, trimmed, at most 64 characters; reserved names (`CON`, `NUL`, …) get a `_` suffix. A name that would clash with an existing file gets “ (2)”, “ (3)”, … The model’s own id inside the file is what links frames and settings, so renaming a model renames its file without breaking anything.
- The active model per slot is stored in the slot’s settings, by model id.
- `PointingModels\Mount{N}\deleted\`: deleted model files, kept 30 days for Undo (section 11).
- `PointingModels\Mount{N}\corrupt\`: files that failed validation (section 10.3).

### 10.2 Model file contents

| Field | Notes |
| --- | --- |
| `SchemaVersion` | Integer, from 1; none means 1. The name is matched exactly and must never change |
| `appVersion` | Not written: a model file does not say which version wrote it |
| `Id`, `Name`, `Telescope`, `Note` | The id is what links the model to the slot’s settings |
| `PermanentPier` | True for a permanent pier, false for a portable setup |
| `DefaultSiteId` | From the sites manager, or null |
| `Fingerprint` | `DriverId`, `StepsAxis1`, `StepsAxis2`, `Alignment`, `Southern`; or null |
| `CreatedUtc`, `ModifiedUtc` | ISO 8601 |
| `CarryFromUtc`, `RateFromUtc`, `OtherMountUtc` | Older series are left out of CH and NP, score, copying |
| `CopyFrom`, `CopyInto` | A series being copied forward, and the series it goes into |

The file holds nothing else. Measurements are in the model’s append-only points log (section 10.1), each with the
`FrameId` of its series. The live frame is in frame.json. The settings of the fit are among the slot’s settings.

### 10.3 Integrity rules

- **Atomic writes**: write `{file}.tmp`, flush to disk, then `File.Replace` onto the real file keeping `{file}.bak`. A
  `.bak` that is in a newer format, or held by another program, is not written over: the file is replaced and the one
  before is not kept. For a model the user is told so, once for each file on a connection. While another program holds
  the file itself, the write is tried again for about a second. Before each try the file there is looked at: one that
  proves to be in a newer format is not replaced. The
  previous valid file survives any failed write. Points-log appends are flushed per line; on
  load a torn last line is dropped and logged. All writes happen on the slot’s worker thread after the sync has
  returned, never inside the counter write, so the 1 ms sync budget is untouched.
- **One service on the files**: a mount’s folder is read and written by one service at a time, the one that connected last. A worker still at a long fit when its connection closed is not stopped: it goes on, and saves, until the mount connects again. The new connection’s service then takes the folder, once the write the old worker is in the middle of has ended, and the old worker ends without writing again: what it had not yet saved is given up, and the log says so with a warning. Syncs that waited behind the work it was at, and were not yet recorded, are counted, and the alert of what is lost (`slot{n}.pointingmodel.lost`) says how many and of which model. Only those that would have been recorded are counted, as far as that can be told without the files, which are then the new connection’s. No model is named when the start had not ended, or when another model was chosen before a sync. Nothing is said when none would have been recorded, as with recording off, or when the start had already failed for a reason of its own, which has its own alert. A run of writes that belong together (a series copied forward, the syncs an undo moves, a model taken for this mount) is finished before the folder changes hands or is not begun. If that write has not ended after 10 s the new service does not start, and the mount is connected without the model, as when it cannot start for any other reason.
- **What a crash means**: writing ahead of the counter write would break the sync budget, so the spec does not promise that the frame state on disk matches the controller after a crash. Instead frame.json carries a clean-exit flag, cleared synchronously during connect: before connect returns and before any counter write is allowed, so a crash right after the first sync can’t leave a stale “clean” flag on disk. (A connect that goes on past its 30 s returns before the flag is cleared. That does no harm: the server’s connect marks a saved frame Uncertain whatever the flag says.) Connect has no 1 ms budget, so this costs nothing that matters. It is set only while the mount is parked or disconnected: at park, at an orderly disconnect and on every orderly shutdown of the server. It is cleared again at unpark and before the next move, so a crash while observing after an earlier park can’t look clean, and a disconnect caused by a lost link or lost power (the `IOException` of the mid-session power check) never sets it. Orderly shutdown means: the Windows session ending (logoff or shutdown), a service stop and an update restart, after the axes have been stopped and before the process exits (the same path that raises the “process is ending” notice). If the synchronous write fails, connect still succeeds but the frame is Uncertain. If it is not set at the next connect, the frame is Uncertain and is confirmed by the normal two-sync rule (section 3.3), never silently Valid.
- **Write failure**: what could not be written is kept, is in use and is tried again; the existing file is never
  deleted or truncated.
  - A sync, or a change to which are used, is tried once as it is taken, so that the next sync does not wait. It is
    tried again with the next one, whenever the frame is saved (at least every 30 s while the position is read), for
    about a second before its model is renamed, deleted, copied, exported or left for another, and for about a second
    as the mount disconnects or the server stops. It belongs to its model, whatever its file is called by then. From
    the third try in a row that fails for a model, the user is told of that model, until its syncs are written. With
    several the alert names each, and follows as one is written or the reason becomes another.
  - The frame is tried for about a second at each save. The user is told at the second save in a row that fails, or at
    once when the mount disconnects.
  - What still cannot be written at the very end is lost. That is said in an alert of its own
    (`slot{n}.pointingmodel.lost`), with how many syncs and of which model, which stays until it is read. What is lost
    later is added to an alert not yet read, and takes the place of nothing there.
- **Validation before load**: typed deserialisation, then these checks. A model file: `SchemaVersion` is the current
  one, `Id` is not empty, `Name` is not empty, and `Telescope` and `Note` are there. frame.json: `SchemaVersion` is the
  current one, `FrameId` is not empty, `Raw`, `Offset`, `LastCount`, `Reference`, `StepsPerRevolution` and `Modulus`
  each hold two numbers, and the last two are above zero. A model file or frame.json that was read and fails is moved
  to `corrupt\` with a timestamp and its `.bak` is tried; a `.bak` that fails goes there too. The session log says so.
  Nothing is silently discarded. A line of the points log that cannot be read, or whose numbers or series are not
  sound, is dropped and logged. A sync that is in the log twice counts once. Only import refuses a file in which two
  measurements have the same id.
- **Held files** (added 2026-12-26): a model file or frame.json that is there but cannot be opened just now is left
  where it is, its `.bak` is not used in its place, and it is said. Until then it was treated as damaged.
  - At a connect a held file is waited for, for about a second; several held model files cost the wait of one. The
    points log of the model in use is waited for too.
  - If a model file is still held, the alert names the file and the model in use instead, and says to choose the other
    again once the file is let go. It is looked for when the frame is saved, and is then in the list without a new
    connect. If no other model can be read, none is made: the mount connects without the pointing model, and the alert
    says to connect it again. The same when it is the points log of the model in use that is held.
  - The points log of another model, or of a deleted one, is read only to show its score and number of syncs. While it
    is held these are not known, and nothing else is stopped.
  - A model that was read on this connection stays in the list, as it was, if its file is held later.
  - A file that is missing when it is looked for and back a moment later is read. Only one that was read and found
    damaged goes to `corrupt\`.
- **A change that cannot be saved** (a name that leaves the file’s name as it is, the telescope, note, site and the
  rest of 10.2): it stays in use, and the user is told once that it is not saved yet and why. It is tried again at the
  next change, whenever the frame is saved (at least every 30 s while the position is read), and for about a second as
  the mount disconnects or the server stops. The alert ends when it is saved, and follows the reason if that becomes
  another. If it cannot be saved at the end, it is said to be lost, as a sync is, and the log names the file. It is
  never written over a newer file or another model’s.
- **Refused actions**: a rename, delete, undo of a delete, choice, new model, copy or export that is refused, for a held
  or a newer file, is said on the page to the one who asked, with the reason, and nothing is changed. The reason is in
  English, as all that comes from the service is.
  - An export is asked for by the page first, and the file is fetched once that is allowed: of a download that is
    refused a browser says only that it failed. If the file is first held between the two, that is all that is said.
  - A model’s points log is read before the model is put in use, so one that cannot be read is not chosen and the one
    in use stays as it was. The model in use is not deleted while none of the others can be read to take its place.
  - A rename or delete is also refused while a sync that waits cannot be written to the points log. So is any other
    change that would move the model’s files, as one that finishes a rename that was stopped part way.
  - A request the worker has not come to when the next connection takes the files is refused. If the one who asked had
    stopped waiting by then, it is said by the alert of what is lost.
- **Moving a model’s files** (rename, delete, undo): the points log is copied to its new place first, the backups and
  then the model file are moved, and the old points log is deleted last. Wherever this is stopped, as by the computer
  going off, the model is there once and has all its syncs; at worst a spare copy of the log is left and the newest
  backup is not. When a file is refused, those moved before it are put back.
  - A spare log with nothing in it that the model’s own lacks does not take the name: the next rename or undo writes
    over it. A deleted model with no log of its own takes back one that has its name, unless that is a copy of another
    model’s, one in the list or one deleted. The log then names the file that was left, and the one it is a copy of.
  - A `deleted\` folder with a points log and no model file is not cleared after 30 days.
  - A copy is made of the log first too. If the log cannot be read, no model is made.
- **When the alert ends**: `slot{n}.pointingmodel.files` ends when what it told of is put right, and at a connect that
  finds nothing wrong. When only a part is, the rest is listed again without a sound. That a model was saved with no
  new backup is told once and does not come back with it.
- **A slow connect**: the mount’s connection waits 30 s at most for the model. After that the mount is connected, the
  model goes on starting, the syncs taken meanwhile wait for it, and the alert says that it is not ready yet. The alert
  ends when it is, or says why it could not start. The syncs that waited are then not recorded, as there is no frame to
  measure them from, and the alert says that too. If the mount connects again before the start has ended, the alert of
  what is lost says how many syncs were taken meanwhile.
- **Newer files** (built 2026-12-26; `PointingModelFormat`): a model file or frame.json with a higher `SchemaVersion` is
  left exactly as it is: not loaded, moved or written, its `.bak` not used in its place, and it is said (the alert
  `slot{n}.pointingmodel.files`). (This section said such a file is opened read-only; it is not opened.)
  - A newer model is not in the list. Another model is used, or a new one is made, and it does not take the newer file’s
    name. A deleted model’s folder that holds a newer file is not cleared after 30 days.
  - With a newer frame.json nothing is saved over it, and the mount connects without the pointing model. The same when
    frame.json is held, or is older and cannot be brought up to date.
  - The model is then not tried again on that connection, but at the next one, or when the server’s switch is turned
    off and on. There is one alert and one wait.
  - A frame.json first found at a save to be newer, or still held at the second save, is told of once. A held one is
    saved again later; a newer one is left until the next connect.
- **Older files**: a chain of steps from each older format to the current one; there are none yet. The file from before
  is kept as `{file name}.v{n}.bak`, such as `Model 1a.json.v1.bak`. If a step is missing or fails, the file is left as
  it is and said.
- **A set put back**: when a change of version puts a version’s kept set back
  ([settings-backups.md](settings-backups.md)), that version’s models and each mount’s frame.json come back with it, as
  they were last saved, or none if it had none. The models and frames that were live are in the other version’s set.
- **Fingerprint mismatch** (for example the mount type or steps per revolution changed): the model opens read-only with the difference shown. **Use with this mount** starts a new frame and updates the fingerprint; old frames stay for reference and are never fitted with the new one. Historical measurements are never silently reused with a different configuration.

### 10.4 Export and import

- **Export** writes one model as `{name}.gspm.json` in the same schema, through the browser download. Import takes
  `SchemaVersion` 1 only and refuses any other.
- **Import** validates it as in 10.3, gives it a new model id if one already exists, checks the fingerprint against the slot and opens it read-only on a mismatch.

**Acceptance**: killing the process during a write leaves a loadable file (current or `.bak`); a truncated file loads
from `.bak`; a file with a NaN loads from `.bak` or is moved to `corrupt\` and the session log says so; a version-1 file
migrates and its `{file name}.v1.bak` remains; export then import reproduces identical fit results; a points log with a
torn last line loads with that line dropped and a log entry; killing the process at any moment leaves the frame
Uncertain at the next connect, never Valid, while a logoff, a Windows shutdown, a service stop and an update restart
each leave the flag set, so a parked mount is Valid at the next connect; a crash after unpark never finds the flag set;
a mid-session power loss leaves it clear; over 1,000 simulated syncs on a model with 10,000 logged measurements, the
disk written per sync stays under 2 KB.

## 11. Models, frames and management

### 11.1 Why several models

| Changes when… | Terms |
| --- | --- |
| The mount is set up again (portable tripod, new polar alignment, another site) | IH, ID, MA, ME |
| The telescope changes, or how it sits in the saddle | CH, and NP a little |
| Only mechanical work on the mount | NP |

A **model** belongs to a telescope on a mount (“Esprit 100 on EQ6-R”); each setup is a **frame** within it. A slot can hold several models; exactly one is active.

### 11.2 Models

- **Has**: name, telescope, setup type (Portable or Permanent pier), default site, note, fingerprint, frames.
- **Active model**: chosen on the card’s back. Changing it moves nothing; it changes where new measurements go and which fit is shown.
- **Carry-forward**: when a frame starts, CH and NP enter the fit as prior rows (section 6.2) with the model’s summary values, their standard errors and the CH–NP covariance (the two are strongly correlated, −0.5 to −1, so two standard errors alone would misstate them). The summary combines **data-only estimates** from earlier frames by inverse-variance weighting: a frame contributes a term only if it was in that frame’s data-supported set and determined, with the prior left out. A frame that returned its prior unchanged adds nothing, so k single-target frames can never shrink 15′ to 15′/√k with no data. Frames are pooled only if their estimates agree (the F test of section 6.5); otherwise the most recent frame’s estimate is carried and the card says the frames disagree. They are labelled “carried forward” until the new frame determines them by itself. The model file keeps a permanent per-model CH/NP summary (value, standard error, frames used), updated after each frame, so deleting old frames or their measurements never loses it.
- **Never switched automatically.** A mechanical change (section 7.4) or a site mismatch only prompts.

### 11.3 Frames

A frame starts when: the integrity state becomes Invalid (section 3); the user presses **New setup**; move detection is unanswered after 2 further disagreeing syncs (Stage 1 only, marked “started automatically”, with **Undo** to merge it back); or the fingerprint changes and the user accepts it.

### 11.4 Management actions

| Action | What it does | Safety |
| --- | --- | --- |
| New / rename / copy | As for named PEC files | — |
| **Export / Import** | Section 10.4 | Import validated, fingerprint checked |
| **Compare models** | Two models side by side: each term with ± and the difference in standard errors; RMS; measurement counts and coverage | Read-only |
| **Compare frames** | Same, for two frames of one model, plus which terms changed significantly (over 3 combined standard errors) | Read-only |
| **Reset frame** | Same as New setup: closes the current frame, starts a new one; the old frame stays | Confirm dialog |
| **Reset model** | Closes every frame and starts a fresh one; keeps the model’s name, settings and old frames for reference; CH/NP carry-forward is not used after a reset | Confirm dialog |
| **Delete series** | The trash can on a row of the history’s series table: that frame’s records leave the active model’s points log, history and carry-forward; the current frame has none. The log as it was is kept beside it as `.bak` | Confirm dialog naming the series, model and count; no undo in the app |
| **Delete model** | Moves the file to `deleted\` with a timestamp; **Undo** on the card for 30 days | Confirm dialog naming the model and its measurement count |

**Acceptance**: two models on one slot keep separate measurements; a new frame starts with carried-forward CH and NP and shows a determined polar error once its syncs span 3 h of hour angle, with fewer syncs than without carry-forward; until then the headline says it is waiting for hour-angle spread; deleting and undoing a model restores identical results; comparing two identical models shows all differences as 0.

### 11.5 Copy to New

An earlier series can be reopened as a new one and added to. The new series holds nothing until **3 new syncs, at least 15° apart, agree** with the old: the old series is fitted on its own (default priors), and one offset in hour angle and one in declination are solved from what the new syncs miss by, being the only things a change of the axes' zeros alters. They agree when what is left of each is within the move limit (3 predicted standard deviations or 120″), and when the changes of MA and ME, solved for beside the two offsets, come to no more than 180″ (a pole moved a few minutes of arc can otherwise leave each sync within the limit). The old syncs are then restated with that shift of the raw counts and added, marked with the series they came from; their predictions stand. Until they agree nothing is added, and the card says why.

- Offered for every earlier series with a fit (5 or more syncs) that was not sent in the other coordinates. Copying one from before the last change of tube assembly says that assembly is back: nothing is carried from the series in between, and once the copy completes they no longer rate the model. One begun before the last reset or change of tube assembly is warned about in the dialog. One taken on another mount (**Use with this mount**) is not offered.
- Only right if the mount and polar adjusters have not moved; the dialog says so. The check cannot see a move that the new syncs do not sample.
- The series copied from is kept. A series with a copy is no longer also used for carried CH and NP, and a series is dated by its own syncs, not its copied ones.
- A new series, **Cancel copy** or deleting the source gives the waiting copy up.

### 11.6 Taking back a series started by hand

- A series begun by **New sync series**, **Pole adjusted**, **Copy to New** or an answered move keeps the frame before it (`Previous` in `frame.json`), one step only. A series with no syncs in any model of the mount is passed over, so two presses are still one step back. The series is the mount’s: a model with no syncs in the one before still offers the way back.
- While the current series scores less than 1, it has a trash can: its syncs are restated into the previous frame, which takes syncs again. Copied syncs are dropped, being still in their source (where the source has been deleted they are kept, as a series of their own), and a waiting copy is given up. A doubt about the reference that arose in the series being taken back stays.
- Not offered after a lost reference (switch-off, geometry change), a reset or a change of tube assembly. There the current series' trash can empties it (same score rule), and is greyed while it has no syncs.

## 12. User interface, server switch, phone page, logging and `gs` action

The **Pointing model** flip card stays on the Polar tab beside the Pole-star clock and Drift alignment cards, using the shared `FlipCard` component.

### 12.1 Card front

- **Status badge**: Collecting, Fitted, Polar Trusted, Measurement Trusted or Suspect, with the reason. Correction Eligible is never shown in Stage 1.
- **Suitability line**: “Suitable as a measurement” only at Measurement Trusted, and “Polar error suitable as a measurement” at Polar Trusted (shown on the phone line too); otherwise what is missing (“needs 4 more syncs and 20° more declination spread”).
- **Counts and coverage**: included / excluded measurements, hour-angle span, declination span.
- **RMS**: pre-fit (IH and ID only, what single syncs leave), post-fit, and prediction RMS.
- **Polar headline**: “Polar axis 6.2′ east, 3.1′ low (±0.8′)” only when MA and ME are both determined. The ± includes the CH and NP uncertainty (section 6), and is 2·√(se² + floor²), se the larger standard error of the two and floor the systematic floor of section 6, so that what more syncs do not average out stays in it. The headline is withheld while the model is Suspect or its reference is not Valid (section 7.4). When CH and NP rest only on the default prior, the headline adds “assuming cone and non-perpendicularity under 15′”, so the figure never claims more than the data shows. Otherwise “Polar error not yet determined” and the measurement that would help. Never a precise figure the data doesn’t support.
- **Terms table**: each term with value and ±, marked **determined**, **estimate** (≈, greyed, wide ±), **carried forward**, or **not fitted**. The strongest correlation over 0.9 is named with the measurement that would break it.
- **Suspected outliers**: a list with reason and an Include / Exclude toggle.
- **Sky plot**, prediction check and before/after bar (section 13).
- **Stage 1 notice**, always visible: “Measuring only — pointing is not corrected in this version.”
- **New setup** button.

### 12.2 History and compare views

- **History**: each term against measurement count within the current frame, with its ± band, and the per-session values across frames. CH and NP should settle and stay flat; MA and ME should change only at new frames.
- **Compare**: models or frames side by side (section 11.4).

### 12.3 Card back (settings)

| Setting | Default |
| --- | --- |
| Record measurements from syncs | On |
| Robust method | Huber (Tukey optional) |
| Uncertainty by source | 10″ ASCOM, 60″ web/phone, 10″ Mount API; per-client overrides |
| Add refraction | On |
| Lowest altitude | 15° |
| Gross-error limit | max(10′, 6 × s\_r × σ) |
| Systematic noise floor | 15″ (section 7.1) |
| CH/NP prior width | 15′ (open decision D9) |
| Near-duplicate window | 1°, 10 min |
| Measurements fitted per frame | Newest 100 |
| Measurement Trusted thresholds | Section 6.5 values |
| Active model, setup type, model management | Section 11 |

### 12.4 Server switch

A **Pointing model** switch in Server Settings, **default off**. With it off: no measurements, no fitting, no worker threads, the card hidden, nothing on the Drift alignment card or phone, `gs.pointingmodel` absent from `SupportedActions` (calling it throws `ActionNotImplementedException`). Today SupportedActions comes from PerformanceFigures.ActionNames and routing from PerformanceFigures.IsAction, both fixed lists, so both become switch-aware; with the switch off (the default) SupportedActions must be byte-identical to today's, so ConformU sees no change, no `PointingModel|` log lines. Files stay on disk; switching back on resumes. Changes take effect at once and never move the mount. (A **Delete all points** button sat beside it until 2026-12-24, when the owner had it removed.) The per-slot “Record measurements” setting applies only while the switch is on, and it stops new measurement records only. Frame tracking (unwrapping, offsets and integrity) runs for every connected slot whenever the server switch is on, whatever that setting says, so turning recording back on never meets an untracked counter write.

### 12.5 Elsewhere

- **Drift alignment card**: shows MA/ME when determined, and the cross-check tick (section 13).
- **Phone page** (`/hc` pole-star clock): a read-only line under the dial with the polar headline and badge, only when the switch is on and MA and ME are determined; otherwise the badge and its reason.
- **Log** (Information): `PointingModel|measurement|...`, `PointingModel|fit|n=..|rank=..|cond=..|rms=..|status=..|IH=..|...`, `PointingModel|frame|start|reason=..`, `PointingModel|integrity|old->new|reason=..`, `PointingModel|file|...` for write failures and recoveries.
- **`gs.pointingmodel` action**: JSON with status, terms (value, standard error, determined flag), correlations over 0.9, rank, condition number, pre-fit / post-fit / prediction RMS, counts, coverage, frame id and integrity, and `correctionEligible: false`. Listed in `SupportedActions` only while the switch is on.
- **Notices**: the move-detection prompt and a change to Suspect each raise one Information-level notice through the existing notices system (docs/specs/notices.md), at most one per frame for each kind, with no sound or voice. Nothing about the pointing model raises a warning or error alert, since it never affects pointing in Stage 1. File write failures (section 10.3) are the exception and raise a warning.

### 12.6 Model score

So that models can be compared, each has a score of 1 to 100, and 0 for one that should not be used (`ModelScoring`).

- **Points from the miss.** The miss is the RMS of the on-sky prediction misses of the last 10 predicted syncs, or, where it is more, what the fit leaves over at its syncs (the mean square of each place, then over the places, so one star synced again and again weighs no more than another). 100 at 15″ or less, 75 at 60″, 40 at 180″, 0 at 600″ or more, straight lines between.
- **Scaled by coverage.** times min(1, hour-angle span / wanted) × min(1, declination span / wanted) × (0.7 + 0.3 × min(1, syncs on the lesser pier side / wanted)), the wanted values being those of Measurement Trusted (4 h, 40°, 3).
- **Scaled by places** (syncs within 5° are one): min(1, places / 12).
- **Scaled by syncs set aside** as gross or outliers: max(0, 1 − 2 × set aside / (set aside + fitted)).
- **0** with no fit, fewer than 3 predictions, wrong coordinates (checked for every series, so a model keeps the finding when another series or model is in use) and, for the model in use, Suspect (kept while another model is chosen, until its series ends).
- **Unconfirmed reference.** The model in use keeps its score and is marked as to be confirmed: every connect leaves the reference unconfirmed, and that says nothing against the model.
- **Which series.** The latest sync series with at least 3 predictions, 6 places and a coverage factor of 0.5; failing that the latest with 3 predictions. So neither a new or one-patch series nor the choice of model moves the score. Series begun before a reset, or before a change of tube assembly the model was kept for, are not used (`RateFromUtc`).
- The score is logged (`score|…`) when the model in use, its score or the reason changes.

The break points are a choice, not a derivation; they are not settings. **Top models** heads the card front and lists only models scoring 1 or more.

## 13. Showing the model works

The user must be able to see whether the model **predicts**, not just whether it fits its own points. Parts 1–3 are the minimum and ship with the card.

| # | Part | Where | What it shows |
| --- | --- | --- | --- |
| 1 | **Prediction check** | Card front | Before each new measurement is added, the current fit predicts its error. “Predicted 1.8′, actual 2.0′ — off by 12″”, and a running chart of prediction misses |
| 2 | **Before / after bar** | Card front | Pre-fit RMS vs post-fit RMS (“4.6′ → 35″”), plus prediction RMS |
| 3 | **Status badge** | Card, Overview page, phone | Section 6.5 status with its reason |
| 4 | **Cross-check tick** | Card and Drift alignment card | Green when MA/ME pass the drift comparison of section 6.5; amber when they disagree; absent with no drift result |
| 5 | **Sky plot** | Card front | Leftover-error arrows per measurement; outliers amber, excluded hollow; tap for details and Include/Exclude |
| 6 | **Leftover vs hour angle and vs declination** | Card, expandable | Flat is healthy; a trend feeds the “Unmodelled pattern” flag (section 7.4) |
| 7 | **Term history** | History view | Section 12.2 |
| 8 | **Coverage and next measurement** | Sky plot shading, card text | Where measurements are, and the next useful one |
| 9 | **3D view overlay** | 3D mount view, optional | True pole and mount polar axis as two lines, angle labelled; only when MA and ME are determined |
| 10 | **GoTo landing error** | Stage 2 only | Not built in Stage 1 |

**Prediction rules**: made only when status is at least Fitted, the measurement is not a near duplicate, and integrity is Valid; uses the fit from before the measurement is added; stored with the measurement (section 4). **The miss limit.** A prediction is compared with max(3 × √(predicted variance + σ²), 120″), the predicted variance being the prediction’s own variance from the fit covariance; a bare multiple of the RMS would call every post-flip or new-declination sync a miss while the prediction’s own uncertainty is large (a review run: 410″ against a predicted standard error of 2,012″). Prediction RMS uses the last 10 predictions in the frame, or all of them when fewer, counting only informative predictions (predicted standard error under 60″) and frozen at its pre-miss value while a run of misses is judged, so one early miss neither blocks Polar and Measurement Trusted nor makes the two-in-a-row test impossible. Section 6.5 names how many each status needs.

**Acceptance**: with fixed simulator errors, prediction misses stay under 30″; changing the simulator’s CH mid-session turns the status Suspect within two syncs and raises the combined “moved, or telescope changed?” prompt (section 7.4); with no drift result the cross-check is absent and Measurement Trusted is not reached (open decision D3).

## 14. Stage 2 preparation (not built)

Stage 2 is **not implemented** in this revision, and nothing in Stage 1 calls any code described here. This section records what a future correction needs, so Stage 1’s data, engine and conventions are already right for it.

### 14.1 Six coordinate kinds, kept apart

| # | Coordinate | Symbol | Source |
| --- | --- | --- | --- |
| 1 | Client-requested sky coordinates | αc, δc | ASCOM call (JNow topocentric) |
| 2 | Existing mechanical calculation | hₘ₀, δₘ₀ | Today’s path: `AxisGeometry` from (LAST − αc, δc) and the chosen pier side |
| 3 | Predicted mechanical pointing error | Δh, Δδ | The model (section 5.1) evaluated at the target’s mechanical coordinates, the true position |
| 4 | Corrected mechanical target | hₘ\*, δₘ\* | Direct: target plus Δ (below) |
| 5 | Actual encoder position | hᵣ, δᵣ | Raw counts through the raw frame (section 3) |
| 6 | Corrected sky coordinates reported to clients | αₒ, δₒ | Iterative solution below |

### 14.2 Transformations

- **GoTo** (sky target → corrected mechanical target) is **direct**. Δ is a function of the true (target) position, as the fit defines it (section 2: error = raw − target), so (hₘ\*, δₘ\*) = (hₘ₀ + Δh(hₘ₀, δₘ₀), δₘ₀ + Δδ(hₘ₀, δₘ₀)). No iteration.
- **Reporting** (encoder → sky) needs iteration: the true position t satisfies t + Δ(t) = raw, so iterate t ← raw − Δ(t) from t = raw. Converged when both changes are under 0.01″. NP alone is nilpotent (two iterations at any δ); with all six terms at 30′ plain iteration needs about 8 iterations at 10° from the pole and 11 at 5°, and fails only inside about 1° to 2°. Allow 20 iterations, and use Newton’s method with the Jacobian of Δ inside 3°. Not converged: report the raw position, flagged as uncorrected; never report an unconverged position.
- Evaluating Δ at the raw position for both (the wording of revision 2.4) would pass the round trip while differing from the fit by (∂Δh/∂δ) · Δδ: about 15″ in h for 5′ terms at δ = 80°, and more with a degree-sized ID.
- **Round trip**: report(goTo(x)) must return x within 0.05″ everywhere the mount can point.

### 14.3 Requirements a Stage 2 spec must meet

- The reporting iteration tested for convergence over the whole sky, across the meridian (pier side chosen from the **uncorrected** target, so flip decisions don’t depend on the model), within 1° of the pole (hour-angle correction clamped there), and at every axis limit (limits checked on the corrected raw target).
- Corrections change **positions only**: tracking rates, pulse guiding (relative moves) and the hand control’s raw moves are never altered; an automated test compares them with correction on and off.
- Park, home and axis limits stay in raw mechanical angles.
- A sync with correction on adds a measurement and refits; it never redefines the axes.
- Correction applies only when the model’s **Correction Eligible** flag is true; that flag’s rules belong to the Stage 2 spec and are never set in Stage 1.
- Move detection with correction on switches correction off and asks; it never starts a frame silently.

## 15. Tests and acceptance criteria

**The simulator must not use the fitter’s formulas.** If it injected errors with the same six equations, a wrong sign would pass both sides. So the Simulator models them as real geometry: the polar error as an actual rotation of the mount frame by MA and ME (full rotation matrices, not first-order), cone error as the optical axis tilted by CH from perpendicular to the Dec axis, non-perpendicularity as the Dec axis tilted by NP from perpendicular to the RA axis, and index errors as encoder zero offsets. Positions are computed with exact vector geometry. The fitter’s equations are then checked against something independent; the drift-alignment cross-check is the real-world version of the same check.

The Simulator also gains a settable flexure-like term for the “unmodelled pattern” tests, settable refraction, a controller power-loss switch, and a clutch-move switch (position jump without count change). Engine tests need no simulator, UI, ASCOM, COM or hardware.

### 15.1 Engine (pure unit tests)

| Test | Pass |
| --- | --- |
| Noise-free synthetic data, all six terms up to 30′, both pier sides, Dec −30° to +85° | Every term within 0.1″ |
| Same with 5″ noise, 20 well-spread measurements | At least 99% of term estimates within 3 standard errors (six terms over 200 runs would otherwise fail about six times by chance); reported standard errors within 30% of the scatter over 200 random runs |
| Both pier sides with unequal counts (15 / 3) | Same tolerance as above |
| Measurements near the pole (polar distance 0.3°, 2°, 4°) | 0.3° excluded `nearPole`; others fitted with finite values, no exceptions |
| Correlated CH and IH (all δ within ±10°, one pier side) | Correlation over 0.95 reported; CH and IH not determined; message names a high-declination point and a point on the other pier side |
| Single target, one pier side, 8 to 20 syncs over 3 to 5 h of hour angle | Status Fitted on the four-term set; CH and NP not fitted (at their priors); MA and ME can be determined; no six-term rank is claimed |
| The same points split across both pier sides | IH–CH and ID–ME correlations under 0.6, from the six-term data-only solve |
| One target, 14 syncs over ±2.5 h with a meridian flip, CH 3′, NP 1′ | CH and NP recovered within their standard errors; MA and ME standard errors under 60″; no post-flip miss over the miss limit; Polar Trusted reachable |
| Five syncs in 20 min at Dec 20°, then a sync 2 h later (perfect mount) | No miss over the miss limit in at least 99% of runs |
| 12 perfect points, six per side, ±3 h, Dec −20° to +60° | Measurement Trusted reached in at least 85% of runs, with no flicker between fits |
| Wide one-sided set (20 points, Dec −30° to +70°, 8 h, one pier side) | IH–CH and ID–ME reported strongly correlated; status stays below Measurement Trusted and the card names a point on the other pier side |
| True scatter 2″ against a stated σ of 10″ | A 15′ prior is still reported as 15′, not 3′ |
| Priors carried through k single-target frames | The prior is unchanged, never narrowed |
| Correlated CH and NP (all δ above +75°) | Same, naming an equatorial point; the correlation comes from the six-term data-only solve, since the ladder chooses fewer terms there |
| Poorly distributed points (all within 1 h of hour angle) | MA/ME not determined; status not above Fitted |
| Different uncertainty levels (5″ and 60″ mixed) | Weighted result closer to truth than unweighted, over 200 runs |
| SVD vs reference solution | Matches a high-precision reference within 1e−9 relative |
| Rank-deficient set | Reported as not solvable; never returned as a solution |

### 15.2 Raw frame and integrity

| Test | Pass |
| --- | --- |
| RA counter rollover (24-bit) during tracking | Raw angle continuous, no step |
| Meridian flip | No step in raw counts; mechanical coordinates switch orientation correctly |
| Disconnect and reconnect, parked, powered | Frame stays Valid |
| Reconnect after tracking while disconnected | Uncertain; becomes Valid after 2 agreeing syncs |
| Controller power loss (Portable / Permanent pier) | Invalid / Uncertain, as in section 3.3 |
| Power-cycled, parked mount reconnects (driver reports un-initialised; `Start()` then writes the park position) | Connect rule evaluated first: Invalid (Portable) or Uncertain (Permanent); wrap(0 − previous) is not added as motion |
| Unhooked counter write (simulator writes the counters directly) | Caught by the rate test between reads; Uncertain |
| A sync whose write throws after the axes stopped | No record; integrity Uncertain |
| Advanced-positioning (signed 32-bit) mode | Raw angle continuous across its own wrap; modulus taken from the driver |
| Clutch move while disconnected (simulator jump, counts unchanged) | Not detected at connect; move detection fires within 2 syncs |
| Geometry or steps-per-revolution change | Invalid; new frame; old measurements not fitted |
| Crash between offset update and file write | After a clean exit, frame id, offsets and counts restored exactly; after a killed process, the frame is Uncertain at the next connect |

### 15.3 Measurements, outliers, refraction

| Test | Pass |
| --- | --- |
| Simultaneous syncs from two clients | Two complete records, in call order |
| 3 × 20′ bad syncs among 20 good | Terms within tolerance; the 3 marked `gross`/`outlier`; all kept |
| 2 bad syncs first in a frame | Final fit within 2 standard errors of the fit without them |
| Flexure-like term | “Unmodelled pattern” flag, no exclusions |
| Refraction on in simulator, off in model | Spurious ME within 20% of the test’s first-order equivalent; a residual pattern is allowed |
| Refraction changes (site temperature edited) | Stored measurements refit identically unless Recompute refraction |

### 15.4 Storage and models

| Test | Pass |
| --- | --- |
| Corrupted JSON (truncated, NaN, no id) | Loads from `.bak` or moves to `corrupt\`, logged; never crashes |
| Failed write (read-only folder) | Previous file intact; retries; alert after 3 failures |
| Schema migration v1 → current | Identical fit results; `{file name}.v1.bak` kept |
| Fingerprint mismatch | Opens read-only; “Use with this mount” starts a new frame |
| Export then import | Identical results |
| Multiple models; delete + Undo; compare | As in section 11 acceptance |
| Carry-forward | On a multi-declination dataset (single-target data can’t show it: the CH/NP prior is absorbed by IH and does not affect MA or ME), a new frame shows “waiting for hour-angle spread” until its syncs span 3 h, then a determined polar error, with fewer syncs than a model without carry-forward; two frames whose CH disagrees by over 3 combined standard errors are not pooled |

### 15.5 Stage 1 changes nothing

- [ ] With the feature on (all slots recording), every existing sync, GoTo, tracking, guiding, park, home and axis-limit test gives results identical to the feature-off baseline: same axis targets, same reported coordinates, same rates, same timings within noise.
- [ ] The server switch off is indistinguishable from a build without the feature (`SupportedActions`, logs, threads, files written).
- [ ] All existing regression tests, the six-mount load test and ConformU (0 errors) pass with the feature on and off.
- [ ] Sync duration with recording on is within 1 ms of off (p99, 1,000 syncs).
- [ ] Fitting never runs on `Link-*`, `Pulse-*`, COM or UI threads.

## 16. Build order

Each step ends with its tests passing; the feature stays behind the server switch (default off) throughout.

1. Coordinate conventions (section 2) as code constants and the derivation note; raw frame, unwrapping, offsets in steps, the counter-write hook on `redefine` and the ReSync path, and integrity states (section 3); simulator power-loss and clutch-move switches; the additive driver members (un-initialised at initialise, counter modulus and representation) and the capture context (sidereal time, topocentric target, source, client name).
2. Standalone engine project with models and equations (sections 5, 9) and the architecture test.
3. SVD solver and residuals; synthetic-data tests.
4. Covariance, standard errors, correlations, rank, condition number, the three levels and term-set selection (section 6).
5. Simulator pointing errors as real geometry (section 15), flexure-like term and refraction; synthetic datasets shared with GS.TestHarness.
6. Capture in `MountSync.Apply` (the `current` reading) — **hook built**: `PointingLayer.CounterWritten`, `CounterWriteFailed` and `SyncCaptured` events, the `CounterWriter` every counter write goes through, and `AxisGeometry.IsThroughPole`; measurement records, per-slot worker and storage with versioning, atomic writes, validation and migration (sections 4, 10). **Service built and attached by the server switch** (Server settings, `ServerSettings.PointingModel`, default off; a service per connected mount, created before `layer.Start()` so the connect rules see the counters as left, started or retired at once when the switch changes; `gs.pointingmodel` listed and answering only while on; `PointingModel|…` log lines; file failures raise the `slot{n}.pointingmodel.files` warning) (`GS.Mounts.Infrastructure/PointingModel`): `RawFrame` (unwrapping, offsets, integrity), `PointingModelStorage` (atomic `frame.json` with `.bak` and `corrupt\`, append-only `points.jsonl` with a torn last line dropped, failed appends kept and retried), `PointingModelService` (connect rules, worker thread, capture to measurement, coalesced fit, provisional resolution by prediction). Not yet built: move detection, the model file and several models, schema migration, the clean-exit flag at park and unpark, robust weights, the per-slot “Record measurements” setting and **Delete all points**, the phone line and the move-detection notices. **Card front built** (Polar tab, only while the switch is on: status, integrity, counts, span, residual, polar headline with the small-cone assumption, terms table with determined / estimate / not fitted, the Stage 1 notice and **New setup**); **Polar Trusted built** (engine `PolarTrust.Evaluate`, the F quantile in `FDistribution`, `PointingModelService.SetDriftReference`, and the card badge, suitability line and “needs” list). **Drift reference hookup built:** each time the person turns a knob and presses Measure again, and when **Pole adjusted** is pressed on the card, the model starts a `poleAdjusted` frame and drops the old drift runs, so a stage that finishes afterwards (error under the target, at least 20 guide steps, slope standard error at most 0.26″/min) is by construction measured after the last adjustment; it is offered to the model keyed by its stage (azimuth or altitude, the later run replacing the earlier), with the star's sky hour angle in the middle of the run, its slope and error, and the refraction rate from `DriftRefraction` (section 8's routine, standard pressure and temperature). So there is no separate verify pass: adjusting the other axis starts a new frame, and the stage whose reference that removed has to be run again for k = 2. Not done: CH and NP are not carried into the `poleAdjusted` frame (model carry-forward is unbuilt); the reference is held in memory and not saved with the frame; the refraction rate uses the default pressure and temperature; the drift card does not yet show the tick or MA/ME (section 13); the signed comparison is still sign-blind, as the spec says. The sign of the refraction term against the polar terms follows the derivation and is not yet checked against the simulator with refraction on (the D2 gate). Also fixed on the way: syncs arriving in a burst are each predicted by a model that has all the ones before them. **Measurement Trusted built** (engine `MeasurementTrust.Evaluate` over the fit, the included measurements' pier sides and sky declinations, the last 6 predictions and the Polar Trusted drift comparison; `PointingModelResult.Measurement`; the card badge, “Suitable as a measurement” line and a “Measurement Trusted needs” list shown once the polar terms are trusted). Every threshold is in `MeasurementTrustSettings`. The declination test uses the sky declination (the mechanical one is π less when flipped). It also requires Polar Trusted, so its last 5 predictions must pass too. **The two-session rule for a Permanent pier model is not built, so such a model lists “Sessions” as missing and cannot reach the level yet.** **Suspect flag built** (engine `SuspectMonitor` and `SuspectSettings`, one monitor per frame in the service, `PointingModelResult.Suspect` naming the reason: Predictions, Residual or Integrity). Set by two prediction misses in a row against the miss limit, by a post-fit RMS that more than doubled and rose over 30″ against the latched reference RMS (at least 8 degrees of freedom), or by an unconfirmed reference; cleared once the reference is valid, two predictions agree (the two confirming syncs count after an Uncertain resolves) and the RMS is back within twice the reference. The flag applies only to a Fitted model, withholds Polar Trusted and Measurement Trusted (each lists `Suspect` as missing), replaces the card badge with “Suspect” and a reason line, and raises one log notice per frame (`PointingModel|The pointing model is suspect (…)`; the Information-level notice through the notices system is not wired). Not built with it: the prediction RMS that counts only informative predictions and is frozen during a run of misses, near-duplicate syncs being left unpredicted, and the “moved, or telescope changed?” prompt (move detection). **Move detection built** (engine `MoveDetector` and `MoveDetectionSettings`; the service's `TrackMove`, `AnswerMove`, `PointingModelResult.Move`; the card's prompt with its two answers and its “Move detection unavailable: model not yet fitted” line). While the reference is valid and the model fitted, two syncs in a row that both miss the prediction limit with mechanical errors (sign(cos δₘ) · eₓ, eᵧ) within 45° of each other make the reference Uncertain, move those two syncs to provisional, and ask “moved or re-aligned, or telescope changed?”; the first two syncs after a connect that left the reference Uncertain are tested the same way. **Moved or re-aligned** and **Telescope changed** each start a new frame (reasons `moved` and `telescopeChanged`); unanswered, two more disagreeing syncs start one automatically (`moveUnanswered`); two agreeing syncs clear the prompt and keep the frame. A frame that never reached Fitted and is Uncertain is judged by the self-consistency check (an IH/ID-only fit to all its measurements, every leftover under max(3σ, 180″)) after 2 provisional syncs, instead of joining at once. Availability changes are logged once (`PointingModel|MoveDetection|On` or `Off (reason)`). **Not built with it:** the Switch model offer behind **Telescope changed** (it only starts a new frame, CH and NP not carried), **Undo** for an automatic frame, the new frame taking the provisional syncs with it (they stay in the old frame), the mechanical-configuration-change prompt (“Telescope changed or re-seated?” from a refit on the newest 6), the “Unmodelled pattern” flag, and the Information notice through the notices system (the prompt is a log line and a card block). **Suspected outliers built** (engine `OutlierDetector` and `OutlierSettings`; `Inclusion.Gross` and `Inclusion.Outlier`; the card's list with Include and Set aside buttons). Every measurement in use or set aside is judged at each refit by its leave-one-out error (a fit made without it), all at once so that excluding one cannot flip others, then the flagged ones are checked once more against a fit made without any flagged point so that a good point two bad ones pulled aside is let back in. `gross`: over max(10′, 6 scale units), from 6 measurements (with fewer, only a raw error over 5°); `outlier`: standardised residual over 4 scale units, from 8 measurements, the scale being 1.4826 × MAD with a floor of 0.5 (fixed at max(1, 30″ ÷ σ) below 8); σ includes the systematic floor. A person's choice is final: **Set aside** records `user`, **Include** keeps the measurement against every later check (`Pinned`). Every inclusion change is written to the points log as a line that refers to the measurement (section 10.1) and folded back in on load, which also persists the provisional-to-included promotion that was not saved before. **Not built with it:** the Huber and Tukey reweighting of section 7.2 (a flagged point is excluded outright, no point is down-weighted), the other exclusion reasons (`belowAltitude`, `nearPole`, `superseded`, `agedOut`), and excluding an ordinary measurement from anywhere but this list. **Card back built** (the card now turns over like the drift card: `PointingModelBack`, `PointingModelSettings` in the slot's `Polar` settings with the validator's ranges, `PointingModelSettingsMap`, `PointingModelService.Configure`). It holds the settings the model uses today: **Record measurements** (per mount; off stops only new measurement records, the frame is still tracked), the uncertainty of a sync, the systematic noise floor, the CH/NP prior width, the gross-error limit and the outlier limit, and the Polar Trusted and Measurement Trusted thresholds. A saved change reaches the running model at once through the slot's `Apply()` and refits. **Not on the back, because the behaviour is not built:** the robust method, refraction, lowest altitude, the near-duplicate window, the measurements-per-frame limit, uncertainty by source with per-client overrides (one uncertainty is used for every sync), and the active model, setup type and model management. **Sky plot built** (section 13, part 5: `SkyPlotView`, `SkyPlot.razor`, `PointingModelResult.Sky`). Each sync of the frame that is not superseded is a dot at its hour angle across and its declination down (north at the top; a flipped sync is placed where the telescope pointed on the sky), with an arrow for what the current fit leaves over, data minus model (right is west, up is north), all on one scale chosen so that the 80th-percentile arrow is a readable length, none runs off the plot, and a scale bar of 1, 2 or 5 times a power of ten says what it stands for. Dots in the fit are solid, those not in the fit hollow, the ones set aside as gross or outlier amber, and a tap or Enter on one says what it is and offers **Include** or **Set aside** (any sync can be set aside from here). For a sync that is set aside the arrow is how far it falls from a model made without it. **Not built:** coverage shading and the next useful measurement (part 8), the leftover-against-hour-angle and declination plots (part 6) and the “Unmodelled pattern” flag. **Prediction check built** (section 13, part 1: `PredictionChartView`, `PredictionCheck.razor`, `PointingModelResult.Checks`). Each sync taken while a model was fitted already stores the miss against that model; the card derives what was predicted from it (predicted = measured − miss) and shows the newest as “Predicted 1.8′, actual 2.0′ — off by 12″”, the prediction RMS of the syncs in the fit, and a chart of the latest 30 syncs: a bar per sync, solid for those in the fit, hollow for those set aside, amber when a miss is over the limit, with the Polar Trusted prediction limit (default 60″) as a dashed line. Nothing new is stored. **Not built:** the 30″ acceptance line (the limit shown is the Polar Trusted one) and the per-axis breakdown. **Before / after bar built** (section 13, part 2: `PreFit`, `BeforeAfterView`, `BeforeAfter.razor`, `PointingModelResult.PreFitRms`). Once a model is fitted the card shows “276″ before → 35″ after” and three bars on one scale: the pre-fit RMS (what is left when only IH and ID are taken out, by least squares over the included syncs, which is what single syncs leave), the post-fit RMS of the full model, and the prediction RMS of the syncs in the fit (from the prediction check). The pre-fit is recomputed with each refit and cleared with the frame. **Not built:** the pre-fit RMS is not in the `gs.pointingmodel` action (that action is not built). **History and compare built** (sections 12.2 and 11.4: `PointingHistory`, `PointingHistoryView`, `PointingHistory.razor`, `PointingModelResult.Frames` and `Steps`). A “History and compare” section on the card front opens to: the six terms each as a line with its ±1 standard-error band against the number of syncs in the current frame (a refit of the first k included syncs for k from the first fitted model up to all, thinned to 40; nothing is stored); a table of every frame with its first sync time, syncs in use, residual and six terms (italic when the data do not determine a term); and a **Compare frames** table for any two frames, with each term ± its error, the difference and the difference in combined standard errors, marked changed over 3. Old frames are refitted from the measurements the log already holds, so frames from before this build appear too; their start reason is not kept, so frames are numbered and dated. **Not built:** comparing two models (there is one model per mount until model management), per-session summaries stored in the model file, and the model-level rows of the compare (coverage). **3D overlay built** (section 13, part 9: `model3d.js` `setPolarError`, `Model3DScene.Polar`, `Model3DSync`, `IMountPanel.ReadPolarError`, `Model3DSettings.ShowPolarError`). When the pointing model has determined both MA and ME, the 3D view draws two lines from where the polar axis crosses the Dec axis: the true pole (green) and the mount’s polar axis (red), tilted from it east and up by MA and ME, each labelled, the mount’s with the angle between them. The real tilt is a few arcminutes, so it is drawn 60 times larger (less, if that would pass 25° on screen) and the label says by how much. An option on the 3D card’s back, “Polar error lines”, turns it off (on by default); it is not drawn for an Alt-Az mount. **Not verified by eye:** it has been checked against the geometry and by tests of what is sent to the viewer, not yet by looking at it in a browser: the line origin, the label placement and the east/up directions are to be confirmed. That completes the section 13 list.

**Overview badge built** (section 12.4 item 3; `SlotOverview.Pointing`, `PointingCardView.ReasonKey`). The Overview table gains a “Pointing model” column, only while some mount has a model running, with the status badge (the card’s words and colours) and the reason as its tooltip (“Needs 3 more syncs…”, “Polar error not yet determined”, “Suitable as a measurement”, or the suspect reason); a mount with no model has an empty cell. The row carries the card’s state, read only for a mount whose model runs. **Not built:** a tour step for the column, and the drift-card tick and MA/ME display.

**Phone line built** (section 12.4; `PointingPhoneLine`, under the pole-star clock’s “in use” line on `/hc/{slot}`, read-only). Nothing while the switch is off. With it on: the status badge, then the polar headline (with the cone/non-perpendicularity assumption and “Polar error suitable as a measurement” as the card has them) when MA and ME are determined, otherwise “Polar error not yet determined” and what it needs, and the suspect reason when suspect. The badge takes the phone’s own colours so that the night red theme stays red. `PointingCardView.StatusClass` is the one style name of the badge for the card and the phone. **Not built:** a visual check on a phone, and the Overview badge and drift-card items of section 12.4 still wait.

**Delete all points built** (removed again 2026-12-24; `PointingModelFolders.DeleteAll`, `SlotManager.DeletePointingModels`, `ISlotDirectory.DeletePointingModels`). A button under the Pointing model switch in Server Settings, behind a confirm dialog, moves every mount’s folder (`PointingModels\Mount{n}`) into `PointingModels\deleted\yyyyMMdd-HHmmss\` (a second deletion in the same second gets a `-2`), so nothing is destroyed and what was deleted before is left alone. A model that is running is stopped first (its frame retired, so that nothing is written after the move) and started again from nothing once the files are moved, whether or not the move worked; the page says how many mounts’ files were moved, or that there were none, or why they could not be. It works with the switch off too, since the files stay on disk then. The click is logged as `DeleteAllPoints`. **Not built:** the per-model Delete and Undo for 30 days (section 11.4), which wait for the model file and several models.

**Rate test built** (section 3.1, detecting an unhooked write). The state poll already held every position read against the last good one and what the mount was asked to do since (`PositionFilter`: a read further than the commanded rate, or the fastest rate while slewing, plus 0.5° could have taken it is held, and three reads that agree on it make it the position; any counter write through the pointing layer resets the check). That is the rate test, so it is not done twice: `MountStateService.PositionJumped` is raised when a jump is confirmed that no hooked write explains, and the service’s `PositionJumped` takes the jump into the raw count (so the reads after it do not jump again), makes a Valid frame Uncertain and logs `PointingModel|RateTest|…` once. `MountStateService.PositionRead` passes every good read measured after the last redefinition to `PointingModelService.Observe`, which before this was never called outside tests, so the counts are now unwrapped across a rollover by the poll; the frame is saved from it at most every 30 s. Smaller foreign writes and moves (under the 0.5° allowance) are left to move detection as the spec says. **A real motion the layer was not told of counts too:** a telescope slewed with the hand controller, or a clutch slipped and slewed, shows as a jump and makes the frame Uncertain; the spec treats any unexplained change that way and the next syncs resolve it. A simulated power loss on the LocalServer harness shows the frame going Uncertain through the whole chain. **Not built:** the allowance is the poll’s own (the Position jump allowance setting), not a separate one for the model.

**Leftover plots built** (section 13, part 6: `LeftoverPlotView`, `LeftoverPlots.razor`; no service change, they use the sky plot’s data). An expandable “Leftover plots” section on the card front has two plots, the leftover against hour angle and against declination, each with the east-west (towards west) and north-south (towards north) leftover of every sync in the fit as dots about a zero line, a dashed least-squares trend line for each direction (from 3 syncs) and its correlation r. Syncs set aside are not plotted, so one wild sync does not set the scale. **Not built:** the “Unmodelled pattern” flag of section 7.4 (|r| over 0.6 across 10 or more syncs, stable over time) and its card text; the plots show r; the flag is built below.

**Unmodelled pattern flag built** (section 7.4, systematic model error: `UnmodelledPattern`, `PointingModelResult.Pattern`, `PointingModelState.Pattern`). Once the model is fitted and at least 10 syncs are in the fit, the east-west and north-south leftovers are each correlated with hour angle and with declination (on the sky). A trend is flagged when |r| is over 0.6, the trend changes the leftover by at least 20″ across the data (a correlation of rounding errors is not a pattern), and it is stable over time: each half of the syncs, older and newer, shows the same sign with |r| of at least 0.3. The card then says “Unmodelled pattern — possibly flexure” with which leftover trends with what and its r, opens the leftover plots, excludes nothing and does not change the status; a log line `PointingModel|Pattern|On` (and `Off`) is written once. A simulated flexure of 600″ at the horizon raises it and a model with only the six modelled errors does not. **Also fixed with it:** the leftovers of syncs taken on the far pier side are now turned back to the sky’s sense (the model’s eₓ and eᵧ of a flipped telescope are the sky’s turned half way round), so the sky plot’s arrows and the leftover plots no longer point the wrong way for those syncs. **Not built:** the thresholds are not on the card back.

**Coverage shading and next measurement built** (section 13, part 8: `NextMeasurement`, `SkyPlotView.Covered` and `Target`, `PointingModelResult.Next`). The sky plot is shaded green around every sync in the fit (1 h of hour angle and 10° of declination either side; overlapping syncs darken it), so what is covered shows and what is bare stands out. A dashed ring marks the next useful place for a sync and a line of card text says where and why. The place is chosen by what Measurement Trusted still asks of the coverage, in this order: too little hour angle (further round, on the side with more room, to at most 5 h from the meridian); no sync within the equator band (the middle of the band, at the hour angle farthest from every sync); too little declination (further north or south, whichever has more room); else the biggest gap, the place farthest from every sync in units of 2 h and 20°. It suggests places near what is already covered, since what is clear of cloud or above the horizon is not known to the model. **Not built:** a suggestion for the pier side (a meridian flip is the person’s choice) and any account of the horizon or the site’s latitude.
**Model names** default to `Model 1a`, `1b` … `1z`, then `2a`, the same in every language; a deleted model’s letter is kept for it while it can be brought back (`PointingModelLibrary.NextName`).

**Several models built** (sections 10.1, 11.2 and 11.4; `PointingModelLibrary`, `PointingModelService.SelectModel` and its neighbours, `PointingModelList.razor` on the card back). Each model is `{name}.json` with `{name}.points.jsonl`; the raw frame stays per mount, so choosing another model moves nothing. The points log written before models becomes “Model 1”. New, rename (with telescope and note), copy, delete behind a confirm dialog, and Undo for 30 days. The active model is kept in the slot’s settings. One rule beyond the spec: choosing another model while the reference is **not** confirmed starts a new frame, because the new model’s syncs could otherwise confirm it for the old model’s measurements, which they know nothing of. **Not built:** setup type, default site, fingerprint and read-only opening, Reset model, export and import, comparing two models, CH/NP carry-forward (built since, below).

**CH/NP carry-forward built** (sections 6.2 and 11.2; `CarryForward`, `PointingFitResult.DataChNp`, `PointingModelService`). A setup passes on CH and NP only where its own data determine them without the priors; setups that agree (one F test at 99%) are pooled by their covariances, otherwise the latest is carried alone and the card says so. They enter the live frame’s fit, outlier check and term history as a correlated prior. After **Telescope changed** nothing from before is carried. **Differences from this section:** the summary is worked out from the model’s log each time and is not also stored in the model file (nothing yet deletes a setup’s measurements); older frames in History and Compare are fitted with the default priors.

**Setup type and the two-session rule built** (sections 6.5 and 11.2; `PointingModelInfo.PermanentPier`, `SessionAgreement`, `PointingFitResult.Data`). A model can be marked Permanent pier on the card back; it then keeps its frame as Uncertain through a power loss, and reaches Measurement Trusted only when at least one pair of sessions (split at gaps over 6 h) could be compared and every comparable pair agrees by the F test. This replaces the “not built” note on the two-session rule above.

**Reset model and compare models built** (section 11.4; `PointingModelService.ResetModel`, `ModelSummary`, the card back). Reset starts a new frame and stops everything before it giving CH or NP; the old setups stay in History. Compare puts the active model beside another: each model’s latest setup with syncs in use, fitted with the default priors, with terms, differences in standard errors, RMS, sync counts and coverage.

**Export and import built** (section 10.4; `PointingModelLibrary.Export` and `Import`, `/export/pointingmodel/{slot}/{id}`, the card back). A file holds the model’s fields and its measurements as folded (inclusion and pinned as they stand). Import refuses a file that is not sound before writing anything, never replaces a model already there, and leaves the active model alone. **Not built:** the fingerprint check and read-only opening.

**Robust fitting built** (section 7.2; `RobustMethod`, `PointingFitter.Fit`). Iteratively reweighted least squares, Huber by default and Tukey on the card back, RA and declination standardised separately with a measurement taking the lower of its two weights. It applies to every fit, the outlier check’s included. **Choices the section leaves open:** σ includes the systematic floor, as in the outlier check; Tukey weights stop at 1e-6 rather than 0; the before/after bar measures both figures with the fit’s robust weights (the plain RMS of a reweighted fit can exceed the plain IH/ID baseline, which would read as the model making things worse), while the card’s residual and the trust limits keep the plain RMS. This replaces the “not built” note on Huber and Tukey above. **Still not built from section 7:** the lowest-altitude, near-pole, near-duplicate and thinning exclusions.

**Automatic exclusions built** (sections 5.3, 7.3 and 9; `MeasurementSelection`). Near the pole, below the lowest altitude (σ also raised under 30°), a newer sync within 1° and 10 minutes, and thinning over the limit; lowest altitude and limit are on the card back. They are worked out again at each fit, so changing a setting lets syncs back in. **Choices the section leaves open:** “within 1°” is judged in mechanical coordinates on the same pier side; a sync the outlier check flags never replaces an older one; pinned syncs are neither replaced nor aged out, though the altitude and pole rules still apply to them. This replaces the “still not built from section 7” note above.

**Tour step and drift cross-check built** (sections 12.5 and 13, part 4; `PointingCrossCheck`). The Overview tour names the pointing column; the drift card shows the model’s polar error when MA and ME are determined, and both cards show the tick (green agrees, amber disagrees, nothing without a drift run). This replaces the “not built” note on the tour step and drift card above.

**Refraction built** (section 8; `PointingModelService.RefractionAt`, `SyncCapture.TargetRefracted`). Each measurement keeps what refraction would move its target by, worked out through the host’s `ICelestialTransform`, beside the raw deltas; “Allow for refraction” on the card back applies it or not and refits. **Choices the section leaves open:** pressure is the standard atmosphere at the site’s elevation and temperature is the site’s, as the ASCOM routine uses; syncs recorded before this have no correction. **Not built:** humidity, the atmosphere source and `atmosphereEstimated` marks, the routine’s version, **Recompute refraction**, and the simulator acceptance run.

**Uncertainty by source built** (sections 7.1 and 12.3; `SyncCapture.ByHand`). Syncs from the web page or phone take their own uncertainty (60″), others the client one (10″). **Not built:** a separate Mount API figure and the per-client overrides.

**Moved to its own tab.** The pointing model card is on the mount’s **Points** tab (`PointsTab`), no longer the Polar tab; the tab shows while the server switch is on and can be hidden in Setup. The drift card’s cross-check stays on Polar.

**Diagnostic log built** (section 12.5; `PointingModelService.Detail`). Information lines `PointingModel|measurement|…`, `exclusion|…`, `frame|start|…` and `integrity|old->new|reason=…`, and the six terms with standard errors on the fit line. `file|write|failed|error=…` once for a run of failed writes of the frame or points log, and `file|write|recovered|after=…` when they succeed again. **Not built:** the same for the model files themselves.

**Refraction direction checked** (section 8). With the simulator refracting and refraction allowed, the six simulated errors are recovered within 3″; with it off, ME is out by more than 30″; and the ASCOM routine raises a star by about what the Core formula gives. The same holds south of the equator (33.9° S, with and without refraction). **Not checked:** the J2000-target and forced-wrong runs of the acceptance list, and the 2″ figure it asks for.

**Mount fingerprint built** (sections 10.2 and 10.3; `MountFingerprint`, `PointingModelService.UseWithThisMount`). A model remembers driver, steps per turn, alignment mode and hemisphere, taking them at its first sync; on a mount that differs it takes no syncs until **Use with this mount** starts a new frame. Export and import carry it. **Choices:** firmware version is left out, so an update does not lock a model; counter modulus and geometry version are not kept. This replaces the “not built” note above.

**Switch model offer built** (section 7.4). After **Telescope changed**, the card lists the other models to switch to, or **Keep this model**. It never switches by itself. The offer is not kept across a restart.

**Undo of an automatic setup built** (section 11.3; `PointingModelService.UndoSetup`). After an unanswered move prompt, the card offers **Undo new setup**: the earlier setup’s raw zero is restored and the syncs made since are restated in it, the originals kept as superseded. **Choices:** the offer lasts until another setup starts, another model is chosen or the app restarts; a setup started because the syncs never agreed (“uncertain”) has no undo.

**Default site built** (section 11.2). A saved site can be chosen for each model on the card back; while the mount is set more than about 0.1° from it, the card says so. It never changes the mount’s site or the active model. **Choices:** the site is a number in this computer’s sites manager, so export leaves it out; a deleted site gives no notice.

**More diagnostic lines** (section 12.5): `model|use|…` when a model is loaded; `action|…` for each thing pressed, with the model or answer; `connect|…` and `settings|…` at connect, the latter again when a setting changes; `trust|…` with what is still missing, when it changes; `measurement|skipped|reason=recordingOff`.

**A mount just switched on** (section 3.3). No driver reports lost power at connect, so both counters reading zero is taken as it (equatorial modes); the new setup takes its raw zero from the position then written. A setup started by a button says so on the card until its first sync.

7. Robust fitting, stable exclusion rules, coverage-keeping thinning and the four-way anomaly classification (section 7); refraction records (section 8).
8. Multiple models, frames, carry-forward with the permanent CH/NP summary, and the move-detection flow (section 11).
9. Prediction validation and status levels (sections 6.5, 13).
10. Pointing model card, history and compare views, server switch (with switch-aware `PerformanceFigures.ActionNames` and `IsAction`), phone line, notices (section 12).
11. Text for every new card, message, prompt and notice in all five languages; help entries; a guided-tour step for the card; a tooltip on every button (as the UI tests require).
12. Log lines and the `gs.pointingmodel` action.
13. Export, import, compare, reset, delete and Undo.
14. Update `docs/GSSERVER-GAPS.md` in the same change, so its “alignment left out” entry points to this spec and no longer contradicts it.
15. Full simulator and regression suite, including section 15.5.
16. Real nights: compare with drift alignment and across sessions for several weeks; tune thresholds; only then consider a Stage 2 spec.

## 17. Open design decisions

These can’t be settled confidently from the design alone; each needs the evidence named before it is fixed in code.

| # | Decision | Status | Resolution | Must be shown by |
| --- | --- | --- | --- | --- |
| D1 | Do GS.Mounts’ term signs match TPOINT’s for each term? | **Verify** | Keep GS.Mounts’ own signs (section 5). A code review found revision 1’s equations match the standard TPOINT form; revision 2 defines MA > 0 as east, so TPOINT’s MA is probably the negative of GS.Mounts’ MA, with the other five terms unchanged; a second review recalled instead that TPOINT’s ME is the pole **below** the true pole, which would negate ME. Neither is checked: the mapping may negate MA, ME, both or neither. The mapping table is not final, and export carries no TPOINT names, until it is checked against published data | Release gate: fitting a published TPOINT example dataset (or worked example in TPOINT documentation) gives the published terms after the mapping, within their standard errors |
| D2 | Southern hemisphere handling | **Done 2026-12-23** | The fit stays in the sky’s frame (h, δ) in both hemispheres; MA and ME are turned about for southern sites before they are shown or reported, so that they are of the elevated (south) pole | A simulated southern mount whose elevated pole is east and high by known amounts is reported so, by the card, the 3D view and `gs.pointingmodel` (`PointingPoleDirectionTests`) |
| D3 | Is a drift-alignment result required for Measurement Trusted? | **Agreed** | Yes, at least initially: without an independent check the status stops at Fitted and says why | Revisit after real use: if most users never run drift alignment, consider multi-session stability alone |
| D4 | Default uncertainties per source | **Agreed** | 10″ ASCOM, 60″ manual (section 7.1), as configurable defaults | Tune from scatter seen on real nights with NINA and manual syncs |
| D5 | Huber vs Tukey as default | **Agreed** | Huber (more stable with few points) | Simulator comparison with realistic bad-sync rates, as a check |
| D6 | Measurement Trusted thresholds (12 points, 4 h, 40°, 60″) | **Agreed, provisional** | Use the proposed values; all are settings, not constants | Simulator Monte Carlo (false-Trusted rate under 1% across realistic noise and bad-sync rates), then several real nights |
| D7 | Whether to add more terms later (tube flexure, Dec flexure) | **Agreed** | Not in Stage 1; the “unmodelled pattern” flag shows when they’d matter | Residual patterns on real mounts, for a later stage |
| D9 | Default width of the CH and NP prior (15′ for now) | **Open** | Keep 15′ as a setting, provisional. A review simulation found the prior moved the MA and ME standard errors by under 0.5″ in every case it ran, so the prior may matter little for the polar figure; the gate below checks that, and if it holds the “assuming under 15′” caveat can go | Release gate: a Monte Carlo of typical single-target portable nights (3 to 5 h of hour angle, declination spread under 10°, 8 to 20 syncs, 10″ noise, true CH and NP drawn from 0 to 5′) at prior widths of 3′, 5′, 10′ and 15′. Two figures per width: how often MA and ME pass the determined test, and whether the reported ± covers the true error about 68% of the time. Choose the widest prior that gives honest coverage and a useful pass rate; if no width does both, the headline stays at “estimate” on such nights and the card says what would help |
| D8 | Drivers other than Sky-Watcher (counter modulus, power-loss detection) | **Agreed** | Conservative: integrity is Uncertain at every connect until the driver reports these | Each driver’s spec |
