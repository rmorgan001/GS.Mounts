# Working on GS.Mounts

## Tests must not depend on how fast the machine is

CI runs on a slower and busier computer than the ones the tests are written on. A test that trusts the clock passes
here and fails there now and then, which turns `main` red and hides real failures.

- No fixed sleep (`Thread.Sleep`, `Task.Delay`) followed by a check that something has, or has not yet, happened.
- No tight upper limits on real elapsed time, or on where a simulated mount moving in real time has got to. A lower
  limit is usually sound.
- No silence, hold or delay of a fixed length that races a timeout or retry in the code under test. The simulator's
  injected faults (`DropSeconds`, `DropPercent`, latency) are followed by the link's state, not by a time.
- Prefer, in this order:
  1. A controlled clock, where the class takes a `TimeProvider` or the test project has a fake clock.
  2. A signal from the code or a fake that the awaited moment has come.
  3. Polling for the condition with a generous limit, about 30 seconds (`SessionHarness.Until` and the like). A
     passing run is no slower for it.
  4. Where real time must be measured, several goes, passing when one shows the behaviour.
- A wait that shows something does **not** happen cannot be made sound by lengthening it: show it by a state that
  could not be so if it had happened.
- After changing a test this way, check that it still fails with the behaviour it covers broken.
- A test that fails only under load, or only in CI, is fixed properly the first time it is seen. It is not called
  flaky or load-related and left.
- Tests reach for nothing outside themselves: no serial port, no PHD2 on the computer, no address on the network, no
  folder or registry key that another run of the tests would share.

Commits `f750552` and `67b9fb2`, and the sweep of 2026-12-25, are models of such fixes.
