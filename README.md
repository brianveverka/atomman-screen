# AtomMan Screen

AtomMan Screen is a Windows service that drives the built-in 4-inch screen of the
Minisforum AtomMan X7 Ti over its USB serial port. It replaces the vendor's app (SCCS)
and shows CPU usage and frequency, GPU usage and temperature, memory, disk usage and
temperature, the date and time, network rates and the volume.

## What it deliberately does not do

- It makes no network connection of any kind. It opens no socket.
- It installs and loads no kernel driver.

That has consequences you should know before installing:

- CPU temperature and fan speed are blank. On the machine this was built on, Windows
  exposes neither without a driver: they are only available from the embedded
  controller, and reading that needs port I/O, which needs a driver. The measurements are
  in [docs/plan.md](docs/plan.md), under "Spike findings".
- There is no weather, no battery tile and no touch input. The date tile is sent the way
  the vendor app sends it when it has no forecast.
- It supports only the AtomMan X7 Ti, and only Windows.

## Why it exists

The vendor app asks a weather service for a forecast about every 2 seconds, in plain
HTTP, and asks it to place the PC by its public IP address. The lookup never succeeded
on the machine measured, so the weather tile stayed blank while the requests continued.
The app is also unsigned, is started elevated at logon, and installs the WinRing0 kernel
driver. The full account, with the measurements, is in
[docs/background.md](docs/background.md).

WARNING: do not "fix" this by blocking the vendor app at a firewall or router. Each
blocked lookup leaves a socket bound to an ephemeral port that is never closed. On the
measured machine the app had used up the whole dynamic port range after about 8 hours,
and nothing on the PC could open an outbound connection until the app was restarted.
See [docs/background.md](docs/background.md) for the numbers. This project replaces the
app instead.

## Requirements

- Windows 11, x64.
- An AtomMan X7 Ti with its panel present as the USB device VID 0416, PID 50A1. The
  service finds the panel by that ID and never by COM port number.
- To build: the .NET 10 SDK. The published executable is self-contained and needs no
  .NET runtime on the machine that runs it.
- An elevated PowerShell (Run as administrator) for installing.
- An NVIDIA GPU is optional. The GPU reading comes from `nvml.dll`, which the NVIDIA
  driver installs, and the service loads it from System32 only. Without that driver the
  GPU reader returns nothing and the service skips the GPU tile. What the panel then
  draws on its GPU tile has not been checked. You can remove `gpu` from the `tiles`
  setting (see Configuration) to leave that tile out.

## Build and install

Clone the repository and change into it. Use the address you cloned from in place of
the placeholder.

```powershell
git clone <repository URL> atomman-screen
```

```powershell
cd atomman-screen
```

Publish the service. This writes `publish\AtomManScreen.exe`.

```powershell
dotnet publish src/Service -c Release -r win-x64 -o publish
```

Only one program can hold the panel's serial port, so stop the vendor app first. This
stops `SCCS` and `SCCSLaunch` and disables the `SCCSLaunch` scheduled task that starts
the app at logon. It needs an elevated PowerShell and is safe to run when the vendor app
is not installed.

```powershell
.\scripts\vendor-app.ps1 -Disable
```

Install the service. This copies the executable to `%ProgramFiles%\AtomManScreen`,
registers the event log source and the service `AtomManScreen` (LocalSystem, automatic
start, restart 60 seconds after a failure), and starts it. It can be run again to update.

```powershell
.\scripts\install.ps1
```

Windows 11 blocks PowerShell scripts under its default execution policy. If either script
is refused for that reason, run it in an elevated PowerShell with the policy bypassed for
that one run:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\vendor-app.ps1 -Disable
```

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\install.ps1
```

### Verify

The install script prints the service state and the service's events from the last few
seconds. To read them later, they are in the Application log under the source
`AtomManScreen`:

```powershell
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'AtomManScreen' } -MaxEvents 10 | Format-List TimeCreated, LevelDisplayName, Message
```

A working start logs "AtomMan Screen started", then "Panel link Opened" with the COM
port, then "Panel link Unlocked". The screen then shows live readings. To check that
the service holds no connections, these should both print nothing:

```powershell
Get-NetTCPConnection -OwningProcess (Get-Process AtomManScreen).Id -ErrorAction SilentlyContinue
```

