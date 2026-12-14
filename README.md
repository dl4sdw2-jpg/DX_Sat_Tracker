# DX Sat Tracker

**Satellite Tracking, Rotor Control and Doppler Correction for Amateur Radio**

DX Sat Tracker is a Windows application for working amateur radio satellites. It shows the current day and night side of the earth and the footprints of up to ten satellites on a world map, and it lists the next passes of the selected satellites in a side panel. The rotor is controlled over a serial port, and the transceiver is tuned through DXLab Commander or a Hamlib rigctl server with optional Doppler correction.

Satellite names, footprints, ground track and pass times are calculated from AMSAT TLE data. Frequencies and modes of the transponders come from an editable INI database, so new satellites can be added without recompiling the program.

The program was originally a rotator display for DX Rotator Control and grew into a complete satellite workbench.

## Features

### World Map and Satellite Tracking

- World map with a real-time day/night terminator, calculated from the current UTC time. The twilight zone is highlighted.
- Home station marker from the configured locator and a bearing line to the current rotor heading.
- Footprint, marker, name and altitude of up to ten satellites at the same time.
- Ground track for the satellite selected in the info window.
- Satellite names change colour depending on the pass state: pass in progress, AOS within 15 minutes, AOS within 60 minutes.
- Hover tooltip with the notes of the satellite.
- Info box with name, azimuth, elevation, altitude, distance, sun or shadow state, current transponder or beacon frequency and the next AOS/LOS.
- Pass list on the right edge of the window: the next passes of all displayed satellites, sorted by AOS, with maximum elevation, times and a live countdown. Click a row to select the satellite, right click to open its context menu.
- Collapsible UTC/rotor panel with clock, heading and elevation scale.

### Satellite Data and Transponder Database

- TLE download from AMSAT (`https://www.amsat.org/tle/dailytle.txt`), cached locally in `amsat_dailytle.txt` with a timestamp.
- Automatic refresh every 30 minutes, but the data is only downloaded again when the cache is older than 24 hours. `Update TLE now` in the context menu forces a download.
- Transponder database in `satellite.ini`: uplink, downlink, second transponder, beacon, mode, marker colour, inverting transponders, bandwidth and notes.
- Satellite selection menu with quick selection: linear satellites, FM satellites, APRS/digital satellites, clear selection. Individual satellites can be ticked on the map.
- The selection is stored by name and survives a TLE reload or a restart.

### Rotor Control

- Rotor presets for common controllers, stored in `rotator.ini`: Yaesu GS-232, AlphaSpid, HyGain/ARCO DCU-1, ARSwin, Heathkit, Rotor-EZ, LP-Rotor, RC2800PX, Prosistel, Radant APU1-A, SARtek, TIC and TrackBox.
- Selecting a preset fills in baud rate, query command and move command. The command templates can still be edited manually.
- Optional elevation rotor, either on a second serial port or on the same port as the azimuth rotor with different commands.
- Auto-track: the rotor follows the selected satellite. Enabled through the context menu of a satellite or a pass and switched off with a click on the `AUTO-TRACK` indicator in the info box.
- The current heading is polled periodically and drawn on the map.
- UDP rotor interface for external programs: accepts `<goazi>`, `<azimuth>` and `AZ=` commands as well as `GET` and `STATUS` queries, and sends the current heading back to the configured UDP target IP on port 13010.

### Transceiver Control and Doppler Correction

- CAT sources for the transmitter: DXLab Commander (TCP port 52002, frequency and mode from the RadioInfo UDP port 12060) or Hamlib rigctld (default port 4532).
- CAT sources for the receiver: none, DXLab Commander or Hamlib rigctld. The receiver can also use the same controller as the transmitter.
- Transmitter and receiver panel with frequency, mode, ±10 Hz stepping and a 2 m/70 cm band switch.
- `TP->VFO` applies the transponder frequencies to the VFOs: left click sets uplink and downlink, right click sets both VFOs to the downlink, double click sets the beacon.
- `SYNC` couples both VFOs through the transponder mapping, including inverting transponders.
- Doppler modes: off, RX only, TX only and FDT (full duplex tracking, which keeps the selected passband positions on both sides).
- Manual tuning on the VFO or on the receiver keeps the passband offset instead of jumping back to the transponder centre.

### Configuration and Languages

- Configuration dialog for station data, rotor, COM ports, map images, UDP interface, elevation rotor, TX and RX sources and the language.
- Interface languages: German, English and Spanish. A language change is applied to the configuration dialog immediately; the rest of the window follows after `Save & restart`.
- All settings are stored in `config.ini` next to the executable.

## System Requirements

- Windows operating system (64 bit).
- Microsoft .NET Framework 4.8.1.
- A serial port or USB-to-serial adapter for the rotor (optional).
- DXLab Commander or a Hamlib rigctld server for CAT control (optional).
- An internet connection for the TLE download (optional, a cached TLE file is used otherwise).

## Building from Source

DX Sat Tracker is written entirely in **C#** (Windows Forms) and targets **.NET Framework 4.8.1**.

The project is distributed as source code only. No precompiled binaries or ready-to-use executable packages are provided.

