# Project: atomman-screen - a Windows service that drives the AtomMan X7 Ti's built-in screen

> Working rules are the global ones (AI-Assets `conf/AGREEMENTS.md` and `conf/CODING.md`,
> installed under `~/.claude/` for Claude Code). This repo stands alone: it is not under
> an umbrella and has no cross-repo contract. Everything below is local to this repo.

A .NET Windows service that sends CPU, GPU, memory, disk, network and clock readings to
the 4-inch panel in the Minisforum AtomMan X7 Ti over its USB serial port, replacing the
vendor app (SCCS). It owns the panel protocol and the sensor readers. It does not own the
machine it runs on: stopping or removing the vendor app, and the machine's rebuild notes,
belong to the machine's own documentation.

## Why this exists (and why it is separate)

`docs/background.md` is the full account. In short: the vendor app cannot be made quiet
without breaking the PC's networking, so it is replaced. The repo is separate because it
is meant to be published: nothing from a private network may enter its tree or history.

## Layout

| path | what |
|---|---|
| `docs/background.md` | why the vendor app is replaced, with the measurements |
| `docs/plan.md` | what is being built, the parts, and what is known about the hardware |
| `src/Protocol` | frames, payloads, the handshake state machine; pure, no I/O |
| `src/Panel` | finds the port, owns the serial link, reconnects |
| `src/Sensors` | one reader per tile |
| `src/Service` | the Windows service host and its one configuration file |
| `tests/` | xunit tests for all of the above |
| `tools/PanelProbe` | console sender for checking things on the real panel |
| `scripts/` | install, uninstall, and stopping or restoring the vendor app |
| `spike/` | the read-only sensor probe behind the plan's spike findings |

## Things that are load-bearing

- **No network connection, ever.** The service opens no socket. This is the reason the
  project exists; a dependency that phones home breaks it as surely as our own code.
- **No kernel driver shipped or loaded.** A reading that needs one is left out or made an
  opt-in the user installs themselves; `docs/plan.md` records which.
- **The panel is found by USB VID and PID (`0416:50A1`), never by COM number.** The
  number changes with the port and the machine.
- **Nothing private in the tree or its history**: no vendor binaries, no vendor API key,
  no captured vendor log files, no host names or addresses from a private network. That
  includes `.beads/config.yaml` and issue text. The sample payload lines in
  `docs/plan.md` are protocol documentation and stay.
- **Readers run on the link's thread.** A reader that blocks stops the screen, so every
  external call in `src/Sensors` has a timeout or cannot block.
- **A missing reading is an empty field**, never 0: the panel draws 0 as a real value.
  Pinned by the payload tests.
- **Logging is bounded.** Start, stop and link changes only, unless asked for more.

## Deliberate omissions

- Weather, the battery tile, touch-screen input, themes, other models, other operating
  systems. `docs/plan.md`, "Not in version 1".
- Blocking the vendor app at a firewall, in any script or instruction here. It leaks a
  port for every failed connection (`docs/background.md`).

## Working here

Needs the .NET 10 SDK.

```bash
dotnet build   # the whole solution
dotnet test    # the repo's check; tests/Sensors reads this machine's real sensors
dotnet publish src/Service -c Release -r win-x64 -o publish   # one self-contained exe
publish/AtomManScreen.exe                                      # run it from a console
dotnet run --project tools/PanelProbe -- --find               # is the panel there
```

Only one program can hold the panel's port. The console run and the probe fail quietly
with "in use" while the service or the vendor app is running.

## Deploy and verify

Publish, then from an elevated PowerShell run `scripts/install.ps1`. It copies the exe to
`%ProgramFiles%\AtomManScreen`, registers the service `AtomManScreen` (LocalSystem,
automatic) and starts it; `scripts/uninstall.ps1` removes all of it. The vendor app must
be stopped first: `scripts/vendor-app.ps1 -Disable`, undone with `-Enable`.

Verify by the service's own events (Application log, source `AtomManScreen`: "Opened"
then "Unlocked"), by `Get-NetTCPConnection` and `Get-NetUDPEndpoint` returning nothing
for its process, and by the screen.

## Backlog

Issues live in this repo's own Beads database (`.beads/`, prefix `atom`). `bd ready` is
the queue.
