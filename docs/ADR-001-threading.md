# ADR-001: Threading and ownership rules

Status: accepted (build specification, section 5). A change that breaks one of these fails review.

1. Only MountLink reads or writes a transport. No lock around serial I/O anywhere.
2. COM, API and UI code never perform I/O directly: they read the current MountSnapshot or submit a
   MountRequest and wait on its completion with a timeout.
3. A slow or failing slot can never block another slot: no shared locks between sessions, no shared queues.
4. Link and pulse threads never log synchronously, allocate large objects in the hot path, or call into UI code.
5. All durations use MountClock (QPC); see specification section 6.
6. COM objects hold only a slot number and an instance id; all state lives in the MountSession.

Crash and shutdown handling stops the mount through MountLink's emergency path (specification section 15),
so rule 1 has no exception.
