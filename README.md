<div align="center">

<img src="assets/readme/hero.svg" width="100%" alt="DuckNote: network notes, scanner, map and calendar for Windows and macOS">

# DuckNote: network notes, IP scanner, network map and calendar for Windows and macOS

**A free, open source notebook for whoever looks after a network, written in C#.**<br>
Write an address, see if it answers; scan the subnet, draw the map, keep the deadlines, lock it all.

<a href="https://github.com/Zaick99/DuckNote/releases/latest"><img src="assets/readme/badge-release.svg" height="28" alt="Release 0.0.50"></a>
<a href="LICENSE"><img src="assets/readme/badge-license.svg" height="28" alt="MIT license"></a>
<a href="#download"><img src="assets/readme/badge-windows.svg" height="28" alt="Windows 10 · 11 x64"></a>
<a href="#download"><img src="assets/readme/badge-macos.svg" height="28" alt="macOS 14+"></a>
<a href="#building"><img src="assets/readme/badge-dotnet.svg" height="28" alt=".NET 10"></a>
<a href="#building"><img src="assets/readme/badge-tests.svg" height="28" alt="Tests 1324"></a>

<a href="#download"><img src="assets/readme/badge-download.svg" height="28" alt="Download"></a>
<a href="docs/guide.md"><img src="assets/readme/badge-guide.svg" height="28" alt="Guide"></a>
<a href="CHANGELOG.md"><img src="assets/readme/badge-changelog.svg" height="28" alt="Changelog"></a>

<br>

<img src="assets/readme/card-address.svg" width="49%" alt="Addresses, alive: write an IP in a page and see if it answers, green is up and red is down">
<img src="assets/readme/card-scan.svg" width="49%" alt="It knows who is there: names, ports, maker and system of every device, and how the scan can tell">
<img src="assets/readme/card-map.svg" width="49%" alt="A map that is awake: devices, ports, cables and VLANs, each one with its state">
<img src="assets/readme/card-calendar.svg" width="49%" alt="Deadlines, on their own: jobs, holidays and birthdays, and certificates that bring their own expiry date">
<img src="assets/readme/card-vault.svg" width="49%" alt="One password: notes, map and scans sealed with AES-256 and Argon2id, with no spare key">
<img src="assets/readme/card-home.svg" width="49%" alt="It stays home: no account, no server, no telemetry, two languages and automatic updates">

<img src="assets/readme/pond.svg" width="100%" alt="">

## One window, four pages

<img src="assets/readme/macos-map.png" width="828" alt="The network map of DuckNote on macOS: Internet, a firewall, a core switch with its ports and traffic, an access point, a NAS with its disks, a server, a camera and a printer that is down; on the right the health of the switch, with a power supply in trouble">

<sub><b>Map</b>: the printer is down, a disk is dying, a power supply is gone. Before anyone calls.</sub>

<br>

<img src="assets/readme/windows-page.png" width="410" alt="A page of notes in DuckNote on Windows: addresses in green and red, a checklist, a table of devices and a code block">
<img src="assets/readme/windows-network.png" width="410" alt="The network scanner of DuckNote on Windows: hosts with address, name, type, response time and open ports, and the scan groups with their switches">

<sub><b>Pages</b>: addresses that know how they are. &nbsp;·&nbsp; <b>Network</b>: who is there, and what they are.</sub>

<br>

<img src="assets/readme/macos-calendar.png" width="828" alt="The calendar of DuckNote on macOS: a month with jobs, holidays, a birthday and a certificate that expires, and on the right today, what is late and the next fourteen days">

<sub><b>Calendar</b>: today, what is late, and the certificate that expires on Sunday.</sub>

<img src="assets/readme/pond.svg" width="100%" alt="">

</div>

## Download

| System | File from the [latest release](https://github.com/Zaick99/DuckNote/releases/latest) |
|---|---|
| **Windows** 10,&nbsp;11 | `DuckNote.exe`, portable, nothing to install; or `DuckNote-<version>-setup.exe`, without administrator rights |
| **macOS** 14+ | `.dmg`, `arm64` for Apple silicon and `x64` for Intel |

There is no commercial certificate, so Windows and macOS warn on the first run. Check the file against `SHA256SUMS.txt`.
From then on it updates itself. [More](docs/guide.md#install-and-update).

## What it does

- **Pages** in books, with checklists, tables, charts, drawings and code in its colours. Every address in the text shows its state.
- **Scans** a range or your own groups: names, MAC and maker, ports, services, certificates, and what each device is.
- **Maps** with ports, cables, VLANs, VPNs and zones. Switches, routers, NAS and UPSes tell their health over SNMP or an API.
- **Calendar** by month and by week, with repeats, reminders and holidays, and `.ics` in and out.
- **Vault**: one password for notes, maps, calendar, scans and logins, and a lock that closes by itself.
- **Nothing gets lost**: previous versions of every page, a trash, a backup copy, and books you can keep in a synced folder.
- **In and out**: Markdown, PDF, CSV, SVG and PNG. **English and Italian**, light and dark.

The details of each are in the [guide](docs/guide.md).

## Questions

**Does it replace my notes app, my IP scanner and my network diagram?** For the network you look after, that is the idea: one
file instead of three programs. It has no phone version, and two people cannot write on the same page at the same time.

**Does it watch the network all day?** While it is open, and only if you ask: at the first start you choose between notes only,
checks by hand and monitoring. Closed, it checks nothing and warns nobody.

**Is it free?** Yes, under the MIT license, with no account and no telemetry. At start and every six hours it asks GitHub for
a newer version, and you can turn that off.

**What if I lose the password?** The note is gone. There is no recovery key, and that is the point: choose a long one and write
it somewhere safe. [More](docs/guide.md#encryption).

## Building

.NET 10 SDK. On Linux add `-p:EnableWindowsTargeting=true`.

```bash
dotnet build DuckNote.sln
dotnet test DuckNote.sln
```

Packages: `packaging/DuckNote.iss` for Windows and `packaging/macos/build-app.sh` for macOS. [More](docs/guide.md#building).

## License

[MIT](LICENSE). The map takes its look from [Vantage](https://github.com/levi-xy/vantage). Brands and icons belong to their
owners: [third-party notices](THIRD-PARTY-NOTICES.md). Scan only the networks you manage, or where you have permission.

<div align="center">

<sub>Example network in every picture. Windows ran under Wine; the macOS windows are a mock-up made from the Linux build.</sub>

<br><br>

<a href="https://github.com/Zaick99/DuckNote"><img src="assets/readme/finale.svg" width="100%" alt="Take the duck home. If it found the host that was down, leave it a star."></a>

</div>