```powershell
Get-NetUDPEndpoint -OwningProcess (Get-Process AtomManScreen).Id -ErrorAction SilentlyContinue
```

To see what holds the panel port at any time, run (no elevation needed):

```powershell
.\scripts\vendor-app.ps1 -Status
```

## Configuration

The service reads one optional file, `atomman-screen.json`, from the folder that holds
`AtomManScreen.exe`, which is `%ProgramFiles%\AtomManScreen`. The install script copies
`atomman-screen.example.json` there and never overwrites an existing
`atomman-screen.json`. To use it, copy the example to that name and edit it from an
elevated PowerShell:

```powershell
Copy-Item "$env:ProgramFiles\AtomManScreen\atomman-screen.example.json" "$env:ProgramFiles\AtomManScreen\atomman-screen.json"
```

In the example the `disk` and `networkAdapter` lines are commented out, so copied as it
is it changes nothing. Comments and trailing commas are allowed. Every setting is
optional:

| setting | meaning | default |
|---|---|---|
| `tiles` | Tiles to send, in order. Any of `cpu`, `gpu`, `mem`, `disk`, `date`, `net`, `vol`. | all seven, in that order |
| `disk` | Drive letter of the disk the DISK tile shows, such as `"D"`. | the system drive |
| `networkAdapter` | Name of the adapter the NET tile shows, as in the Windows network connections list. | chosen automatically |

A missing file gives the defaults without a warning. A setting that is wrong (an unknown
tile name, a bad drive letter, invalid JSON) falls back to its default and the service
logs a warning that starts with "Configuration:". An unknown setting name is ignored
with a warning.

The service reads the file once, when it starts, and does not watch it. After a change,
restart the service:

```powershell
Restart-Service AtomManScreen
```

## Going back

To remove the service, its event log source and its folder, including any edited
`atomman-screen.json`, run this from an elevated PowerShell. It does not touch the
vendor app.

```powershell
.\scripts\uninstall.ps1
```

To bring the vendor app back, enable its scheduled task and start it. The script refuses
while the AtomMan Screen service is running, because the two compete for the port, so
uninstall or stop the service first.

```powershell
.\scripts\vendor-app.ps1 -Enable
```

## Troubleshooting

The service logs only its start and stop, and changes in the panel link, to the Application
log under the source `AtomManScreen` (see Verify above).

- "Panel link Lost: COMn in use by another program". Another program holds the port,
  usually the vendor app. Run `.\scripts\vendor-app.ps1 -Status` to see who, and
  `.\scripts\vendor-app.ps1 -Disable` to stop the vendor app. The service keeps retrying
  and takes the port once it is free.
- "Panel link PortNotFound: no device USB\VID_0416&PID_50A1". Windows does not list the
  panel. Check that the device is present in Device Manager as a USB serial device. The
  service keeps retrying.
- "... the link keeps dropping, further changes are not reported until it holds for
  60 s". The connection was lost three times in a row without lasting a minute. The
  service keeps retrying every 10 seconds and logs nothing more, not even a missing or
  busy port, until the link has held for a minute or the trouble has lasted a minute
  without a connection.
- A tile stays empty. A reading the machine does not have is sent as an empty field, which
  the panel draws as no number. CPU temperature and fan speed are always empty (see
  above). The GPU tile needs the NVIDIA driver. A reading that cannot be taken is skipped
  for that round.
- Nothing is logged and the screen is dark. Check `Get-Service AtomManScreen`, and look for
  an error event, such as "A sensor reader could not be created".
- To check the panel without the service, stop the service and run
  `dotnet run --project tools/PanelProbe -- --find`, which prints the panel's COM port or
  "not found".

## Status

All seven tiles have been seen correct on the panel, fed both by the probe tool and by
the service run from a console. The service has been installed with the script and runs
as LocalSystem; it has not yet been put through a reboot or run for 24 hours, and the
uninstall script has not been run. This README's install steps have not been followed end
to end on a clean machine. Only one machine has
been used, an AtomMan X7 Ti with an Intel Core Ultra 9 185H and an NVIDIA RTX 4070.
See [docs/plan.md](docs/plan.md) for the findings and the open items.

## Credits

The RamSet/AtomMan project (https://github.com/RamSet/AtomMan) worked out the panel's
protocol. This is an independent implementation for Windows and copies none of its code.
It is not affiliated with Minisforum.

## Licence

MIT. See [LICENSE](LICENSE).
