# Plan: the ideal position read in GS.Mounts

Source: `2-Ideal-PositionReadsWorkflow` (5 December 2026), set against the code at `bc7b77a`.

Already as the ideal has it: one thread owns the port, express and normal lanes, one exchange at a time, a reply shape
for every command, motion commands never resent blindly, late and second replies refused, recovery that stops and
reopens (serial and UDP).

## Phases

1. **Driver reads.** Moves read both axes with one `:X10F`; the single-axis read only on an explicit refusal, twice and
   agreeing. The older set stops an axis before it reads where a goto starts, and reads twice. The advanced set is
   chosen from axis 1, confirmed by a `:X10F` at connect, and stepped down after three refused polls.
2. **Position checks.** A plausibility filter on every read; a rejected read is Held and not acted on. The older set's
   `:j1`/`:j2` pair is sent together and marked Degraded when far apart. Limits need two samples while tracking. A slew
   with no good position for two seconds is stopped.
3. **Safe stop.** Recovery confirms the axes are at rest, in rounds, before and after reopening; checks the mount did
   not lose power; and keeps trying to stop while it cannot confirm. A stop cuts short a late read.
4. **Lost replies.** A lost `:J` is confirmed from the status; an advanced goto, whose target is a place, is sent once more.
5. **Timing and figures.** Reply waits from measured latency (can be switched off); latency percentiles in the log.

Every step lands with tests against the simulated or scripted mount. Nothing is run on a real mount.
