# Plan: a Windows service that drives the AtomMan screen

Status: built and installed. `docs/background.md` says why; this says what was built.
All seven tiles have been seen correct on the panel, fed by the probe and by the service
run from a console. The service is installed and runs as LocalSystem; it has not yet been
through a reboot or its 24 hours, and `scripts/uninstall.ps1` has not been run.

## Goal

One Windows service, written in .NET, that keeps the AtomMan X7 Ti's built-in screen
showing live readings, with the vendor app (SCCS) stopped. It opens no network connection
and installs no kernel driver.

Done means: on the target PC, with the `SCCSLaunch` scheduled task disabled and `SCCS.exe`
not running, the screen shows moving CPU, GPU, memory, disk, network and clock readings
after a reboot, for 24 hours, while the service holds no network socket.

## Decisions made

| question | decision |
|---|---|
| language | .NET service |
| repo | its own repo, to be published on GitHub |
| weather | none. The DATE tile is sent as the vendor app sends it with no forecast: `Weather:255` and empty fields. |
| a reading the host does not have | sent as an empty field, which the panel draws as no number |
| CPU temperature and fan speed | left empty in version 1. No driver, not even as an opt-in. |
| licence | MIT |

## What is known about the hardware

Measured 2026-11-26 on the target PC:

- The panel enumerates as `USB\VID_0416&PID_50A1`, bus-reported name "USB Virtual COM",
  on the inbox `usbser` driver, and was COM3. Find it by VID and PID, never by COM number.
- The vendor app tries COM1, COM2, then COM3 at startup and logs `Init Com3 Success`.
- The vendor app's `Record.Log` holds the payloads it sends, one per line, for example
  `{CPU:Intel(R) Core(TM) Ultra 9 185H;Tempr:55;Useage:5;Freq:4364241;Tempr1:64;}`,
  `{GPU:NVIDIA GeForce RTX 4070;Tempr:1000;Useage:7}`,
  `{Memory:Generic Memory;Used:14.1;Available:81.4;Total:95.5;Useage:14}`,
  `{DiskName:KINGSTON OM8PGP41024Q-A0;Tempr:41;UsageSpace:2363;AllSpace:2815;Usage:83}`,
  `{Date:2026/11/26;Time:09:44:53;Week:4;Weather:255;TemprLo:,TemprHi:,Zone:,Desc:}`,
  `{SPEED:2169;NETWORK:34.2K/s,23.4K/s}`, `{VOLUME:42}`, `{BatteryStrategy:177}`.
  `Weather:255` with empty fields is what it sends when it has no forecast.
- The same log shows the app reading embedded-controller registers. In every sample,
  `Tempr1` in the CPU payload equals `ReadEcSpace0x20`, and `SPEED` equals
  `ReadEcSpace0x19 * 256 + ReadEcSpace0x18` (8 and 121 give 2169). So the second CPU
  temperature and the fan speed come from the EC. That mapping is inferred from the log,
  not confirmed any other way.
- The vendor binary also holds `{BRIGHTNESS SET:%d}`, `{VOLUME SET:%d}` and
  `{BATTERY SET:%d}`, which look like requests coming from the touch screen. Not observed.

From the RamSet/AtomMan README, not yet verified here:

- 115200 baud. The panel sends an ENQ frame, `AA 05 <seq> CC 33 C3 3C`; the host answers
  with `AA <tile id> 00 <seq> {payload} CC 33 C3 3C`. No checksum is described.
- Tile ids and sequence characters: CPU 0x53 '2', GPU 0x36 '3', MEM 0x49 '4',
  DISK 0x4F '5', DATE 0x6B '6', NET 0x27 '7', VOL 0x10 '9', BAT 0x1A '2'.
- The panel stays locked until a startup handshake succeeds; that project retries it, and
  treats the link as dead after 15 seconds without an ENQ.
- CPU `Freq` is in kHz. `Week` is 0 for Sunday. `Zone` and `Desc` are never shown.

From that project's `screen.py`, read 2026-11-26, not yet verified here:

- Opened with DSR/DTR flow control on and RTS/CTS off, 8N1 by default; DTR is dropped for
  50 ms and raised again between unlock attempts and after a reconnect.
- The byte after `AA 05` in an ENQ is an ASCII digit or `<` while the panel is locked,
  and a tile id once it is running. While locked the host answers every ENQ with the
  next of CPU, GPU, MEM, echoing that byte as the sequence byte. Unlocked means at least
  3 such answers and at least 5 ENQs within 2 seconds; it tries 3 times, 5 seconds each.
- Once unlocked, each ENQ gets one reply, the next tile in a fixed rotation, sent with
  the tile's own sequence character. The ENQ's content is not used.