The application can be built with the free **Visual Studio Community Edition**. No paid development tools are required.

1. Clone or download this repository to your computer.
2. Open the solution file (`DX_Sat_Tracker.sln`) in Visual Studio.
3. Make sure the **.NET Framework 4.8.1 Developer Pack** is installed.
4. Allow Visual Studio to restore the NuGet packages (SGP.NET and its dependencies).
5. Select the desired build configuration (`Debug` or `Release`).
6. Build the solution using **Build → Build Solution**.
7. The executable is created in the `bin\Debug` or `bin\Release` folder. Copy the executable together with all required DLL files, the INI files and the map images to the directory where the program should run.

## Configuration

All files are stored in the directory of the executable:

| File | Purpose |
|---|---|
| `config.ini` | Station data, rotor, UDP, elevation rotor, satellite selection, TX and RX settings, language. |
| `satellite.ini` | Transponder database with frequencies, modes, colours, bandwidths and notes. |
| `rotator.ini` | Command templates for the supported rotor types. |
| `day.jpg`, `night.jpg` | Map images for the day and night side (1024 x 512, equirectangular projection). |
| `amsat_dailytle.txt`, `amsat_tle_timestamp.txt` | TLE cache and timestamp, created at runtime. |

The configuration dialog is opened with the gear button in the UTC/rotor panel. It contains the station data, the rotor settings, the map images, the UDP interface, the elevation rotor, the TX and RX sources with their host and port settings and the language.

## Quick Start

1. Open the configuration and enter your call sign and locator.
2. Select the rotor type and the COM port, or leave the port empty if no rotor is connected.
3. Choose the TX and RX source and enter host and port of your CAT server.
4. Save and restart.
5. Right click the satellite info box to open the selection menu and pick the satellites you want to see.
6. Click a satellite name or a pass row to show it in the info window. Use the context menu of a satellite or a pass to enable auto-track.
7. Click the frequency line in the info box to switch between the transponders and the beacon.
8. Use the `Doppler: …` button in the radio panel to select the Doppler mode (None, Rx Only, Tx Only, FDT).

## Satellite Database

`satellite.ini` uses one section per satellite. The section name is the short name used for the map selection and for the stored selection:

```ini
[ISS]
DisplayName=ISS (ZARYA)
NORAD=25544
MODE=FM / SSTV / APRS
COLOR=OrangeRed
BEACON=437.800
BEACONMODE=APRS Digipeater / SSTV
UPLINK=145.990
DOWNLINK=437.800
SECONDUPLINK=145.825
SECONDDOWNLINK=145.825
INVERT=False
UPLINKBANDWIDTH=0.012
DOWNLINKBANDWIDTH=0.012
NOTES=Voice Rep 145.99/437.80, APRS Digipeater 145.825 MHz
```

| Key | Meaning |
|---|---|
| `DisplayName` | Full name shown in the info box and in menus. |
| `NORAD` | NORAD catalogue number, used to match the satellite against the TLE data. |
| `MODE` | Mode description, for example `FM`, `SSB/CW` or `APRS Digipeater`. |
| `COLOR` | Marker colour, either a colour name such as `Lime` or RGB values such as `255,255,0`. |
| `UPLINK`, `DOWNLINK` | Nominal frequencies in MHz. |
| `SECONDUPLINK`, `SECONDDOWNLINK` | Second transponder of the same satellite. |
| `BEACON`, `BEACONMODE` | Beacon frequency in MHz and beacon mode description. |
| `INVERT` | `True` for inverting transponders. Used by the Doppler and sync calculations. |
| `UPLINKBANDWIDTH`, `DOWNLINKBANDWIDTH` | Transponder bandwidth in MHz. The frequency keys are the lower edge of the passband. |
| `NOTES` | Free text, shown as a tooltip next to the satellite name. |

Frequencies may be written with a dot or a comma and with or without the unit, for example `145.965`, `145,965` or `145.965 MHz`. Keys that the program does not evaluate, such as `ENABLED`, `PRIORITY`, `TYPE` or the tone keys, are ignored and can be kept for documentation.

Two or three line TLEs are matched to the database by NORAD number first and by name second, so the entries keep working after a TLE update.

## License

DX Sat Tracker is licensed under the **GNU General Public License v3.0 (GPL-3.0)**.

You are free to use, study, modify and redistribute the software under the terms of the GPL-3.0 license.

See the `LICENSE` file in this repository for the complete license text.

Third-party components and their licenses are listed in [THIRD-PARTY-LICENSES.md](THIRD-PARTY-LICENSES.md).

## Disclaimer

Rotor control and CAT control act on real hardware. Make sure that the configured COM port, the command templates and the CAT settings match your station before using the program. The author accepts no liability for damage to antennas, rotors, transceivers or other equipment.

Satellite frequencies and the TLE data come from public sources and may be outdated or incomplete. Always verify frequencies and modes before transmitting.

## Copyright

Copyright © 2026 Jürgen Häfele (DL4SDW).

All rights reserved except as expressly permitted under the terms of the accompanying open-source license.
