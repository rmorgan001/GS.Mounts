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

## Claude is not named as a contributor

From 2026-12-30 on, nothing committed, merged or published here names Claude as an author or contributor.

- Every commit carries the owner's git identity as author and committer. If the place you run in commits under
  Claude's own name, or you cannot tell whose name it uses, do not commit or push: say so and stop.
- No `Co-Authored-By` line and no "Generated with Claude" line, in a commit message, a pull request's text or a
  release's notes.
- A squash merge is given its commit message explicitly, and the merged commit is checked for a co-author line.
- Do not write to the repository through a tool that commits under Claude's own name.
- This is from now on only: earlier commits stay as they are. No rewrite of history and no force push for it.
- When handing work that commits to a subagent, put these requirements in its brief.

## Each release updates the support skill

`skills/gs-mounts-support/reference.md` is what Claude answers this program's users from. The program ships the skill,
as `gs-mounts-support.zip` in its folder; it is not a download of its own. In the release pull request:

- Read the version's `CHANGELOG.md` section against it and change what that changes: names of menus and settings,
  messages, log lines, how things are done, faults and their fixes.
- Set its **Applies to** line to the version. `SupportSkillTests` fails until it is, and also when a name it gives in
  bold is one the program no longer shows.
- Take names and messages from the code or the help, never from memory or from another mount program.