- Its fallbacks when a reading is missing: temperature 0, `SPEED:-1`, `VOLUME:-1`,
  `NETWORK:N/A,N/A`, and `Weather:` left empty in the DATE tile. What the panel draws
  for each is not documented.

## Spike findings

Measured 2026-11-26 on the target PC, as an administrator and again as LocalSystem in
session 0, with the vendor app running. The two gave the same answers.

| reading | driverless source | result | vendor app at the time |
|---|---|---|---|
| CPU temperature | `MSAcpi_ThermalZoneTemperature` (WMI) | "Not supported": the firmware exposes no thermal zone | `Tempr1` 57 to 89 over the log, read from the EC |
| CPU temperature | `Thermal Zone Information` counters | the counter set exists and has no instances | same |
| fan speed | `Win32_Fan`, `CIM_Tachometer` | no instances | `SPEED` about 2160 to 2200, read from the EC |
| disk temperature | `Get-StorageReliabilityCounter` | 47 for the Kingston system disk, 42 for the second NVMe, 0 for a USB disk | 41 to 42 that morning |
| volume | Core Audio default render endpoint | read correctly from session 0 (26, the same as the logged-on user saw) | 42 that morning |
| GPU temperature | `nvidia-smi` | 53 | always `Tempr:1000` |

So there is no driverless CPU temperature or fan speed on this machine. The EC is there
(`ACPI\PNP0C09`), and reading it takes port I/O, which takes a driver. Whether to offer
that as an opt-in was decided against for version 1: both are sent as empty fields.

What the vendor app itself sends is weaker than it looks. Over 173,607 CPU payloads in
its log, `Tempr` was 55, 56 or 57 and nothing else, while `Tempr1` moved between 57 and
89; `Freq` took a handful of values near 4,364,241 and 4,260,330, which is not a kHz
reading of a CPU that tops out near 5.1 GHz; and the GPU temperature was `1000` in every
one of 173,618 payloads. A replacement that sends a true GPU temperature already shows
more than the original.

Disk temperature and volume both work from a service, so the VOL tile is in version 1.

On the panel, measured 2026-11-26 with the vendor app stopped and its task disabled, read
off the screen by a person:

- `tools/PanelProbe` opened the port and the panel unlocked on the first attempt, within
  a second, every time. The panel had been running under the vendor app until seconds
  before, so this exercised the "already running" path below more than the boot path.
- With fixed values on every tile (name `PROBE`, usage 42, temperature 12, frequency
  1234567, memory 4.2 of 16.5, disk 42 of 100, rates 42.0K/s and 12.0K/s, fan 1234,
  volume 42, the current date) the panel showed all of them as sent.
- With the CPU, GPU and disk temperatures and the fan speed sent as empty fields
  (`Tempr:;`, `SPEED:;`) the panel showed no number in those places. That is what the
  service sends for a reading it does not have. `0`, `-1` and `1000` were not tried.
- In the first run the link dropped once, 50 seconds in, with the serial error "the
  semaphore timeout period has expired", and was back and unlocked a second later.
  Another program tried to open the port in the same minute; whether that caused it is
  not known.

Installed, measured 2026-11-27:

- Before the install the service exe ran from a console for 6 hours 9 minutes (an earlier
  build, from before the review fixes). It logged one "Opened" and one "Unlocked" at the
  start and nothing after: the link did not drop.
- `scripts/install.ps1` ran from an elevated PowerShell, once to create the service and
  then over the running service to update it. Each run ended with the service Running,
  automatic start, account LocalSystem, restart 60 seconds after a failure.
- After the update the Application log showed "AtomMan Screen started", "Panel link
  Opened: COM3" and "Panel link Unlocked: COM3 unlocked on attempt 1" within two seconds
  of the service start.
- `Get-NetTCPConnection` and `Get-NetUDPEndpoint` returned nothing for the service's
  process.
- Read off the screen with the service feeding it: all seven tiles live, and the DISK
  tile showing a temperature, which the reader gets only when it runs elevated.
- The service then ran 4 hours 46 minutes with no event in the log, until a third install
  updated it. That stop logged "AtomMan Screen stopped", and the new start logged
  started, Opened and Unlocked within three seconds of the service start, again with no
  TCP or UDP endpoints.

## How the link differs from the reference

Three things in `src/Panel` and `src/Protocol` are deliberate departures from the
reference project's behaviour described above:

- DTR is pulsed on every open, before the first unlock attempt, not only after a failed
  one, and not after the last failed attempt.
- A locked handshake unlocks at once when an ENQ carries a tile id after at least one
  answer: the panel is already running, as it is whenever the service restarts. Any other
  non-boot byte is treated as noise. The GPU tile's id, 0x36, is also the digit 6 and so
  counts as a boot byte; a panel sending only that unlocks by the ordinary rule instead.
