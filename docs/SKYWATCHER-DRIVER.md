# Sky-Watcher driver plan

Project: `src/GS.Mounts.Drivers.SkyWatcher`. Sources: GreenSwampAlpaca's `GreenSwamp.Alpaca.Mount.SkyWatcher` for structure,
GSServer's `GS.SkyWatcher` for behaviour when they differ. Decisions (2026-12-02): both the old and the advanced command set;
serial and UDP; every mount type; encoders, alternate PPEC, GoTo Dec pulse and full current are included; settings come from the
simulator's settings plus whatever GSServer and GreenSwampAlpaca have that it lacks; the owner tests on a real mount.

| Phase | What | State |
|---|---|---|
| 1 | Wire format: commands, 24-bit and 32-bit hex, error replies (`SkyWatcherProtocol`) | done |
| 2 | Transports GS.Mounts lacks: serial and UDP (`ITransport`), as GSServer opens them | |
| 3 | Driver: attach, initialise (versions, steps per revolution, timer frequency, high-speed ratio, model, capabilities), poll, motion, stops, pulses | |
| 4 | Advanced command set (`:W`, `:X` extended settings, 32-bit counts), chosen by firmware | |
| 5 | Extras: encoders, alternate PPEC, GoTo Dec pulse, full current, snap ports, polar LED, home sensor, mount information | |
| 6 | Settings descriptor and factory, registered in `Server.Drivers()`; settings missing from the simulator's | |
| 7 | Driver API (`ISkyWatcherApi`, COM) beside the ASCOM surface | |
| 8 | A protocol-level fake controller for tests; then the real-mount test list | |
