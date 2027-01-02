# Sky-Watcher motor controller commands (old command set)

From the owner's command list (originally by Andrew Johansen). The newer firmware keeps these and adds the `:X` and
extended `:W`/`:q` commands, which the driver uses when the firmware says it can (phase 4 of `SKYWATCHER-DRIVER.md`).

Send `:` command letter, axis (`1` Az/RA, `2` Alt/Dec), data, CR. Data is 24 bits as six hex digits, least significant byte
first (31 is `1F0000`), except bitmaps. Reply is `=` and data, or `!` and a reason: 0 unknown command (the model lacks it),
1 wrong parameter count, 2 motor not stopped, 3 non-hex parameter (must be upper case), 4 not energised, 5 driver asleep,
6 not tracking, 8 invalid PPEC model.

## Reads (reply digits in brackets)

| Cmd | Reads |
|---|---|
| a (6) | microsteps per 360 degrees |
| b (6) | timer interrupt frequency |
| c (6) | current :U (rampdown range) |
| d (6) | encoder count (true count even when encoders are off) |
| e (6) | card version: `llhhMM`, MM = model (0 EQ6Pro, 1 HEQ5, 2 EQ5, 3 EQ3, 4 EQ8, 5 AZEQ6, 6 AZEQ5), hh.ll board (hh 0-7 equatorial, 8-FF alt-az) |
| f (3) | status `ABC`: A bit0 1 = slew (0 = goto), bit1 1 = negative, bit2 1 = high speed; B bit0 1 = moving, bit1 1 = blocked (DC); C bit0 1 = initialised, bit1 1 = level switch (alt-az and Dec) |
| g (2) | high-speed multiplier (16 EQ6Pro, AZEQ5, EQ8; 32 AZEQ6) |
| h (6) | goto target as last set by :S, or :j plus or minus :H |
| i (6) | slew speed (use with :f high/low and :g) |
| j (6) | axis position; 0x800000 is zero |
| k (6) | running microstep count since reset (`:kx1` also resets); EQ6Pro only |
| m (6) | ramp-up target (:j plus or minus :M) |
| n (2) | EEPROM byte at the address set by :C |
| q (6) | `:qx000000` home sensor (000000 clockwise of home, FFFFFF counter-clockwise, else the tripped position); `:qx010000` status bitmap `ABCDEF`: A bit1 PPEC on, bit0 PPEC training; B bit3 supports AZ/EQ, bit2 home sensors, bit1 PPEC, bit0 dual encoders; C bit3 WiFi, bit2 half-current tracking, bit1 axes must start independently (no :J3), bit0 polar LED. EQ6 answers `!0` |
| r (2, 4 or 6) | register at the address set by :A (send :A then :g first) |
| s (6) | microsteps per worm revolution |
| D (6) | the :I rate that gives sidereal tracking |

## Sets (reply is a bare `=`)

| Cmd | Data | Sets |
|---|---|---|
| A (2) | HH | register address for :R and :r |
| C (4) | LLHH | EEPROM address for :N and :n |
| E (6) | | axis position (resets the datum) |
| F | | initialise and energise the axis |
| G (2) | AB | slew mode. A: 0 high-speed goto, 1 low-speed slew, 2 low-speed goto, 3 high-speed slew. B: 0 +, 1 -, 2 + southern, 3 - southern. Only when stopped |
| H (6) | | goto target as an increment; direction from :G |
| I (6) | | slew speed: timer interrupts per microstep, `(b * 1296000 / a) / arcsec per second`. Above about 10 use low speed; below it use high speed and multiply :I by :g. Low speed changes with a new :I; high speed needs stop, :G, :I, start |
| J | | start moving |
| K | | stop (with ramp) |
| L | | stop at once |
| M (6) | | break point increment (little effect on newer firmware) |
| N (2) | HH | EEPROM byte |
| O (1) | 1 or 0 | snap port on or off (EQ6 fires both: :O11 and :O21; AZEQ5 fires each; EQ8 uses :O2x) |
| P (1) | 0-4 | ST4 guide rate 1.0, 0.75, 0.5, 0.25, 0.125 |
| R (2) | HH | register value |
| S (6) | | absolute goto target; ignores :G's direction |
| T (6) | | long goto step period (LSB of speed, low 16 bits zero) |
| U (6) | | rampdown range in microsteps (EQ6Pro only) |
| V (2) | HH | polar LED brightness 00-FF |
| W (6) | | `000000` start PPEC training, `010000` stop, `020000` PPEC on, `030000` off, `040000` encoder on, `050000` off, `060000` disable full current at low speed, `060100` enable (the EQ6 gives the half-current bit and answers `!0`), `07vvvv` stride for slewing, `080000` reset home sensor datum |
| z | | debug flag (`!0` on EQ6Pro) |

Never sent: **Q** puts the controller into its bootloader (`:Qx55AA`, no reply). `SkyWatcherProtocol.Command` refuses it.

## Order and cautions

- Goto: :G, then :H then :M, or :G, then :S then :M. The mount must be stopped before :G or it answers `!2`.
- Slew: :G, :I, :J.
- `:f` always answers for the latest :G; :h and :m do not, so send :M and :H or :S after :G.
- :U and :k work on the EQ6Pro only; :M does little on later firmware; a model that lacks a command answers `!0`.
- Early code used :H (an offset from the current position); later code uses :S (absolute).
- With PPEC on, a pulse guide that crosses a bin boundary loses its move: turn PPEC off, guide, turn it on again. ST4 guiding is handled by the card itself.
- A short Dec pulse can be done as a goto of the distance (below a set distance a goto does not ramp), which also lets the measured backlash be allowed for.