- .NET's serial port has no DSR/DTR flow-control mode, so DTR is held high with no
  handshake. The panel worked that way.

Known and not handled: a panel that drops back to its locked state while ENQs keep
arriving is answered with steady tiles and no event is raised. The reference shares
this. Unplugging it or restarting the service recovers.

## The hard part: sensors without a driver

CPU usage and frequency, memory, disk usage, network rates and the clock are ordinary
Windows APIs. GPU temperature and usage come from NVML, which the NVIDIA driver already
provides. Disk temperature is a SMART read, which a service running as LocalSystem can do.

CPU temperature and fan speed are the problem. The vendor app gets them through WinRing0,
a kernel driver, and from the EC. This project does not ship a driver. Part 1 is a spike
that measures what each driverless source returns on the target PC (the ACPI thermal
zones through WMI, the Windows thermal performance counters) against the vendor app's
numbers, and what the panel shows when a field is sent empty or as zero. Its outcome
decides whether those two fields are filled, left empty, or made an opt-in that needs a
driver the user installs themselves.

Volume looked like a second problem, since the default audio endpoint belongs to the
user's session. The spike found it reads correctly from session 0 (Spike findings).

## Shape

- A .NET worker service, installed as a Windows service that runs as LocalSystem and
  starts automatically. Published as one self-contained executable.
- `Protocol`: frame encode and decode, the handshake state machine, the tile table. Pure,
  no I/O, covered by unit tests built from the frames above.
- `Panel`: finds the port by VID and PID, owns the serial connection, reconnects when the
  device goes away, answers each ENQ with the next tile.
- `Sensors`: one small reader per tile, each returning a payload or nothing.
- Configuration in one file beside the executable: which tiles to send, the disk to show,
  the network adapter to show. Nothing else.
- Frames from the panel that are not ENQ are ignored by the service in version 1.
  `tools/PanelProbe` prints them.
- Logging to the Windows event log, off by default beyond start, stop and link changes.
  The vendor app's log had grown to 139 MB; this one must not grow without bound.

## Parts

| part | what | files | model | check |
|---|---|---|---|---|
| 0 | Repo scaffold: solution, `CLAUDE.md`, `.gitattributes` (LF), `bd init`, CI-free test command | repo root | sonnet | `dotnet test` runs and passes with zero tests of substance |
| 1 | Sensor spike on the target PC: driverless CPU temperature and fan speed, volume from session 0, and what the panel shows for empty fields. Writes its findings into this plan. | `spike/`, `docs/plan.md` | opus | findings recorded with the date and the vendor app's numbers beside them |
| 2 | `Protocol` with unit tests | `src/Protocol`, `tests/` | sonnet | tests encode every payload the service sends, as sampled above, and decode an ENQ |
| 3 | `Panel`: port discovery, handshake, reconnect; the probe used for its check | `src/Panel`, `tools/PanelProbe` | opus | with SCCS stopped, the panel unlocks and a fixed test payload appears on the CPU tile |
| 4 | `Sensors` for CPU, GPU, MEM, DISK, DATE, NET, VOL | `src/Sensors` | sonnet | each reader's output matches Task Manager or `nvidia-smi` within rounding |
| 5 | Service host, configuration, install and uninstall scripts | `src/Service`, `scripts/` | sonnet | install, reboot, readings on the screen; uninstall leaves nothing behind |
| 6 | `README.md` for the public repo, drawing on `docs/background.md`; licence file | repo root | sonnet | a stranger with the same PC can install it from the README alone |

Part 1 comes before parts 4 and 5 and can change them. Parts 2 and 3 do not depend on it.

Parts 3 and 5 are checked on the hardware, and whether the screen shows the right thing
is read off the screen by a person.

## Running it next to the vendor app

Only one program can hold the serial port. Before the service is tested or installed,
`SCCS.exe` has to be stopped and its `SCCSLaunch` scheduled task disabled; both need an
elevated shell. Do not block `SCCS.exe` at the firewall at any point (see the
background). The vendor app is left installed until the 24-hour check passes, so that
going back is one command.

## Publishing

- `origin` is the private forge. Publishing to GitHub is a separate step, asked for
  before it happens.
- Before the first public push: no vendor binaries, no vendor API key, no captured log
  files, no host names or addresses from the home network anywhere in the tree or its
  history.
- Credit RamSet/AtomMan in the README. Its README states an MIT licence and the repo
  showed no licence file on 2026-11-26; this project copies none of its code.

## Not in version 1

Weather, the battery tile, touch-screen input (brightness and volume set from the panel),
themes, any model other than the X7 Ti, any OS other than Windows.
