<div align="center">

<img src="assets/logo.png" alt="DuckNote" width="420">

**Technical notes, a network scanner, a network map and a calendar in the same window.**
Write an address in a sheet and DuckNote checks it; scan a subnet and the results
come back into the note; draw the network and every device shows its state;
keep the deadlines — certificate expiry dates arrive by themselves.
For Windows and macOS. One file, nothing to install.

[![Latest release](https://img.shields.io/github/v/release/Zaick99/DuckNote?style=flat-square&label=release&color=f5a524)](https://github.com/Zaick99/DuckNote/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Zaick99/DuckNote/total?style=flat-square&label=downloads&color=2ea043)](https://github.com/Zaick99/DuckNote/releases)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078d4?style=flat-square)
![macOS](https://img.shields.io/badge/macOS-14%2B-0078d4?style=flat-square)
![.NET](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
![Tests](https://img.shields.io/badge/tests-1034-2ea043?style=flat-square)
[![License](https://img.shields.io/badge/license-MIT-57606a?style=flat-square)](LICENSE)

[**Download**](https://github.com/Zaick99/DuckNote/releases/latest) ·
[Quick start](#quick-start) ·
[The window](#the-window) ·
[Writing](#writing) ·
[Network](#network--rete) ·
[Map](#map--mappa) ·
[Calendar](#calendar--calendario) ·
[Encryption](#encryption) ·
[Building](#building) ·
[Changelog](CHANGELOG.md)

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/map-dark.png">
  <img src="assets/readme/map-light.png" alt="DuckNote with the Mappa page open to look at: an office network drawn from Internet down to access points, printers and cameras, every device a card with its state and its front panel of ports, cables at right angles coloured by VLAN and thick by speed, and on the right the panels Reti and Legenda" width="900">
</picture>

</div>

> The interface is in Italian. Labels are quoted here exactly as they appear on
> screen, with their meaning in English. The pictures are real screenshots, taken
> on a demo note: private addresses and `example.local` names.

---

## Quick start

1. **Choose how you work.** After the initial vault prompt, a notification asks how much
   DuckNote does by itself: **Solo appunti** (it only writes), **Controlli
   manuali** (hosts are checked when you ask; the default) or **Monitoraggio**
   (an address typed in the text, `192.168.1.10` or `nas.example.local`, turns
   green or red a moment after you stop, and the hosts of the note are checked
   at intervals). **Impostazioni** › **Monitoraggio** › **Come lavori** changes it.
2. **Write.** The first sheet is ready in the first book. Write as in any
   editor.
3. **Make books.** The book button over the sidebar (**Nuovo libro**) adds a
   book, which is a folder in `Documenti\DuckNote`, and **+** a sheet in it;
   books and sheets are put in order by dragging them.
4. **Record an intervention.** A sheet per job: what was asked, what was done,
   what to check next; **Calendario** keeps the next check as a reminder.
5. **Look at the network.** **Rete** lists the addresses of the note and what a
   scan finds; **Mappa** draws devices, ports and cables, and **Leggi
   l'apparato** reads a switch by SNMP or API.
6. **Lock it.** **Impostazioni** › **Cassaforte** encrypts the whole note with a
   password.

**Without a network.** DuckNote needs no account and no server: everything
stays in the note on this computer. It checks the hosts of the note by itself
only in **Monitoraggio** (**Controlla da solo gli host della nota**), and looks
for a new version at start (**Controlla all'avvio**); both can be turned off in
**Impostazioni**.

---

## Download

| File | What it is |
|---|---|
| `DuckNote.exe` | Windows, portable, about 74 MB — the .NET runtime, WPF and the application in one file. Nothing to install. |
| `DuckNote-<version>-setup.exe` | Windows installer — installs for the current user, no elevation, with shortcuts and an uninstall entry. |
| `DuckNote-<version>-macos-arm64.dmg` | macOS, Apple Silicon — drag DuckNote to Applications. |
| `DuckNote-<version>-macos-x64.dmg` | macOS, Intel. |

Windows 10 (version 1809 or later) or 11, 64-bit; macOS 14 or later (15 or
later recommended, as for .NET 10). On Windows the map uses Microsoft Edge
WebView2, already part of Windows 10 and 11; where it is missing or cannot
start, the map page says what went wrong and the rest of DuckNote works
without it.

No binary is signed with a certificate yet: SmartScreen warns on the first run
on Windows, and on the Mac the app (ad-hoc signed) is opened the first time from
**System Settings › Privacy & Security › Open Anyway**. Only the first
installation needs it: the versions DuckNote downloads and installs itself open
directly. The SHA-256 of every file is published with each release, and the
running executable shows its own in **Impostazioni › Aggiornamenti** (Settings ›
Updates).

**DuckNote updates itself.** A few seconds after startup it asks GitHub for
the latest release; if it is newer, it downloads the file for this installation
(portable exe, installer or the disk image for this Mac), keeps it only if its
SHA-256 matches `SHA256SUMS.txt` of the same release, and installs it when
DuckNote closes — or at once, with **Riavvia e aggiorna** (restart and update).
It checks again every six hours, so a DuckNote left open for days updates too.
If the new version cannot replace the old one by itself, DuckNote says why and
opens what it downloaded (**Apri l'aggiornamento**): on the Mac the disk image —
drag DuckNote to Applications — on Windows the installer, or the new
`DuckNote.exe` in Explorer; then DuckNote closes by itself, after saving, so
the new version can take its place. A copy opened from the disk image or kept in a
read-only folder shows the release page instead. Automatic updates start from
0.0.18; on the Mac they are reliable from 0.0.20.

The Mac version is the same application rebuilt on Avalonia, with the sheet
and the map in the native web view: same pages, same files, same vault. On
first use macOS 15 asks whether DuckNote may reach the local network — the
scanner needs it.

---

## The window

A macOS-style window on the **Duck** design kit: traffic lights, a sidebar,
one orange accent, day and night themes that crossfade and can follow the
system, illustrations in the style of the duck.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/sheet-dark.png">
  <img src="assets/readme/sheet-light.png" alt="A sheet: title, text with addresses coloured by state, a checklist, a table and a code block; the sidebar with the sheets and their titles" width="900">
</picture>

*A sheet. Each address is coloured by its state: green up, red down.*

</div>

| Where | What is there |
|---|---|
| top left | the traffic lights, the button that **hides the sidebar** (`F9`) and the DuckNote logo |
| top right | save status, version, **Vai a** (search for sheets and commands), **padlock** (vault and quit), **Impostazioni** (press again to go back) and day/night |
| sidebar, top | **Fogli**, **Rete**, **Mappa** and **Calendario**, with the hosts that are down and the items due today or late. A running scan shows as a thin bar under **Rete**, and nowhere else. With the sidebar hidden the same four buttons move next to the logo, as icons. Use Left/Right or Home/End while one has focus. |
| sidebar | **Preferiti** and **Recenti** (favourites and last sheets opened, with their book), then **Libri** (Books): the books, each on a tile of its own colour, with its sheets in the same colour, the first line of each sheet under its name and their H1/H2 titles always at hand — what is folded stays folded at the next start; 🔍 searches them, the book button adds a book, + a sheet; a book or a sheet dragged up or down changes place, a sheet also into another book |
| sidebar, bottom | the monitoring card, with the button that checks the hosts of the note |
| above the page | the formatting bar, only while a sheet is open |
| the rest | the open sheet, or the **Rete**, **Mappa**, **Calendario** or **Impostazioni** page |

**All the room to the sheet.** `F9` (or `Ctrl+\`, or the button next to the
traffic lights) slides the sidebar away and the page takes the whole window;
the same key brings it back. While it is hidden, resting the mouse on the left
edge makes it **peek** over the page for as long as you use it, and
`Ctrl+Shift+F` brings it up with the cursor in the search.

**Settings are a list with a search.** On the left the sections in three groups —
**DuckNote** (**Aspetto**, **Scrittura**), **Rete** (**Monitoraggio**,
**Scansione**, **Raccolta**, **Accessi**) and **Dati** (**Cassaforte**,
**Aggiornamenti**, **Sistema**) —, on the right one column of settings. Type in
**Cerca** (`Ctrl+F`) to find a setting by any word; Enter opens its section and
points at its row. In a narrow window the list shrinks to its icons.

**Movement says what happened.** Buttons press in and spring back, the
segmented controls slide their pill to the chosen item, books, sheets, groups
and code blocks open and close in height, pages, cards, menus and warnings fade
in: the same curves on Windows and on the Mac, written out by hand where the
platform has none of its own. The card of a device slides in from the right and
its groups follow one after another; the circle of its state keeps breathing,
in the colour of the state. Every page arrives in a quick fade — the sheet,
the map and the calendar too, which on the Mac are web pages that fade by
themselves. The map arrives in a wave, from Internet down to the last device,
its cables behind them; the calendar day by day; the hosts of **Rete** in a
cascade, and those a running scan finds slide in one by one. With *Reduce
motion* on in the system, nothing moves.

**Notifications show the source and time above the message.** Select the
message to open the related page, **×** to dismiss it or **Azioni** for
choices such as **Fatto** and **Rimanda**. Right-click still works. A timed
notification stays open while the pointer or keyboard focus is inside it.
A reminder whose item is done, wherever it is marked, goes away by itself, and
one put off with **Rimanda** comes back even if the note was locked in the
meantime; the summary of the calendar is said once a day, and comes back only
with something new.

While locked, the whole window is one colour and asks for the password in
place; only the version and day/night stay on top.

---

## Writing

**A sheet is a page of paper**, and the page is all there is: no bar above it,
no strip below. Its title is written at the top and renames it; under the title
the words, the page number, the time of the last save, the zoom and whether the
note is encrypted. Title and margins **scroll away with the text**, so two
turns of the wheel leave the whole height to what you are writing. A click in
the empty space under the last line puts the cursor at the end of the sheet,
as on paper (`Shift`+click selects up to there).

**Sheets live in books, and a book is a folder.** The sidebar holds the books,
each in a colour of its own with its sheets and, under every sheet, its H1 and
H2 titles in the same colour; a click opens or folds a book (folded, it stays
so when DuckNote starts again), and a book dragged up or down takes another
place (an orange line shows where; **Esc** leaves it where it was). A sheet
dragged the same way goes above or below another sheet, also of another book,
or to the top of a book when dropped on its row; moved to another book, its
file goes to that folder. On disk every book is
a folder in `Documenti\DuckNote` (`~/Documents/DuckNote` on the Mac) and every
sheet a `.xaml` file in it, named like the sheet, so a book can be browsed,
copied or backed up like any folder. **Nuovo libro** adds a book with its first
sheet, **Rinomina libro** renames its folder, **Sposta nel libro** ▸ moves a
sheet and its file to another book, **Elimina libro…** asks before removing a
book with all its sheets. What is removed stays in **Cestino** (right-click on a
sheet or a book) for 30 days, and comes back as a copy with **Rimetti nella
nota**. **Esporta «…» in Markdown…** writes one book to a `.zip` — a `.md` per
sheet, images and drawings (as SVG) in `allegati/`, and a `README.md` with the
index and what did not convert cleanly — for a wiki or an archive.
**Aggiungi ai preferiti** pins a sheet under **Preferiti** at the top of the
sidebar, and **Recenti** lists the last sheets opened. A `.xaml` copied into a book by hand is a new sheet
at the next start, and files DuckNote does not know are left alone. With
encryption on, the folders and files get random names and their contents are
encrypted, so not even the names of the books show.

**The bar formats, the keyboard too.** Every command of the formatting bar is a
row in one table, with its icon, name, shortcut and state:

- toggles (bold, titles, lists, quote, code...) **stay pressed** where the
  cursor is;
- what cannot be used is **greyed out**, not hidden;
- every tooltip gives the **name and the shortcut**;
- the bar never wraps: what does not fit goes into the **⋯** menu;
- with nothing selected, a mark applies to the **word under the cursor**, or to
  what you type next;
- **Alt+F10** reaches the bar from the keyboard, the arrows move along it, Esc
  returns to the text;
- **Ctrl+Z** takes back what was done — text, a table, a bold word, a title —
  one step at a time, and **Ctrl+Y** puts it back; inside a drawing they work
  on its strokes.

**Enter starts a clean line** — no title, list, quote, code, bold or colour.
**Shift+Enter** keeps the formatting: the next list item, the next line of the
code block, the same title.

**Markdown-style starts**: `#`, `##`, `###`, `-`, `1.`, `[]`, `>` or ` ``` `
followed by a space at the start of a line turn it into a title, list,
checklist, quote or code block; ` ```powershell ` (or `bash`, `py`, `json`...)
and a space also chooses the language of the block.

**Code blocks have a bar.** On top of each block: the arrow that folds it down
to its name, the **name of the script**, written in place, the language of the
colours — **Automatica** guesses it and says which, or choose Bash,
PowerShell, Batch, Python, C#, JavaScript, TypeScript, JSON, YAML, XML/HTML,
SQL, CSS, INI, Dockerfile, Rust or Go — **Copia**, which copies the whole code
in one click, and **Elimina**, both as icons with their names in the tooltip.
Folded, a block is only its bar: the name, how many lines, **Copia** and
**Elimina**. In a block **Shift+Enter** goes to a new
line of code and **Enter** leaves it for a normal line.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/code-dark.png">
  <img src="assets/readme/code-light.png" alt="Three code blocks in a sheet, each with its bar: «Pulizia log» in PowerShell, open and coloured, with the language menu, Copia and Elimina; «backup.sh» folded down to its name and its 3 lines; an unnamed block that Automatica recognised as JSON" width="720">
</picture>

*Code blocks: a name, the language of the colours, Copia and Elimina; folded, only the bar.*

</div>

**Also in the note**: text colours from the theme, highlight, inline code,
links (http, https, mailto; Ctrl+click opens them), real tables — put where the
cursor is, splitting the line when it is in the middle; right-click a cell to
add or remove rows and columns —, separators, find and replace, and framed
**drawings, images and charts** the text wraps around, with icons on their bar
(draw, change the numbers of a chart, the drawing tools, ✕ to take one off).
Right-click on a table,
a separator, a code block or a quote deletes it (Ctrl+Z brings it back).

**Lines and sheets that point elsewhere.** Right-click on a line:
**Crea attività da questa riga** puts it in the calendar as a to-do (today,
tomorrow or in a week) and makes the line its link, and **Collega a un
foglio** links the selection to another sheet. Both links go by id, so a sheet
renamed or moved to another book still opens with Ctrl+click (⌘+click on the
Mac), and the card of the to-do opens the sheet on its line. Under the title,
**Citato da** lists the sheets that point to the open one; links that no
longer lead anywhere, and to-dos whose line was removed, are counted there
(**Ricollega a un'attività** ties a to-do to another line).

**Addresses live in the text.** IPv4, IPv6 and domain names are collected from
the whole note, mid-sentence included, set in monospace and **coloured by
state** — green reachable, red down, grey never checked — a moment after you
stop typing, without the text moving. File names, versions and e-mail
addresses are left alone; so is what is written in code blocks. Right-click on
an address: analyse it now, show its card, stop analysing it (and put it back
later), copy it.

---

## Network — Rete

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/network-dark.png">
  <img src="assets/readme/network-light.png" alt="The Rete page: the hosts table with state, address, name, response time, system and ports, an iPhone and a MacBook recognised as such, and the card of the MacBook with its model, macOS version, what it was recognised from and its mDNS services" width="900">
</picture>

*The hosts of the note and of the map; the card says what a device is and how DuckNote knows.*

</div>

| Command | What it does |
|---|---|
| `192.168.1.0/24` + **Analizza** | scan a range (CIDR, `from-to`, `.1-254`, comma-separated lists); while a scan runs the same button is **Ferma** (stop) |
| **Controlla la nota** | keep in the list only the hosts of the note (sheets and map), and check them now |
| **Controlla «gruppo»** | with a group chosen, the same button scans all of it: its networks, ranges and addresses |
| **Esporta** ▾ | what is shown, into the sheet as a table (**Tabella nella nota**) or to a CSV file that Excel opens as is |
| **Gruppi** (left) | **Tutti**, **Nota**, **Mappa** (the devices drawn on the maps), your scan groups, **Ricerca** (what a scan from the top bar found outside the note and every group: it stays until DuckNote closes, **Svuota** clears it): a click chooses the group the table shows; the arrow opens it, with its hosts and its commands; the switch is its **Ping**; **+** makes a new one |
| **Tutti · Attivi · Spenti · Da controllare** | all, up, down, to check — counted and filtered inside the chosen group |
| search box | free text, or by field: `ip:` `nome:` `mac:` `porta:` `os:` `tipo:` `produttore:` `gruppo:` `web:` `nota:` `stato:` — inside the chosen group too |
| **Messi da parte** | hosts set aside, one click (or a right-click on the table) to take them back |

Every row starts with a dot — **green online, orange to check, red offline** —
then the IP and the name. Selecting a row opens the card of the host on the right
(beside the table when the window is wide enough, over it otherwise, like the
card of a device on the map; **×** or `Esc` closes it), with
everything the scan collected: names, MAC and vendor, response time, the
operating system and the kind of device with **what they were recognised
from**, the model when the device says it, open ports and services, the
services it announces over mDNS, HTTP/SSH/FTP/SMTP banners, TLS certificate,
SNMP, UPnP, SMB shares, WMI inventory. A click on a field copies it; the row
says **Copiato** for a moment. A click in the table highlights the whole row,
without a box around the cell.

**Devices are recognised from many clues, not from one.** The time-to-live of
the answer tells the family (64: Linux, macOS, iOS, Android; 128: Windows;
255: network gear) but not which one; DuckNote weighs it together with the
maker of the network card (the whole IEEE registry is built in), the ports
only some systems open (62078 only iPhones and iPads, 135 only Windows, 5555 is
Android's adb, 8008/8009 Google Cast, 8291 MikroTik's Winbox, 8123 Home
Assistant — tried on every host besides the ones you chose), the names
(`iPhone-di-Marta`, `DESKTOP-4F2K9QX`, `Galaxy-S23`, `raspberrypi`), what the
device announces over mDNS (a Mac says its model and macOS version, an Apple
TV or a HomePod theirs, a Chromecast its name, a printer its model; Linux with
Avahi says so), the banners of SSH, HTTP, SNMP and UPnP, and WMI when it is
there. A private, rotating MAC with a time-to-live of 64 is a phone. With few
clues the card says only the family. On the Mac every host used to look like
Windows: the time-to-live .NET reports there is the one sent, not the one
received — DuckNote now reads the real one from the answer itself.

**The card has the commands of its host.** **Ricontrolla** analyses it again,
in full. **Apri** ▾ offers what its open ports allow: its web pages (`https`
first), its shares (in the Finder on the Mac, in Explorer on Windows), a
terminal with SSH on the Mac, Remote Desktop on Windows. The bell starts a
**Promemoria** tied to it. **⋯** copies its address, shows it on the map (when
a device of a map has its address), adds it to a group or takes it out
(**Gruppi** ▸), and sets it aside. The same commands are in the right-click
menu of the table.

**The full analysis runs once per start.** After that, the monitor and every
new check only **ping**: names, MAC, ports and the rest stay as they were found.
A host that comes back on is analysed in full again. Automatic checks never
pop up a notification; the ones you start do.

**A host that was up is not called down on one lost ping.** When it does not
answer, it keeps its state and its details until the end of the scan; then it
is asked again, calmly, a few at a time — pings with more patience and a
knock on the ports it had open and on the common ones — and only if it is
silent again it turns red.

**Hosts that drop the ping are found on their ports.** With **Verifica le
porte degli host offline** (in **Impostazioni**, on by default), a host that
does not answer the ping is knocked on at the common ports of PCs, phones,
printers and network gear, and at those it had open, before being called
down: one that accepts *or refuses* the connection is up (a refusal is the
host answering). It applies to the analysis, to every check and to the
monitor. Pings go out in steps (the second one 300 ms after the first, not
together), at most 256 at a time, and a ping that fails on this computer
(resources over, say) leaves the host **to check**, not down.

### Scan groups

**Name the parts of the network you scan, and scan them by name.** The note
has two groups of its own: **Nota** — the addresses written in the sheets — and
**Mappa** — the devices drawn on its maps. Next to them, any number of groups:
**Server**, **Telecamere**,
**Laboratorio**, each with its networks (`192.168.40.0/24`), ranges
(`192.168.50.10-50`), single addresses and names, one per line. The editor
says how many addresses a group covers and points at the first line written
wrong.

**The groups are a list on the left, like the items of the sidebar.** One row
per group — **Tutti** first, then **Nota**, **Mappa**, your groups and
**Ricerca** — with
its coloured tile, its name, the red pill of the hosts down and the green one
of the hosts up, and its **Ping** switch. A click chooses the group: the table
shows its hosts, and **Tutti · Attivi · Spenti · Da controllare** and the
search count and filter inside it. The arrow opens a group in place: its hosts
under it, indented like the headings under a sheet (a click opens one), and
**Analizza** and **Modifica**.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/groups-dark.png">
  <img src="assets/readme/groups-light.png" alt="The Rete page: on the left the groups Tutti, Nota, Mappa, Server, Telecamere, Laboratorio and Ricerca as sidebar rows with their tiles, red and green pills and Ping switches; Server chosen, so the table shows its two hosts and the filters count inside it; Laboratorio opened, with its hosts and the commands Analizza and Modifica" width="900">
</picture>

*The groups on the left: Server chosen, Laboratorio opened.*

</div>

- **Ping, group by group**: the switch of **Tutti** turns the whole monitor on
  or off; the one of **Nota** decides whether the addresses of the sheets and
  the map are checked by themselves; the one of a group, whether its hosts are
  (single addresses at once, the hosts of its networks after their first
  scan); the one of **Ricerca**, whether the hosts found by range scans outside
  every group are too. The choices of **Nota** and **Ricerca** are saved in the
  note, with the groups;
- **groups are edited in one click**: **Modifica** in an opened group, **+**
  for a new one, and from a host — right-click, or **⋯** in its card —
  **Gruppi** ▸ adds it to a group, takes it out of one that lists it, or starts
  **Nuovo gruppo con questo host…**;
- a scan of a range no longer drops the hosts of the groups, and a host found
  by a range scan shows up in its group by itself;
- in the table a pencil marks what is written in a sheet and a small map what
  is drawn on a map; the hosts of a monitored group get neither;
- groups are saved inside the note, encrypted with it when the vault is on;
- **Mappa** holds only the devices drawn on the maps of the note, with
  **Controlla la mappa**; it has no switch of its own: the one of **Nota**
  covers the sheets and the maps together;
- **Ricerca is temporary**: what a scan from the top bar (or **Analizza la
  rete** in a zone of the map) finds outside the note and every group stays
  while DuckNote is open, is not saved with the last scan and adds nothing to
  the calendar; **Svuota** clears it. Drag a host onto a map, write it in a
  sheet or put it in a group to keep it.

---

## Map — Mappa

**Draw the network, and every device shows its state.** **Mappa** is a canvas
for the network as it is cabled: devices, cables with their ports and VLANs,
zones for the subnets. It is drawn by hand, or started from what the scan
already found, and it is saved inside the note — encrypted with it when the
vault is on. A note can hold several maps (an office, a home, a lab): in the
view they are tabs at the top (right-click one for rename, duplicate,
delete), while editing the menu with the map's name switches between them.
The look follows [Vantage](https://github.com/levi-xy/vantage) (MIT) almost
one to one.

**A map opens to look at.** Clean, without the library and the tools, with
two panels at the top right: **Reti** — every zone with its VLAN and subnet,
and the VLANs of cables outside every zone; a click lights up only that VLAN —
and **Legenda**, with only what the map really uses: the speeds, the kinds of
line, access and trunk ports, the VLAN bars of the ports, the VPN services.
Bottom left, the zoom, **Adatta** and **Modifica mappa** (or `E`), which opens
the library, the tools and the editable card; **Fine** goes back to looking. An empty map opens ready to draw. In the view a click
on a device shows its card to read, with **Promemoria**, and dragging moves
the view.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/map-switch-dark.png">
  <img src="assets/readme/map-switch-light.png" alt="The map being edited: router, firewall and the core switch selected, with its 24 RJ45 jacks, 4 SFP cages and the VLAN bars under each used port; its card on the right with the name, the kind and the state on one line, the quick commands Controlla, In Rete, https and http, the Rete section with address and MAC, the Lettura section with the protocol (Auto, v1, v2c, v3, API) and the access, the start of Apparato, and Promemoria, Duplica, Nascondi and Elimina at the bottom" width="900">
</picture>

*Editing: a switch with its jacks, SFP cages and VLAN bars, and its card — quick commands under the name, then Rete, Lettura and Apparato.*

</div>

| Where | What is there |
|---|---|
| top bar | the map menu; **Sposta · Collega** (move, connect); **Zona**; undo and redo; the **VLAN** filter; the search; **Disponi** (lay out); **Esporta** (export) |
| left, **Apparati** | 18 kinds of device — Internet, firewall, router, switch, access point, server, NAS, PC, laptop, phone, printer, camera, IoT, UPS, virtualizer, virtual machine, container, other. Drag one onto the map, or click it or press Enter to drop it in the middle. Click the **Apparati** and **Dalla rete** headings to collapse them independently |
| left, **Persone** | the people of the map: how many devices each has, who is at home (one of their phones answers); a click lights only their devices |
| left, **Dalla rete** | the hosts DuckNote knows — written in the sheets or found by a scan — with their state, group by group: **Tutti i gruppi**, **Nota**, a scan group, **Ricerca**. Dragged onto the map, a host arrives with its name, address, MAC, vendor and the kind of device the scan recognised. **Aggiungi tutti** brings in those of the chosen group still missing, each into the zone of its subnet |
| right | the card of what is selected: a device, a cable, a zone, or several of them. Dragging its left edge widens it up to 640 pixels, never more than 60% of the map, and the width is remembered: fields fill their row, pairs of fields sit side by side, the port grid follows the front panel, the notes grow with their text |
| bottom | how many devices, cables and zones, how many devices are down, the warnings, the hidden devices; the zoom |

**Every device is a card.** Its tab sits astride the top edge with the name
and the state — **UP**, **DOWN**, **?** to check —; the top border takes the
colour of its kind (red when it is down), and a device without an address has
a dashed border. On the card, the icon, the model, the address and what is
known now: the response time and the system, *non risponde*, the place.
Computers, phones, servers, NAS, VMs and IoT devices carry the logo of their
system on a corner of the icon (Windows, macOS, iOS, Android, Linux, Ubuntu,
Debian, Raspberry Pi OS, FreeBSD). Internet is a cloud outlined in its blue,
with the speed of the line and its provider. Network devices, NAS, UPSes and
printers carry the logo of their maker before the model — 61 of them, from
Cisco, Ubiquiti, MikroTik, HP, Aruba and Fortinet to Synology, QNAP, APC and
Eaton — recognised from the model, from the SNMP or API reading or from the
maker of the network card. A NAS draws its bays, one drawer each, with the
disks in them and two LEDs on each, like the jacks (`Dischi 3/4`); a UPS draws its battery, filled as much as it is
charged and edged in yellow while it runs on it, and says how long it lasts. Typing an
address the scan already knows fills the empty fields of the card at once —
MAC, make and model, kind, name, system.

**The card of a device is split into tabs.** Under the name, the kind and the
state, one row of quick commands, then the tabs: **Generale** — **Proposte**,
**Rete** (address, MAC, what faces the Internet), **Apparato** (model and
maker, system or platform, serial and firmware, place, owner), the line and
**Note** —; **Porte** — the ports and **Collegamenti** (**Cavi** for the
Internet) —; **Dischi**, or **Batteria** for a UPS; **Lettura** — how the
reading went, the Internet lines, **Scoperta** and **Salute** —; and
**Avvisi**. Only the tabs with something to show appear; a yellow or red dot
says where to look, **Avvisi** counts the warnings, and the chosen tab stays
from one device to the next. **Promemoria**, **Duplica**, **Nascondi** and
**Elimina** stay at the bottom, outside the part that scrolls, **Elimina**
always last. **Proposte** gathers everything the scan and the readings know
that the card or the map lacks — empty fields, a name, cables, ports, the port
panel, VLANs —, each with its button, or all together with **Applica tutte**
in one step that one **Annulla** takes back.

**The ports are on the card, as on the real thing.** Every device but
Internet can have ports — copper and, apart, **SFP** cages — chosen with one
click among the usual numbers of its kind (5, 8, 16, 24, 48 for a switch; 1 or
2 for a PC) or written. The front panel draws them: RJ45 jacks with their
contacts and link LED (green up, red down), SFP cages, up to 8 in one row and
then odd on top and even below; under each port the bars of its VLANs, in
their colours (tall: untagged), and on a single row the number above and the
name of what is at the other end below. A port is taken when a cable names it
(`Gi1/0/12` is 12, `LAN2` is 2; on a device that counts from zero, like
Linux's `eth0`, `eth0` is the first; `Te1/0/1`, `sfp-sfpplus1` are SFP).
Resting on a port opens its card: number and name, state and speed, what is
at the other end, its VLANs with the names of their zones.

**Every device with an address is checked like an address in a sheet.** Green
up, red down, grey never checked; a cable to a device that is down turns red
and dashed. The monitor pings the devices of the map together with the hosts of
the sheets, and they count in the badges of **Rete**. Under the name of a
device's card, **Controlla** checks it now, **In Rete** opens it in **Rete**,
and what the scan found open on it — its web page, the shares, SSH, the remote
desktop — opens from the same row; **Promemoria**, at the bottom, starts an
item of the calendar tied to the device.

**Cables carry what it takes to rebuild the network.** The type — copper,
fibre, Wi-Fi, VPN, WAN — the speed, from 10M to 100G, the port at each end
(`Gi1/0/12`, `eth0`) and the VLANs (`10`, `10,20,30-35`, `trunk`). They run
**at right angles**, around the other cards and without running over each
other; a cable that names a port leaves from that jack. As with draw.io
connectors, an end leaves from the side facing the other device and follows it
when devices move, or stays on the side of the card it was dropped on; the
ends of a selected cable drag to another side, port or device. From any
device, the Internet cloud included, a cable goes straight onto a jack; from a
device's card, **Collega a…** picks the other end from a list, and in the cable
card each port is chosen on the panel of its device. **Thicker the
faster**, the speed written by the end it arrives at; **green** when a device
answers, **red and dashed** when one end is down, **in the colour of its
VLAN** for an access port (the colour of the zone with that VLAN), dark over a
light second line for a trunk, dotted for Internet, dashed for Wi-Fi. Two
cables between the same two devices run side by side, as an aggregate or a
spare link does; an aggregate drawn as one cable (LAG, 2 to 8) says
`2 × 10G`, and a Wi-Fi link its network and band (`IOT · 5 GHz`). The editable card of a device lists its ports with their
cables, copper and SFP; a click on one selects that cable.

**VPN links show their service.** A VPN link can say what carries it —
**Tailscale**, **NetBird**, **NordVPN Meshnet**, **ZeroTier**, **Cloudflare**
(tunnel, Zero Trust), **WireGuard**, **OpenVPN** or **IPsec** — and then it
is drawn in the main colour of that service's logo, with the logo on the
link by the device it reaches (red and dashed only when an end is down). The
ends are interfaces (`wg0`, `tailscale0`), not jacks: they light no port. The
legend gets one row per service, with its logo.

**Virtualization has its own pieces.** A **virtualizer** says its platform —
Proxmox VE, VMware ESXi, Hyper-V, Docker, Kubernetes, QEMU / KVM, VirtualBox,
Nutanix, LXC / Incus, Podman, TrueNAS — and shows its logo instead of the icon;
**virtual machines** and **containers** hang from it by a **virtual** link,
drawn with the platform's logo and lighting no port.

**What faces the Internet is marked.** In the card of a device, **Esposto su
Internet** switches on the exposed ports (`443, 8443/tcp, 51820/udp`, ranges
too) and the public URL, which opens in the browser with one click — only
`http` and `https`, checked again by the app. An exposed device gets an orange
globe on its card and its exposed ports on the card's last line; the legend
counts them.

**Switches say what is plugged where (SNMP).** In the card of a switch, a
router, a firewall, an access point, a server, a NAS, a virtualizer, a UPS or a
printer, the switch of **Lettura** has DuckNote read the device every 10
minutes while the map is on screen: what it is (maker, model, serial, firmware, place) and
how it is doing (processor, memory, sensors, PoE, Spanning Tree), its
interfaces and their counters, its physical ports, the LLDP and CDP
neighbours, the MAC addresses learnt on each port, its ARP table and its
VLANs; the disks of a NAS with their SMART data and its volumes (Synology,
QNAP, and TrueNAS or any Linux through HOST-RESOURCES), the battery, load and
alarms of a UPS. SNMP v1,
v2c or SNMPv3 — MD5, SHA and SHA-2 signatures, DES and AES encryption, found by
themselves with **Automatica** — and only towards local addresses: the
community and the passwords never leave the network. From the
reading, **Proposte** offers what the map lacks — **Collega «NAS»** for a cable
that is not drawn, with the ports on both sides and whether LLDP, CDP or the
MAC table says so; **Completa** for the ports and the speed of a cable already
there; the name and the card itself (model, serial, firmware, type); the port
panel of the device; the VLANs of the device and of its cables — one at a time
or with **Applica tutte**, which one **Annulla** takes back. **Leggi
l'apparato** reads the device at once and completes its own card in one step,
by kind — the port panel with its SFP cages, the disk bays of a NAS, the power
of a UPS, model, name, serial and firmware —, only what the card lacks, and
says what it filled. What a switch sees
of a PC is proposed in the PC's card too, saying whose reading it comes from.
Nothing is moved or deleted by itself: a device that sits under another one on
the map is only pointed out. **Rinomina da SNMP** gives devices the name their
readings know, and **Collega da SNMP** draws the cables the readings see, with
their ports — from the right-click menu, or for a whole selection, in one
step.

**A new device finds its port.** A device put on the map — from the library,
from **Dalla rete**, with **Aggiungi tutti** — is cabled by itself as soon as
a reading sees it: the switch, router or access point that has it as LLDP, CDP
or MNDP neighbour, or its MAC on a free port — alone there, unless it is a
switch or an access point heading what is behind it —, gives the cable with
its port, speed and VLAN, and a client of an access point goes on its radio,
in Wi-Fi. A device behind a switch that is not read hangs from that switch,
and when no one sees it, a device that is read itself says where it is
plugged. When it is not clear nothing is drawn, and **Collega da SNMP**
remains. The cables are one step of **Annulla**, and a line says where they
went. Their speed then follows the port at every reading — a NAS that falls to
100 Mbit/s shows it — until a speed is chosen by hand in the card of the
cable.

**Each device is read with its own access.** **Impostazioni › Accessi** holds
named accesses: SNMP with its version, community or v3 user, or an API — a
**UniFi** console with its API key, a **MikroTik** router with the user of its
REST service. **Vale per** gives an access by itself to addresses, networks,
ranges and names (`10.0.0.0/24`, `10.0.0.1-50`, `sw-*.example.local`); a
device with neither is read with the SNMP of the settings — routers and
firewalls as well as switches. In **Lettura**, the card of a device chooses
the protocol — **Auto**, **v1**, **v2c**, **v3**, **API** — and then the
access among those of that protocol: the default SNMP with that version
(**Community predefinita**, **Utente v3 predefinito**), the accesses of the
settings, or **Nuovo accesso…**, which opens the access window with the kind
and the version already chosen; once saved, the device is read with it at
once. **API** picks the access of the maker recognised on the card, and a line
under the menu says what will be used or what is missing. **Prova** reads a
device with the access before it is saved and says what answered or what to
fix; a reading that fails says with what the device was asked and, when other
devices of the map answer with a named access, suggests it — a community is
never tried on a device by itself. The gear beside the access opens
**Modifica «Console UniFi»…** — the window of the access in use, for its key,
community or v3 user —, **Nuovo accesso…** and **Gestisci accessi…**, which
opens **Impostazioni › Accessi**;
an access renamed there takes along every device that uses it, on every map of
the note. The credentials stay in the settings (in the encrypted container with
the vault); the map keeps only the name of the access. Consoles and routers
with a self-signed certificate are trusted the first time and from then on only
with that certificate, as with SSH.

**UniFi consoles show their real ports.** UniFi OS lists dozens of virtual
interfaces as Ethernet, so a Dream Machine SE looked like a 48-port switch.
DuckNote recognises the UniFi consoles, gateways, switches and access points —
from SNMP, from the model written on the card or from the Ubiquiti discovery
on UDP 10001 — and draws their panel as it is: 8 LAN ports, the WAN and two
SFP+ on a UDM SE, each cable on its jack. UniFi devices speak SNMPv3 with SHA
and AES-128 and one password, for authentication and encryption — or the
console answers for all of them through its API: one reading gives every
device of the site with its ports and PoE, its radios, the uplinks between
devices, the clients on each port with their names and the networks with
their VLANs. A device in **Automatico** that does not answer in SNMP — an
access point, a UniFi UNAS — is read through the UniFi console of the map that
knows it, with the key that already goes to that console. A MikroTik read
through REST gives the same as SNMP, MNDP neighbours included.

**A UniFi gateway says how the Internet is doing.** A Dream Machine or a Cloud
Gateway read through its API gives, in **Lettura › Internet**, each line with
its state — `Buona`, `Scarsa`, `Pessima`, `Di scorta`, `Giù` —, its jack and
provider, the availability and the mean latency the console measures, the
drops, the targets it checks and the packet losses, high latencies and
outages of the last 24 hours. A poor line lights the second LED of its WAN
port, is named in **Porte**, raises a warning with what to do and goes into
**Copia diagnostica**, ready for the provider. A UniFi UNAS shows its disks
like any NAS — bays, SMART health, bad sectors, temperatures, the life left in
an SSD, the cache and the storage pools — from its UniFi Drive app, read with
an API key created on the UNAS.

**One click explores the network.** In the **Lettura** section of a card,
next to **Leggi l'apparato**, **Esplora la rete** reads the device and then,
one after the other, its
LLDP, CDP and MNDP neighbours that are network devices with a local address,
each with its own access (four at a time; at most 64 devices and five
minutes); from a UniFi console read through its API, all its devices come at
once. When it is done a summary lists what the map lacks, by group: the
network devices, the cables between them
with the port at both ends, the hosts on each port — the MAC address on the
port that sees the fewest, the address from the ARP tables, name and type from
the scan or from the maker of the card — the unmanaged switches where several
devices share a port and nobody introduces them, the Wi-Fi clients of the
access points, the hosts without an address, what is missing on the cards and
cables already drawn, and the VLANs. **Aggiungi** puts the chosen groups on the
map in one step that one **Annulla** takes back: the new devices go below the
one they hang from, a computer behind its IP phone, and nothing already drawn
moves. Exploring again compares with the map as it is then: what is already
drawn — known by address, MAC, serial or name — is never proposed twice, and
only what was deleted, or never added, comes back.

**A router tells what it knows.** **Scoperta**, in **Lettura**, sums up what
the reading of a device knows — the network devices it sees, its clients (how
many on Wi-Fi, with a name, already on the map) and the networks with their
VLANs — and, after an exploration from there, what all the devices read know.
A router or a firewall just placed on the map explores by itself as soon as
it answers: the summary opens on **Quello che sa …**, with the devices, the
clients, the networks and the Internet lines it knows, then what to add.

**Traffic runs on the cables.** Every cable measured by a device read via SNMP
says in its middle how much goes down and up (`↓ 760 ↑ 41 Mbit/s`), seen from
the device below it; yellow above 70% of the port speed, red above 90%. The
tooltip says which port, over how long and how full it is, and the card of the
device lists its busiest ports.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/map-snmp-dark.png">
  <img src="assets/readme/map-snmp-light.png" alt="An office map: Internet, a firewall and a core switch read via SNMP, with an access point, a NAS and a server below it and a printer not connected yet; the traffic written on each cable, the NAS cable in yellow at 76%; on the right the card of the switch with three proposals at the top — the name of the firewall from LLDP, Collega «Stampante» from the MAC table and Cavo con «Server» from LLDP — and Applica tutte, then Rete, and Lettura switched on with the protocol and the access" width="900">
</picture>

*A switch read via SNMP: traffic on its cables, its proposals at the top of the card, Lettura with protocol and access.*

</div>

**Every port says how it is.** On a device read via SNMP or through its API
the jacks light as the ports are: the link LED green when a port is up, red
when it is down while the map has a cable on it; a port shut down in the
device's configuration (**disattivata**) is faded and crossed out. A second
LED blinks when the port has a problem: red for new errors, PoE faulty or
Spanning Tree broken; orange for half duplex, a link slower than it should be,
packets discarded, a link that went down and came back. A Gigabit port stuck
at 100 Mbit/s is the classic case: DuckNote knows what each port can do — from
its name, from the MAU-MIB of the switch, from the UniFi API — and says why:
the cable when the other end can do 1 Gbit/s too, its network card when a
computer offers only 100 Mbit/s; a printer or a phone at 100 Mbit/s is only
noted. Resting on a port says since
when it is up or down (`Accesa da 3 giorni`), its speed and duplex, its PoE
(`PoE: dà corrente (6,4 W)`), its errors (`12 errori negli ultimi 2 minuti`)
and its problems, or `Nessun problema`. **Porte**, in the card, counts the
ports up, down and disabled, gives its verdict — `Nessun problema sulle
porte` or `3 porte con problemi` — and lists the problems, the worst first; a
port that Spanning Tree blocks is only noted as a backup path. Only new errors
count — the counters are compared with the reading before — so what a switch
has counted since it started raises no alarm.

**How a device is doing.** **Salute**, in the card of a device that is read,
opens with a verdict — `Nessun problema`, with what was checked, or the
problems, the worst first —, then the processor and the memory with a line of
the last readings, the sensors the device reports (temperatures, fans, power
supplies, voltages and power draw, in Italian: `Temperatura CPU`, `Ventola
2`), the PoE budget, the Spanning Tree and since when the device is on. It
comes from SNMP — HOST-RESOURCES, UCD-SNMP, ENTITY-SENSOR, CISCO-ENVMON,
POWER-ETHERNET, BRIDGE-MIB and the MIBs of MikroTik, Synology and QNAP — or
from the UniFi and MikroTik APIs. **Copia diagnostica** puts all of it on the
clipboard as text — health, ports, disks, UPS and every problem — without any
credential, ready for a ticket.

**The disks of a NAS show like ports.** Each bay has the LED of the state the
NAS reports and one for its problems; resting on it says the model, the
temperature, the SMART health, the bad sectors and how many are new, the read
retries and the life left in an SSD. **Dischi**, in the card, gives a verdict
like **Porte** (`2 dischi con problemi`) and lists the problems; under each
disk, its SMART line.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/map-health-dark.png">
  <img src="assets/readme/map-health-light.png" alt="The office map with the core switch selected: its card on the Lettura tab — Porte and Lettura marked with a dot, Avvisi with 2 —, scrolled to Salute, with 1 problema da guardare — Alimentatore PS2: critico —, the processor at 47% and the memory at 62% of 8 GB, each with its bar and a line of the last readings, the temperatures of the CPU and of the inlet, two fans, two power supplies, the power draw, PoE 14 W di 240 W, the Spanning Tree and Acceso da 41 giorni, then Copia diagnostica, with Promemoria, Duplica, Nascondi and Elimina held at the bottom; on the map, the pointer on the second bay of the NAS, edged in red, and its tooltip: Alloggiamento 2, WD Red Plus, 8 TB, 41 °C, Salute SMART da controllare, Settori danneggiati 24 (3 nuovi), Tentativi di lettura 2 and its two problems" width="900">
</picture>

*The health of a switch read via SNMP, and a NAS disk with new bad sectors.*

</div>

**Warnings point at what deserves a look.** A yellow or red sign on a card,
with the count when there are more, and in **Avvisi**, in the card, the reason
and what to do:
Telnet, FTP, rsh or VNC open; risky services exposed to the Internet (red); a
public address in http, a management page only in http; a certificate expired
(red) or expiring within 14 days; a slow cable — below 1 Gbit/s between
network devices, 10 or 100 Mbit/s to a computer, a server or a NAS; two devices
with the same address; a MAC that now answers at another address (**Usa …**
writes the new one); cameras and smart devices in the same network as servers
and computers; a processor or a memory under strain, a device too hot, a fan
or a power supply failing, PoE faulty or near its budget, a Spanning Tree that
keeps changing, a restart; ports with PoE faulty, broken by Spanning Tree,
slow (a Gigabit port stuck at 100 Mbit/s), discarding packets or going down
and up; a failed disk or one to check,
its SMART health, bad sectors (red when they grow), a hot disk, a worn SSD or
new read retries, a degraded volume or one over 90% full; a UPS on battery, with a low battery or one to replace, overloaded,
with a failed self-test or an alarm; an Internet line that is poor or down, a
backup line without link. The count at the bottom opens the list,
red first; **Ignora** silences one warning of one device, and it is written in
the map.

**Devices belong to people.** The **Persone** tab of the library holds the
people of the map; **Di chi**, in a device's card, picks one or writes a new
one. A person is at home when one of their phones answers (a green dot); a
click lights only their devices, the search finds devices by their owner and
the CSV export has a column for it.

**Wake a device up.** When a device with a MAC does not answer, **Accendi**,
among the quick commands of its card, sends the Wake-on-LAN magic packet (UDP 9 and 7, to the
broadcast of the local networks); 45 seconds later its address is checked
again. On the **Rete** page the same is **Accendi (Wake-on-LAN)** in the menu
of a host that is down.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/map-vpn-dark.png">
  <img src="assets/readme/map-vpn-light.png" alt="The Sedi e VPN map: a firewall linked to a NAS by Tailscale, a VPS by WireGuard, another office by IPsec, a laptop by NetBird, a Raspberry Pi by ZeroTier, a PC by NordVPN Meshnet, a wiki by Cloudflare and a technician by OpenVPN, each link in the colour of its service with its logo" width="900">
</picture>

*VPN links in the colour of their service, each with its logo.*

</div>

**Zones are subnets.** A coloured area with a name, a network
(`192.168.10.0/24`, with its number of usable addresses) and a VLAN. Moving a
zone moves what is inside it. **Zona** (or `Z`) draws one: press it and drag on
the map, one zone at a time; **Raggruppa in una zona** puts one around the
selected devices.
Its card scans the zone's network (**Analizza la rete**), and the hosts of the
scan that belong to it and are not on the map yet are one click away there.

**Find what you are looking for.** The search lights up the devices that match
by name, address, MAC, model, place, note or owner, and Enter jumps from one to the
next. The **VLAN** filter keeps lit only the cables, zones and devices that
carry the chosen VLAN.

**Disponi lays the network out from the top** — or **Da sinistra a destra**,
which the map remembers. Internet, then firewall, router, switches, then what
depends on them, each centred above its own; the many end devices of a switch
go into a grid under it, unconnected devices at the bottom, and zones follow
their devices. With devices selected, only those are arranged. One `Ctrl+Z`
undoes it.

**Big groups fold into bubbles.** The devices below a switch or an access point
go into a bubble that says how many they are, how many answer and how many do
not; a click opens it again. A middle click on the device, **Comprimi i figli**
in its right-click menu, or **Comprimi i gruppi grandi** under **Disponi** for
every device with more than 8 end devices below; its ports stay lit. Bubbles
are a way of looking: they are remembered on this computer and work in the
view too. **Nascondi** takes a device off the map with everything below it,
written in the map; **Mostra i nascosti**, at the bottom, brings them back
faded.

A device with notes shows a small sign on its card, with the note as its
tooltip.

**Editing feels like a drawing program.**

- drag to move: positions snap to an 8-pixel grid and to the centres of other
  devices, with a guide line; `Alt` moves freely;
- `Shift`+drag selects with a rectangle; a drag on the empty canvas pans; the
  wheel or a pinch zooms;
- a cable is pulled from the dot on the edge of a device (in **Collega**, from
  anywhere on it); dropped on the empty canvas it offers a new device, already
  connected;
- **from port to port**: hold a jack of a front panel pressed for a moment,
  then pull — the cable leaves from that port and, dropped on a jack of another
  device, takes that port too, named like the device's other ports
  (`Gi1/0/5`, `ether5`, `eth4`, `sfp1`); dropped on the body it takes the first
  free port. **A port holds one cable**: a jack already taken lights red and
  refuses it. Held on a taken jack, the pull moves that cable to another port
  (even of the same device); a click on a taken jack selects its cable;
- a double click on the canvas adds a device right there; on a device, it
  renames it;
- copy, cut, paste and duplicate work on devices together with their cables;
  pasting a list of addresses creates one device per address;
- align and distribute several devices from their card;
- undo and redo for everything, map by map.

**Export** to PNG (twice the screen resolution), to SVG (the same cards and
cables in plain colours: it opens in any drawing program), to a **draw.io**
diagram — zones, devices with name and address, the Internet cloud, cables
with ports and speed — to keep editing in diagrams.net, to **JSON** (devices,
cables, zones and VLANs of the map) and to two CSV files, the device inventory
and the cable list, that Excel opens as they are.

**Per ticket…** exports the same formats, or a text to paste, from a cleaned
copy: aliases for names (`Router 1`), addresses (`10.99.x.y`, same subnets),
MACs and Wi-Fi networks; no people, owners, serials, locations, access names
or public addresses; notes and zone names only if you tick them. A preview
shows what changes first, and the map is left as it is.

**Not done**: SNMP and the APIs towards addresses outside the local networks,
and writing anything to the devices — DuckNote only reads them. SNMP, the APIs
and the exploration add and complete; they never move, replace or delete what
you drew.

Bubbles, people, warnings and the SNMP topology are ideas from
[Omini](https://github.com/riccardoalv/omini), written anew for DuckNote.

The logos of the VPN services, of the systems and platforms and of the device
makers come from [Simple Icons](https://simpleicons.org) (CC0) and, for
NetBird, from its repository (BSD-3-Clause); makers without a logo there are
written as their name. The trademarks belong to their owners and are used only
to tell services and devices apart. See
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

---

## Calendar — Calendario

**The day of the network: appointments, things to do, deadlines.** The
certificate of the website expires on 14 April, the UPS needs a technician on
Thursday, the backup of the NAS is checked every Monday. **Calendario** keeps
them in the note, next to the sheets and the map, and reminds you while
DuckNote is open.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/calendar-dark.png">
  <img src="assets/readme/calendar-light.png" alt="The Calendario page: the month with its items, today selected; on the right the items of the day, what is late and the next fourteen days, with their links to hosts and devices" width="900">
</picture>

*The month, and on the right the day, what is late and what is coming.*

</div>

| Where | What is there |
|---|---|
| top bar | previous and next month, **Oggi** (today), the search, **Certificati** (certificates), show or hide the day panel, **Nuovo** (new) |
| the month | six weeks from Monday; each day with its items, timed ones with their hour, and `+N` for the rest. A click chooses the day, a double click adds an item to it, an item that does not repeat is dragged to another day |
| right | the chosen day; **In ritardo** (late: things to do and deadlines not done, up to 30 days back); the next 14 days. Click either section heading to fold the list and keep the count. A tick marks a thing to do as done |
| an item | a click opens its card, to read: when, how often, reminders, what it is linked to, notes. The pencil (or `E`) edits it; **Annulla** and **Salva** come back to the card. **Elimina** in the card always asks first |

**Four kinds of item**: **Appuntamento** (an appointment, with its hour),
**Da fare** (a thing to do), **Scadenza** (a deadline) and **Appunto** (a note
for the day). Each can:

- **repeat** every day, week, two weeks, month, three or six months, year —
  until a date if you want; the 31st falls on the last day of shorter months
  and comes back to the 31st after them. Deleting always asks: an item that
  repeats asks whether to remove only that time or all of them, and the notice
  at the bottom can still undo it;
- **remind** at the moment, minutes, hours, days or weeks before; items of the
  whole day remind at 9:00;
- **link to a host or to a device of the map**: the item shows its state (green
  up, red down), and a click opens it in **Rete** or on the map. **Aggiungi un
  promemoria** in the right-click menu of **Rete**, and **Promemoria** in the
  card of a device, start an item already linked.

**Interventions, one sheet each.** **Apri intervento** — in the card of a
device on the map (group **Interventi**), in the right-click menu of a host in
**Rete**, in the card of a calendar item — writes a sheet in the book
**Interventi** from a template: date, device or host, **Motivo**,
**Procedura**, **Esito**, **Prossimo controllo**. The calendar keeps a to-do
for it (or the item it started from), linked to the device and to the sheet by
id: renaming the device, renaming or moving the sheet, or putting it back from
the trash keeps them together. A strip over the sheet goes to the device and
to the item, and **Concludi** marks the item done; the card of a device lists
its interventions.

**Reminders while DuckNote is open.** When one comes due, a card stays in the
corner until you answer it: a click opens the item in the calendar, **×**
closes the card, and its right-click menu has **Fatto** (done) and **Rimanda**
(in 10 minutes, in an hour, tomorrow at 9). If DuckNote is
behind other windows, its icon bounces in the Dock on the Mac, and its button
flashes in the taskbar on Windows. No permission to grant and no system
notification: when DuckNote is closed, nothing rings — when the note opens, a
summary says what is on today, what is late and which certificates are about
to expire, and the badge of **Calendario** counts today and late items.

**The summary, when you want it.** A click on the notification of the day (or
**Riepilogo** in the palette, Ctrl+P) opens what needs attention: late items,
today, renewals, open interventions and, outside **Solo appunti**, hosts that
are down, readings older than a day and hosts never checked — each with
**Apri**, **Crea intervento** and **Rimanda**. It starts no checks, and a row is
**Nuovo** only the first time.

**Certificate deadlines arrive by themselves.** Every scan that reads a TLS
certificate puts its expiry date in the calendar, one per host, with reminders
30 days, a week and a day before (**Certificati** changes them, or turns them
off). The card of a certificate shows subject and issuer; **Rinnovato** marks
it renewed, and the next scan moves the date anyway; **Ignora questo host**
leaves out a host you do not care about — the self-signed printer, say.
Certificates expired more than a month ago, or expiring more than three years
from now, are left out.

The calendar is saved inside the note, encrypted with it when the vault is on.

---

## Encryption

The first start asks how to keep the note, with two visible choices:
**Scrivi in chiaro** (plain file, no password) or **Proteggi con password**.
The second explains that a lost password cannot be recovered before the final
**Attiva cifratura**, then goes back to the sheet with the cursor where it was.
Later: **Impostazioni › Cassaforte** (vault), or the padlock menu. The
vault has three states, named the same everywhere: **In chiaro**, **Cifrata e
aperta** (encrypted on disk, key in memory), **Bloccata**.

- **The password never becomes the key**: Argon2id as in RFC 9106 (256 MiB, 3
  passes, 4 lanes, maintained BouncyCastle implementation, checked against the
  reference C code) then PBKDF2-HMAC-SHA512 (600,000 iterations) produce a key
  that only unwraps the random 256-bit key the data is encrypted with.
  Changing the password also changes that data key and moves the backup copy
  to the new password: the old password opens nothing DuckNote keeps.
- **Container format 3** carries the derivation in its header. Vaults written
  by 0.0.26 and earlier (format 2, a historical Argon2id variant that is kept
  only to read them) open as before and move to format 3 right after the
  unlock: first a verified copy `store.bin.v2`, then an atomic write, then the
  new file is reopened and compared; on any problem the old file comes back.
  `store.bin.v2` opens only with DuckNote 0.0.26 or earlier — rename it to
  `store.bin` to go back to one of them — and can be deleted from the vault
  page.
- **Content**: AES-256-CBC with HMAC-SHA256, encrypt-then-MAC, fresh IV per
  write, MAC verified before decrypting, padded to 4 KiB steps.
- **Everything in one container**, `store.bin`: a whole copy of the note, the
  maps, the previous note, the last scan, the hosts set aside, the key of the
  books and the reserved settings (last range, SNMP community, SNMPv3 user and
  passwords, the accesses with their API keys and passwords, DNS server),
  which leave `settings.json`. While it exists, nothing is written in the
  clear.
- **Books with encrypted names.** In the books folder every book is a folder
  and every sheet a `.dn` file with a random 16-character name; the real names
  and the order are in the encrypted index `.ducknote\libri.dn`. Each file is
  encrypted on its own like the container, with a random 256-bit key kept in
  it, and bound to its place: a file swapped with another one does not open.
  Turning encryption on writes and rereads the encrypted books before the
  plain files are overwritten and removed; a new password re-encrypts every
  file with a new key. What shows is how many folders and files there are and
  roughly how large.
- **Saving tells the truth**: the bar shows **Salvataggio…**, **Salvato alle
  11.39** or **Salvataggio non riuscito · Riprova**, which stays until a write
  succeeds and retries by itself. If the disk refuses the last edit when the
  vault locks, it goes into an encrypted recovery copy and comes back at the
  next unlock. A damaged container is never written over: the lock screen
  offers the backup copy and keeps the damaged file aside.
- **Locking**: the padlock, `Ctrl+L` (`⌘L` on the Mac), or 15 idle minutes
  (configurable). The key leaves memory, and the sheet and the map are wiped
  from the page.
- **Not covered**: the unlocked session (whoever uses the computer reads the
  note — hence the lock), what you copy to the clipboard, the files you export
  (CSV, SVG, PNG are cleartext copies outside the vault, and the save dialog
  says so), cleartext copies made before encryption was turned on (snapshots,
  synced folders), malware or a keylogger in your account, a replaced
  executable, your screen.

**If you lose the password, the note is gone.** There is no recovery key.

---

## Shortcuts

On the Mac, `⌘` takes the place of `Ctrl` and `⌥` of `Alt`. Three keys that macOS keeps for
itself have their own there: highlight `⇧⌘H`, quote `⌥⌘4`, clear formatting `⇧⌘Space`.

| Keys | Action |
|---|---|
| `Ctrl+P` | the palette: sheets, devices, maps, calendar, hosts and commands in one search |
| `Alt+←` (`⌘[` on the Mac) | back to where you were before the last jump from the palette |
| `F11` (Windows) | writing mode: no sidebar, the text in a column in the middle; again to come back |
| `F9` or `Ctrl+\` | hide the sidebar (the page takes the whole window) / show it again |
| `Ctrl+L` | lock now |
| `Ctrl+S` | save now (and retry after a failed write) |
| `Ctrl+N` | new sheet |
| `Ctrl+F`, `F3`, `Shift+F3`, `Esc` | find in the sheet, next, previous, close; in **Impostazioni** `Ctrl+F` finds a setting |
| `Ctrl+Shift+F` | search the sheets in the sidebar (it peeks out if it is hidden) |
| `Ctrl+Alt+0` / `1` / `2` / `3` | normal text, title H1, H2, H3 |
| `Ctrl+B`, `Ctrl+I`, `Ctrl+U`, `Ctrl+Shift+X` | bold, italic, underline, strikethrough |
| `Ctrl+Alt+H`, `Ctrl+E` | highlight, inline code |
| `Ctrl+Shift+8` / `7` / `9` | bullet list, numbered list, checklist |
| `Ctrl+Shift+Q`, `Ctrl+Alt+C`, `Ctrl+Shift+-` | quote, code block, separator |
| `Ctrl+Z`, `Ctrl+Y` or `Ctrl+Shift+Z` | undo, redo |
| `Ctrl+K` | link |
| `Ctrl+Space` | clear formatting |
| `Enter` / `Shift+Enter` | new clean line / new line keeping the formatting |
| `Alt+F10`, arrows, `Esc` | onto the formatting bar, along it, back to the text |
| `Ctrl+Shift+V` | paste as plain text |
| `Ctrl+wheel`, `Ctrl+plus`, `Ctrl+minus`, `Ctrl+0` | zoom the text |

On the map:

| Keys | Action |
|---|---|
| `E` | **Modifica mappa** (edit) and back to looking (**Fine**) |
| `V`, `C` | **Sposta** (move), **Collega** (connect) |
| `Z` | **Zona**: drag on the map to draw a zone (one at a time) |
| `Delete` or `Backspace` | delete what is selected (a device takes its cables with it) |
| arrows, `Shift`+arrows | move the selection by 1 or 16 pixels |
| `Ctrl+A`, `Ctrl+C`, `Ctrl+X`, `Ctrl+V`, `Ctrl+D` | select all, copy, cut, paste, duplicate |
| `Ctrl+Z`, `Ctrl+Shift+Z` (`Ctrl+Y` on Windows) | undo, redo |
| `Ctrl+F`, arrows, `Enter` | search the map: the matches with name, state and address, then go to one |
| `Esc` twice | close the matches, then back to the whole map |
| `Ctrl+plus`, `Ctrl+minus`, `Ctrl+0` | zoom in, zoom out, fit the map to the window |
| `F2` or `Enter` | rename the selected device |
| `Space`+drag, middle button | pan |
| `Esc` | back to **Sposta**, clear the search, deselect |

In the calendar:

| Keys | Action |
|---|---|
| arrows | the day before or after, the week before or after |
| `Page Up`, `Page Down` | previous month, next month |
| `T` | today |
| `N` | a new item on the chosen day |
| `E` or `Enter` | edit the item whose card is open |
| `Ctrl+Enter` | save the item being edited |
| `Ctrl+F` | search the calendar |
| `Esc` | close the card or the item being edited, clear the search |

---

## Where the data lives

In `%APPDATA%\duck\DuckNote` on Windows and
`~/Library/Application Support/duck/DuckNote` on the Mac, or in the folder named
by `DUCKNOTE_HOME` — useful for keeping everything on a USB stick next to the
executable.

**Workspaces.** Every other space (**Spazi di lavoro…** in the palette) has the
same files in its own folder next to that one, in `duck\DuckNote Spazi\<name>`,
and its books in `Documenti\DuckNote <name>`; `duck\DuckNote Spazi\spazi.json`
says which spaces exist and which is open. Erasing the data of one space does
not touch the others. With `DUCKNOTE_HOME` there are no spaces.

| File | Contents |
|---|---|
| `note.xaml` | a whole copy of the note, when encryption is off, written every 15 minutes, at lock and at close: a zip with one entry per sheet, the books, their order and names, the framed drawings, images and charts, the maps (`mappa.json`), the scan groups (`gruppi.json`) and the calendar (`calendario.json`). Older versions of DuckNote open it, and if the books folder is missing it is rebuilt from it |
| `note.xaml.bak` | the previous version, refreshed at most every 15 minutes |
| `settings.json` | the settings |
| `lastscan.json` | the last scan, so states are found again on reopening |
| `store.bin`, `store.bin.bak` | with encryption on: everything above except the harmless settings |
| `store.bin.v2` | after the move to format 3: the vault as it was, readable by 0.0.26 and earlier |
| `store.bin.recupero` | only after a failed write at lock time: the last edit, encrypted; it goes away at the next unlock |

**The books** are in a folder of their own: `Documenti\DuckNote` on Windows,
`~/Documents/DuckNote` on the Mac (macOS asks once for the Documents folder;
without it the note is saved whole, as above), or `Libri` inside
`DUCKNOTE_HOME`.

| Path | Contents |
|---|---|
| `<Libro>\<Foglio>.xaml` | one folder per book, one file per sheet, named like them (made safe for the file system; a second sheet with the same name gets ` (2)`) |
| `<Libro>\riquadri\` | the framed drawings, images and charts of the sheets of that book |
| `.ducknote\libri.json` | the real names, the order and the ids of books and sheets; next to it `mappa.json`, `gruppi.json`, `calendario.json` (hidden on Windows) |
| with encryption on | folders and `.dn` files with random names, the encrypted index `.ducknote\libri.dn` |

On Windows the web engine of the map and of the calendar keeps its working files in
`%LOCALAPPDATA%\duck\DuckNote\WebView2`. It runs in private mode: nothing of the
note is written there. **Impostazioni › Sistema › Cancella tutto...** (delete
everything) removes it together with the data and the books (plain files are
overwritten first; the books folder goes only if nothing else is left in it).

Nothing leaves the computer. The only connections are towards the hosts you
scan, the devices of the map read via SNMP or through their API (local
addresses only) and, a few seconds after startup, one anonymous request to
GitHub to see whether a newer version exists — **Impostazioni ›
Aggiornamenti** turns it off. **Impostazioni › Sistema** also tells the
version, the system, the runtime, the web engine, what the note holds and how
much the data folder takes; **Copia** copies it, without paths or names, for a
bug report. The map and the calendar load nothing from the network. Notes,
containers and settings written by earlier versions open as they were; versions
from 0.0.19 to 0.0.21 keep the groups and the calendar of a note without
showing them, versions before 0.0.19 do not know the map either and would leave
these parts out when they save.

---

## Building

Requires the .NET 10 SDK.

```powershell
dotnet build DuckNote.sln
dotnet test DuckNote.sln
```

The portable executable:

```powershell
dotnet publish src/DuckNote.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
```

The installer, with [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
ISCC.exe packaging\DuckNote.iss /DAppVersion=0.0.48 /DSourceExe=..\dist\DuckNote.exe
```

The Mac application, as `DuckNote.app` in a disk image (ad-hoc signed when
built on a Mac; elsewhere the same bundle comes out in a zip). The script sets
`AVALONIA_TELEMETRY_OPTOUT=1`, so Avalonia's build tools send no statistics;
set it yourself for other builds of `src/DuckNote.Desktop`:

```bash
packaging/macos/build-app.sh osx-arm64 0.0.48 dist    # or osx-x64
```

Two small web bundles are built into the applications and kept in the
repository, so building them needs no Node.js:

| Bundle | Source | Built into | What it is |
|---|---|---|---|
| the sheet editor (Mac) | `src/DuckNote.Desktop/Editor` | `Assets/editor` | ProseMirror, in the Mac's web view |
| the map and the calendar (Mac and Windows) | `src/DuckNote.Notes/Web` | `Web/dist` | SVG and plain JavaScript, no framework |

After changing one, `npm ci && node build.mjs` rebuilds it and `npm test`
tests it in Chromium with Playwright (mouse and keyboard as a person uses
them: 89 scenarios for the map, 25 for the calendar, 44 for the editor).

On Linux the solution builds and the tests run with
`-p:EnableWindowsTargeting=true`; the WPF window needs Windows, the Avalonia one
also runs on Linux (with WebKitGTK), which is how the screenshots here were
taken.

**Signing for macOS.** With these repository secrets the release workflow signs
the Mac app with a Developer ID certificate and the hardened runtime
([`DuckNote.entitlements`](packaging/macos/DuckNote.entitlements)), has Apple
notarize the app and the disk image and staples the ticket, so the app opens at
the first double click; without them it stays ad-hoc signed.

| Secret | What it is |
|---|---|
| `MACOS_CERTIFICATE` | the *Developer ID Application* certificate with its private key, exported as `.p12` and encoded in base64 |
| `MACOS_CERTIFICATE_PASSWORD` | the password of the `.p12` |
| `APPLE_ID` | the Apple Account of the developer membership |
| `APPLE_TEAM_ID` | the ten-character team ID |
| `APPLE_APP_PASSWORD` | an app-specific password for that account, from account.apple.com |

Releases are built by GitHub Actions: when a push to `main` carries a new
version in `Directory.Build.props`,
[`release.yml`](.github/workflows/release.yml) builds the Windows files on
Windows and the disk images on a Mac, and publishes them together with
`SHA256SUMS.txt` and the notes in `docs/release-notes/`.

---

## Project layout

```
src/DuckNote.Core    cryptography and the encrypted container
src/DuckNote.Scan    the scan engine, the wire protocols and how a device is
                     recognised (Resources/: the IEEE registry of card makers)
  Snmp/                what a switch or a router tells via SNMP v1/v2c/v3:
                       who it is, interfaces and counters, ports, LLDP and CDP,
                       MAC and ARP tables, VLANs; the catalogue of UniFi models;
                       the exploration from neighbour to neighbour
src/DuckNote.Notes   what the note knows without a window: addresses in text,
                     code colouring, charts, the note file, the sheet tree,
                     the host filter and CSV, settings, updates
  Maps/                the network map file
  Groups/              the scan groups and who belongs to them
  Calendar/            the calendar: items, repetitions, reminders,
                       certificate deadlines, the words of the alerts
  Web/                 the web pages shown by both applications: the map and
                       the calendar (src/, built into dist/)
src/DuckNote.Desktop the macOS application (Avalonia): the same pages, and the
                     sheet editor in a web view (Editor/, ProseMirror)
src/DuckNote.App     the Windows application (WPF), on the Duck design kit
  Theme/               design tokens, styles, theme manager
  Ui/                  shared controls: toasts, wizard, segmented, animations
  Pages/               the sheet, Rete, Mappa, Impostazioni, Cassaforte
  Editor/              the rich-text editor: looks, commands, painters, frames
  Scanning/            the scan session behind the Rete table and the map
  Views/               lock screen, dialogs
tests/               1034 tests, including the fixtures written by the
                     original PowerShell version
assets/              logo and icon, the README pictures, and the scripts that
                     draw the avatars and the sheet icon
packaging/           the Inno Setup script; macos/ builds the .app and the .dmg,
                     and draws their icon and the disk image window
docs/release-notes/  the text of each release
THIRD-PARTY-NOTICES.md  the notices of the works DuckNote uses
.github/workflows/   the workflow that builds and publishes the releases
```

`DuckNote.Core`, `DuckNote.Scan` and `DuckNote.Notes` do not reference WPF:
they run headless, which is what makes the tests possible and lets the Mac
application share them.

---

## A note on use

Network scanning belongs **on your own networks, or where you are authorised**:
SNMP probes and share enumeration are intrusive, and on someone else's network
they can be unlawful.

---

## License

MIT — see [LICENSE](LICENSE). The works DuckNote uses and their notices are in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
