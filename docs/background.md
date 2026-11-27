# Background: why this exists

The Minisforum AtomMan X7 Ti has a 4-inch touch screen in its case. The vendor's Windows
app, SCCS, feeds it: CPU, GPU, memory, disk, network, clock, volume. This project replaces
that app with a small service that sends the same readings and does nothing else.

Everything below marked "measured" was read from one AtomMan X7 Ti running Windows 11 on
2026-11-26, with SCCS 1.5.0.9 (installer "SCCS version 3.24").

## What the vendor app does besides drive the screen

Measured:

- `SCCS.exe` and its launcher are not code-signed. A scheduled task starts the launcher at
  logon with the highest run level.
- It installs a kernel driver, `SCCS.sys`, whose version resource names it WinRing0 1.2.0.5,
  and bundles LibreHardwareMonitorLib 0.9.2 to read sensors through it.
- Its only network use is a weather lookup. The program holds the address `116.62.81.138`
  as a literal, so DNS cannot redirect it, and sends a plain-HTTP request there for a
  one-day forecast with `location=ip`, which asks the service to place the PC by its
  public address. The address belongs to `api.seniverse.com`.
- The lookup never succeeded. The app's log shows it asking again about every 2 seconds,
  and a 30-second watch counted 75 new connections to that address. The weather tile was
  blank the whole time.
- The app has no setting for any of this. The only value it reads from its settings file
  is a debug level.

So a PC with this screen sends its public IP to a weather service about 150 times a
minute, for a tile that shows nothing.

## Why it cannot simply be blocked

The first fix tried was a Windows Firewall rule blocking `SCCS.exe` outbound. It stopped
the traffic and the screen kept working. It also took the PC off the network eight hours
later.

Measured: with the rule on, each blocked lookup left a TCP socket bound to an ephemeral
port and never closed. After 8 hours 12 minutes the process held 14,477 sockets in the
Bound state, which is the whole Windows dynamic port range less its reserved blocks, and
nothing on the machine could open an outbound connection. Removing the rule and
restarting the app cleared it.

The same PC had been logging Tcpip events 4231 and 4266 (no free ephemeral port) once or
twice a day for weeks before any of this. A leak of one port per failed lookup would
explain the TCP half of that; it was not observed directly.

So the app leaks a port every time its connection fails. Blocking it at the firewall, at
the router, or by any other means that makes the connection fail trades a privacy leak
for a port leak.

## The options that were left

1. **Leave it alone.** The traffic continues and the tile stays blank.
2. **Stop the app.** No traffic and no leak, and no readings on the screen.
3. **Answer the lookup locally.** Give the PC that address on a loopback adapter, or
   route it to another host, and reply with a forecast in the shape the app parses. The
   connection succeeds, so nothing leaks and nothing leaves the network. It also keeps an
   unsigned, elevated vendor app and its kernel driver running, and adds a fake weather
   server whose only purpose is to keep that app quiet.
4. **Replace the app.** The screen is a USB serial device and the protocol is short text
   frames. A replacement can send the readings and nothing else.

Option 4 is this project.

## Prior work

The protocol was worked out first by the RamSet/AtomMan project
(https://github.com/RamSet/AtomMan), a Python daemon that drives the panel on Linux, where
the vendor ships nothing. Its README documents the frames and the tile payloads, and is
the reference this project starts from. Its author also found that the panel's tiles and
themes are fixed in the panel's firmware: software can fill them, not redesign them.

This project is a separate implementation for Windows, written from that documented
protocol and from the frames the vendor app writes to its own log.

## What this project will not do

- Make any network connection. There is no weather tile.
- Ship or load a kernel driver of its own.
- Change what the screen can show.
