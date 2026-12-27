# DuckNote Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [0.0.51] - 2026-12-27

**With DuckNote in English, the map no longer has Italian words left in it.**

### Fixed

- The health of a device on the **Map** says "processor, memory, 6 sensors … in range" when all is well, instead of "processore, memoria".
- The list of notices of the map says "1 yellow" instead of "1 giallo", and the bar at the bottom says "2 zones" instead of "2 zone".
- The **Memory** line of a device shows how much memory it has in English too: it was missing.
- The sections of a device card (**Network**, **Ports**, **Health**, **Notices** and the others) have their icon in English too, and **Read the device** and **Explore the network** are no longer cut.
- In **Suggestions**, the card of a neighbour starts with "Card:" and no longer repeats the name of the device.
- The cable list exported from the map (CSV) has the column "To" instead of "A", and an event written from a device is called "Work on …" instead of "Intervento su …".
- In **Network**, a device that hides its own address has "Local / randomised MAC" as its vendor, also in the scans already saved, and the card of a host says "Workgroup/Domain".
- The number of notices at the bottom of the map follows every reading of a device. Before, it waited for the next click.

## [0.0.50] - 2026-12-26

**DuckNote starts faster, no longer stutters on the monitoring card, and its window has the buttons of your system.**

### Changed

- On Windows the window has the buttons of Windows: minimise, maximise and close at the top right, with the close button red only under the mouse. When the window is maximised, the middle button restores it.
- On Linux the window uses the frame of the desktop (GNOME, KDE, Xfce and the others), with its own buttons, on its own side. On the Mac the red, yellow and green buttons of macOS stay as they are.
- Right after the start, DuckNote answers sooner: in our tests the window of the Mac app is ready in about a third of the time, and on Windows a little sooner than before.
- **Network**, **Map**, **Calendar** and **Settings** are still prepared in advance, one at a time, but only when the mouse and the keyboard have been still for a second.
- The movements that never stop (the dial and the light of the monitoring card, the halo of a host, the ducks of the Windows version) share one clock and take much less of the processor: at rest, on Windows, about a fifth of 0.0.49 in our tests. The ducks swim in turns, two at a time.
- The light and the ducks rest while another application is in front.
- While the monitor makes its round, the monitoring card keeps its words and its interval: the blue dial says that a check is running, and the interval can be changed at any time.
- The details of the monitoring card appear when the mouse rests on the dial, and no longer over its buttons.
- The programs are larger, because their code is now compiled in advance: `DuckNote.exe` goes from 74 to 99 MB.

### Fixed

- Opening the interval menu of the monitoring card, or moving the mouse over it, could stop the window for more than half a second on Windows and a quarter of a second on the Mac.
- On the Mac the interval menu popped up all at once; now it opens like the other menus.
- The background of a button appears and disappears softly under the mouse, on both systems.
- On Windows, moving through the items of a menu no longer redraws its shadow at every item.
- The SHA-256 of the running program was worked out at every start, even without opening **Settings**; now only when the settings are opened, without stopping the window.

## [0.0.49] - 2026-12-25

**DuckNote speaks English and Italian, the calendar gets a week view, and every page keeps its previous versions.**

### Changed

- DuckNote is now in English or Italian. It starts in English; **Settings** › **Appearance** › **DuckNote's language** switches to Italian and restarts it with one click. The choice is saved, and what you wrote stays as it is.
- The installers follow too: the disk window on the Mac is in English, and the Windows installer and the permission requests of macOS are in English or Italian, like the system.
- **Calendar** has two new kinds of event: **Holiday**, for time off, trips and closures, and **Birthday**, which comes back every year and shows the age when you write the year of birth.
- Holidays, appointments and notes can last several days or weeks. They are drawn as one band across the month; drag from the first day to the last to write one.
- **Calendar** has a **Week** view with the hours. Drag on an empty hour to write an event, drag an event to move it, drag its lower edge to change how long it lasts. `W` shows the week, `M` the month.
- Public holidays of seven countries appear in the calendar with a red number and their name. Choose the country in the options of the calendar; they are worked out on your computer.
- Export a page or a whole book to **PDF**, with selectable text, tables, coloured code, pictures, drawings and charts. A book gets a table of contents, bookmarks and page numbers.
- **Import from Markdown** reads `.md` files, a `.zip` or a folder, with pictures and links. It shows what it found and where it goes before writing anything.
- A large import shows how far it is and can be cancelled. The note does not change until you confirm the preview.
- **Previous versions…**, in the right-click menu of a page, shows how it was, with the lines that are gone in orange. DuckNote keeps one version every ten minutes while you write, for 30 days. Go back to one, drawings and charts included, or open it as a new page.
- **Undo** still works on a page after you open another one and come back.
- A books folder shared by two computers no longer lets the older copy win: what each computer wrote is merged, and a page is never removed by a computer that has not received it yet. A page changed on both keeps the other text among its previous versions; one written here and deleted there stays. A page changed while DuckNote is open is taken in.
- Notices about your pages stay until you close them, say what happened and take you to the right place with one button.
- The search of the sidebar and the palette look for words in the same way: in any order, without accents and with a typing slip. A result opens the page on the word it found.
- **Tab** goes to the next cell of a table and adds a row after the last one.
- **Settings** › **Writing** › **Enter continues the list or the code** makes Enter write the next item or line. It is off until you turn it on.
- `F2` renames the open page, or the chosen row of the sidebar; `Delete` on a row, or right after choosing a page there, asks and moves it to the **Trash**. The only page of a book can be moved or deleted too.
- **Pause network checks**, in the right-click menu of a page, leaves its addresses as plain text until you resume them.
- Large notes start much faster and stay smooth while you write: with 300 pages and 2,400 hosts, about three times faster on Windows and 40% faster on the Mac in our tests. A page is prepared only when you open it, and one you did not touch is saved exactly as it was.
- On a large map, updating the state of the hosts no longer works out every cable again.
- On the map, moving a device moves its cables to the nearest side by themselves. Cables on the same side swap places to follow the devices they reach, so they no longer cross.
- The monitoring card at the bottom left is redrawn: a dial with the seconds to the next check, a bar with the hosts up, down and waiting, and new buttons. A soft light keeps moving while the monitor is on. A click on the interval changes it.
- The window reopens as you left it: size, place, maximised or full screen. If its screen is gone, it opens where you can see it.
- DuckNote starts, and unlocks, on the page you were on. The range of **Network** comes back after unlocking too.
- The card of a host says how long it has been up or down, its last drops and when its network card changed.
- **Addresses of its network…**, with a right-click on a host, shows which addresses of a network are in use, silent, not written or free.
- Select several hosts to add them to the note as a table, copy their addresses, scan them again or set them aside together. The table has the type of each host and leaves out the empty columns.
- **Remember them**, in the **Search** group, keeps the hosts found by a scan for the next time too, with when they were last seen. Those you add to the note are always kept, with what the scan found.
- After a restart, the state of a host says **at the last check** until it is checked again.
- A host dropped on a device of the map can give it its address, instead of drawing a second device. Several new devices line up side by side.
- The map keeps fitting the window when its size changes, and moves aside when the card of a device opens over it.
- A deleted calendar event stays in the **Trash** of the calendar for 30 days, and `Ctrl+Z` undoes any change there.
- **Import an .ics file…** brings in the events of another calendar, with their time zones and repetitions, after telling you what it found and what stays out.
- A new note opens on a welcome page to try things on, and asks one question at a time. On a computer in Italian it offers to switch language.
- In **Network**, moving between **All**, **Note**, **Map** and the groups slides the table towards the chosen group.

### Fixed

- Text pasted from a terminal, with invisible control characters, no longer makes the page unreadable at the next start.
- A page whose file is damaged, busy or not downloaded yet no longer leaves the note in silence: the file is left untouched and DuckNote shows the last copy.
- Deleting a book with many photos no longer stops every later save.
- On the Mac, a new page opened right after typing no longer loses the last sentence.
- If DuckNote closes without managing to save, the next start offers the copy it kept, in the space it belongs to.
- When the note locks, every window open over it closes too. Moving the mouse or typing in one of them counts as activity.
- On Windows, a page you only opened is no longer written again when you change something else.
- A wrong password says so and tells when Caps Lock is on. The eye in the field shows what you typed, also when you choose or change the password.
- `store.bin` has its real date, so backup programs that look at dates no longer skip it.
- Drawings in a page can no longer run code, and the answers of a device during a scan can no longer send DuckNote to another address or fill its memory. One malformed answer no longer wipes the details of its host.
- Where the system has no key store, the key that protects the saved logins is always written whole.
- Two pages can swap names safely, and an import with files that differ only in capitals works.
- In a PDF, Arabic and Hebrew read from the right, and DuckNote says which signs the fonts of this computer do not have.
- In a small window, the buttons of the calendar and of the map are no longer cut.
- In **Network**, the search, the range and the buttons are aligned on the same rows, and **All**, **Up**, **Down** and **To check** keep their size whatever the numbers.
- The first time you open **Map**, **Calendar** or **Pages** after starting DuckNote, the page no longer flashes.
- **Recent** and **Favourites** open and close smoothly, without a jump.
- On Windows, the submenus of the right-click menus open again: **Move to book**, **Trash**, the groups and the hosts set aside.
- On Windows, a chart in a page no longer gives an error, and the name and language of a code block are kept after a restart.
- Code, highlights and colours written on Windows look right on the Mac and in every export, also in pages written before. Exports include drawings made with older versions.
- On the Mac, an unexpected error no longer closes DuckNote: the note is saved and a message says what happened. Enter confirms the dialogs that delete nothing.
- On the Mac, the numbers of a list are level with their text and 10 and above no longer touch it. Blank pages show their hint also when they have a title.
- The word count is the same on Windows and on the Mac.
- In a narrow window, right-clicking a host opens its menu instead of its card.
- The keyboard focus is an orange ring everywhere, without dotted boxes or rings over the text.
- On Windows, the message before deleting a page says what really happens: it goes to **Trash** for 30 days.
- The first page of a new note is called **Welcome to DuckNote**, no longer **Untitled**.

## [0.0.48] - 2026-12-25

**A lighter menu, a sidebar like Notes and settings that are easier to find.**

### Changed

- **Fogli**, **Rete**, **Mappa** and **Calendario** leave the top bar and become four compact buttons at the top of the sidebar. With the sidebar closed they move next to the logo, as icons. The DuckNote name and logo are back.
- A running scan shows its progress only under **Rete** in the menu, no longer on the page of the hosts.
- The sidebar is redrawn like Notes: **Preferiti** and **Recenti** are cards with the name of the book, every sheet shows its first line, and each book keeps its own colour for its sheets.
- **Impostazioni** is redone. A list on the left, in three groups, opens one section at a time in a single column. **Monitoraggio** and **Aggiornamenti** have their own section, and settings that depend on a switch dim when it is off.
- Search the settings with **Cerca** or `Ctrl+F` (`⌘F` on the Mac): the result opens its section and points at the row.
- Code blocks open and close smoothly: the bar stays still and the code slides out from under it, with the lines below following. A second click halfway turns back.
- Selecting a device opens its card with a clearer movement, in **Rete** and on the map. The card slides in from the right, then name, commands and groups take their place one after another. On the map it grows or shrinks to the next device instead of jumping.
- In the card of a host the circle of the state never stops: a halo in green, red or orange widens and fades. On the map the dot next to the device type does the same.
- Animations where they were missing: menus, warnings, the fields of SNMP v3, a group of hosts, the find and replace row, the cards of the sidebar. With *Reduce motion* on, everything stays still.

### Fixed

- Opening or closing a book or a sheet no longer ends with a half-second jerk. The list is updated in place instead of being rebuilt, and settings are saved in the background; on the Mac the Keychain is asked once, not once per password.
- On the Mac, long names in the table of the hosts end with an ellipsis instead of being cut, and the map icon next to an address is always whole.

## [0.0.47] - 2026-12-25

**Faster access to sheets, network, map and calendar.**

### Changed

- **Fogli**, **Rete**, **Mappa** and **Calendario** are now tabs at the top. They stay visible with the sidebar closed. The sheet formatting bar sits below them only when needed.
- The sidebar starts with the books and sheets instead of a profile picture, user name and computer name. Use the padlock for vault options and **Esci**, and the magnifier for **Vai a**.
- Use Left, Right, Home and End to change tabs or a segmented selection. Map and calendar menus support keyboard navigation and return focus on Escape.
- Notification cards show the source, time and a separate **Azioni** button when there are choices. Timed messages pause while hovered or focused. Map and calendar messages have a close button.

### Fixed

- In smaller windows, network controls and filters use separate rows when necessary. Settings stack vertically so the last option stays reachable.
- The initial work mode notification no longer covers the vault choice. The sidebar no longer repeats the same monitoring state next to the manual controls.

## [0.0.46] - 2026-12-22

**More room for the map and calendar in smaller windows.**

### Changed

- Map controls make room for a long map name and wrap on narrow screens. **VLAN**, **Adatta** and **Fine** remain usable. The active map stays in view when several maps share a note.
- Calendar cells adapt to their actual width, keeping the title when possible and using markers in the smallest cells. The day panel still shows full details. On narrow screens the panel moves below the month; short windows can scroll through all six weeks.
- Hide the day panel for a wider month, or collapse **In ritardo** and **Prossimi 14 giorni** separately. Search results and entry details open when needed. The panel stays visible while you edit.
- Collapse **Apparati** or **Dalla rete** in the map library. Device names fit, Enter adds a device, and a filter stays accessible even if the group shrinks. Esc closes the overlay in narrow windows.
- Calendar buttons now respond to a press like those on the map. A keyboard focus ring distinguishes the active control from a selected day.

### Fixed

- **Oggi** switches to the correct month even when today's date is already visible in a neighbouring month. Enter and Space open calendar entries, including in read-only mode.
- Switching pages repeatedly no longer accumulates event listeners or lets the end of one animation interrupt another. The calendar keeps the same opening rhythm without measuring every cell separately.
- The editor's find bar fits narrower pages and can be reopened while closing. Reduced motion also applies to the find bar, empty page, button presses, map meters and exploration indicator.

## [0.0.45] - 2026-12-21

**DuckNote becomes a working notebook: a trash for sheets and books, a diary
of interventions tied to devices and calendar items, lines that become to-dos,
links between sheets, one search for everything (Ctrl+P), an optional summary
of what needs attention, workspaces per customer, three ways of working (only
notes, manual checks, monitoring), a book in Markdown, a map copy safe for a
ticket and the calendar in iCalendar; sheets move between books, devices that
change state and new cables show it, and several quiet ways of losing work are
closed.**

### Added

- **Drag a sheet to move it.** Pressed on its row and dragged up or down, a
  sheet lifts off the list, its titles faded below it, and an orange line shows
  where it will go: above the sheet under the pointer when the pointer is on
  the upper half of its row, below it (after its titles) otherwise, or at the
  top of a book when dropped on the row of the book. Released, it takes that
  place, also in another book, which opens to show it arriving, and the bottom
  line says where it ended (`Foglio "NAS" spostato: ora è il 1° di 3 in
  "Rete".`). **Esc**, or letting go where it was, leaves it alone; the only
  sheet of a book stays (to remove it, remove the book); while searching,
  sheets are not dragged, since the list shows only what is found. On disk the
  order goes into the index of the books, and a sheet moved to another book
  takes its file to that folder.
- **The calendar goes to other calendars.** **Esporta**, next to
  **Certificati**, writes the calendar to an iCalendar file (`.ics`) that
  Outlook, Apple Calendar or Google Calendar can open. Private by default: the
  file holds dates, hours, repeats and reminders, and each item is named only by
  its kind (**Appuntamento**, **Da fare**, **Scadenza**, **Appunto**), with no
  titles, notes, devices or addresses; **Con titoli e appunti** adds them.
  Hours stay as written, also across the change of summer time, and an item on
  the 31st falls on the last day of shorter months, as in DuckNote.
- **A trash for sheets and books.** A sheet or a book removed from the note
  goes to a trash inside the note — encrypted with it when encryption is on —
  with its text and its frames, for 30 days. A notification says so, and a click
  on it puts it back; later, a right-click on a sheet or a book opens
  **Cestino**, where each item says what it was, from which book and when, and
  can be put back (**Rimetti nella nota**) or removed for good (**Elimina per
  sempre…**), and **Svuota il cestino…** empties it. What comes back is a copy,
  in its book if it is still there or in a new one with its name, and opens at
  once; nothing else in the note changes. A sheet comes back with its own id
  when no other sheet has taken it, so what points to it by id (the calendar
  item of an intervention) finds it again. The trash fills by itself at every
  save, whatever removed the sheet, and keeps up to about 48 MB, dropping the
  oldest first.
- **Choose how much DuckNote does by itself.** **Impostazioni** › **Scansione**
  › **Come lavori** has three ways of working. **Solo appunti** is for writing:
  nothing goes out by itself towards the addresses of the note, and the
  monitoring card leaves the sidebar. **Controlli manuali** checks hosts only
  when asked — the button of the monitoring card, **Rete**, the map — and the
  card says so. **Monitoraggio** is DuckNote as before: the hosts of the note
  are checked at intervals, an address just written at once, and the map reads
  its devices again by itself. A new installation starts with **Controlli
  manuali** and asks at the first start, with a notification that stays until
  a choice is made (right-click for the three ways, a click for the settings);
  an existing installation keeps **Monitoraggio**. Outside it the sidebar shows
  the way of working next to the count of the sheets, and turning on the
  monitoring of a group switches to **Monitoraggio**.
- **A diary of interventions.** **Apri intervento** — in the card of a device
  on the map (the new **Interventi** group), in the right-click menu of a host
  in **Rete**, and in the card of a calendar item — writes a sheet from a
  template in the book **Interventi**, made the first time: the date, the
  device or host, then **Motivo**, **Procedura** (with a check box), **Esito**
  and **Prossimo controllo**; from a calendar item the reason is already its
  title and notes. When it does not start from an item, a to-do of today joins
  it in the calendar. The item holds the device and the sheet by id, so
  renaming the device, renaming or moving the sheet, or putting it back from
  the trash keeps them together. Over the sheet a strip shows the device (a
  click shows it on the map, or in **Rete**) and the calendar item (a click
  opens it), and **Concludi** marks the item as done; the card of a device
  lists its interventions, the latest first, and the card of an item opens its
  sheet.
- **A line becomes a to-do of the calendar.** Right-click on a line of a
  sheet, **Crea attività da questa riga** › **Oggi**, **Domani** or **Fra una
  settimana**: a to-do with the text of the line goes into the calendar, and
  the line becomes its link — Ctrl+click (⌘+click on the Mac) opens the item,
  and **Dal foglio** in the card of the item opens the sheet with the cursor on
  the line, also after the sheet has been renamed or moved to another book. If
  the line is removed, the to-do stays: under the title the sheet says that a
  to-do has lost its line, and **Ricollega a un'attività** on another line ties
  them again.
- **Sheets that point to sheets.** **Collega a un foglio** in the right-click
  menu turns the selection (or, without one, the name of the sheet) into a link
  to another sheet, by id: renamed or moved, it still opens with Ctrl+click
  (⌘+click). Under the title, **Citato da** lists the sheets that point to the
  open one, a click opens them, and a link to a sheet or a to-do that is no
  longer there is counted as a broken reference.
- **A book in Markdown.** Right-click on a book or a sheet, **Esporta «…» in
  Markdown…**: a `.zip` with a folder for the book, a `.md` file per sheet and
  a `README.md` with the index. Titles, lists, check boxes, quotes, tables,
  code blocks with their language and name, bold, italic, struck and inline
  code keep their form; images go into `allegati/` as they are, drawings as
  SVG, charts become the table of their values; a link to another sheet of the
  same book points to its file. What has no Markdown form — text colours,
  links to other books or to the calendar, frames that only DuckNote reads —
  stays as text and is listed under **Conversioni da controllare** in the
  README, and the notification says how many there are. Only that book leaves
  the note: no other book, no settings, no credentials; with the vault on, the
  file is a plain copy and DuckNote says so before saving.
- **A copy of the map for a ticket.** **Esporta** › **Per ticket…** on the map
  makes a copy to send to a vendor or to support. Device names become aliases
  (`Router 1`, `Switch 2`), addresses move to `10.99.x.y` keeping which ones
  share a subnet, host names to `host-N.example.invalid`, MACs to documentation
  addresses, Wi-Fi networks to `Wi-Fi 1`; people, owners, serial numbers,
  locations, access names, public addresses and readings never leave, and
  notes and the names of zones and VLANs only with **Includi note e nomi di
  zone e VLAN**. A preview says what changes, with a few aliases as examples,
  before choosing PNG, SVG, the two CSV files, JSON or **Copia come testo**
  (devices and links, one per line, ready to paste). The copy is rebuilt from
  a list of the fields it may carry, so a field added later stays out until it
  is allowed; the map itself does not change.
- **One search for everything: Ctrl+P (⌘P).** A palette opens over the
  window and finds, as you type, sheets (also by what they say inside, with the
  words around the match), devices and maps, calendar items and certificate
  deadlines, hosts of **Rete**, and commands (**Nuovo foglio**, **Vai alla
  mappa**, **Blocca la nota**…), grouped and best first, without minding
  capitals or accents. Arrows and **Enter** go to the place: the sheet opens
  with its find bar on the words, the device shows on its map, the item opens
  on its day. **Alt+←** (⌘[ on the Mac) goes back to where you were. The index
  is made in memory when the palette opens and dropped when it closes; with the
  note locked the palette does not open, and locking closes it.
- **A summary of what needs attention, when you want it.** A click on the
  notification of the day, or **Riepilogo** in the palette, opens a window —
  not another page — with what is late, what is on today, certificates to
  renew in the next 30 days, interventions still open, and, outside **Solo
  appunti**, the hosts that are down, those last seen more than a day ago (an
  old reading, said as such) and how many were never checked (an unknown
  state, not a down one). Each row has **Apri**, **Crea intervento** where it
  makes sense, and **Rimanda** (until tomorrow). A row is marked **Nuovo** the
  first time only; a host that goes down again after answering is new again.
  It reads only what DuckNote already knows — it starts no checks — and what it
  has shown is remembered as fingerprints, not as host names or titles.
- **Workspaces, one per customer or site.** **Spazi di lavoro…** in the palette
  (or a click on the name of the space under the logo) lists the spaces, says
  which one is open, and has **Passa** and **Crea e passa**. Each space has its
  own note, vault, settings, accesses, calendar, last scan and books folder
  (`Documenti\DuckNote <name>`), so two networks with the same addresses and
  names never mix. Switching saves and reopens DuckNote in the other space:
  nothing of the previous one stays in memory — no suggestions, notifications
  or indexes. The name of the space is in the title of the window and under
  the logo; the main space is the folder of always. No cloud, no sync; with
  `DUCKNOTE_HOME` there is one folder and spaces do not apply.
- **Favourite and recent sheets at the top of the sidebar.** Right-click on a
  sheet, **Aggiungi ai preferiti**: it stays under **Preferiti**, above the
  books, one click away; under **Recenti** come the last sheets opened (not the
  open one, not the favourites). Both follow the sheet by id, so renaming or
  moving it keeps it there; a removed sheet leaves the list. Each workspace
  has its own, and while searching the sheets they step aside.
- **Writing mode.** **Modalità scrittura** in the palette (or **F11** on
  Windows, **Vista** › **Modalità scrittura** on the Mac) hides the sidebar and
  sets the text in a comfortable column in the middle of the window, without
  the margin line; the same command brings everything back as it was, sidebar
  included.
- **The duck has its moments.** When the last thing of today (or the last late
  one) is ticked, the duck of the logo hops and the bottom line says that all
  is done; on Christmas and New Year it hops once at opening with a greeting.
  Never with reduced motion.

### Changed

- **A device that changes state says so.** When a device of the map goes from
  up to down, or comes back, a ring in the new colour (red or green) widens
  and fades around its card twice; the first check of a device, opening a map
  or switching to another one do not light it.
- **A new cable draws itself.** A cable made on the open map — by hand, with
  **Collega a…**, by the automatic wiring or by pasting — traces itself from
  one end to the other in less than half a second, and its labels come in
  after it; a map that opens keeps its wave and draws nothing.
- **Ticking a check box feels like it.** On the Mac the box pops and the line
  fades to grey; on Windows a green ring widens and fades over the box. Only
  for the box just ticked, never on opening a sheet, and the document is not
  touched by the effect.

All of them stay still with **Riduci il movimento** (or the system setting).

- **The search of the sidebar is smaller and slides open.** The search box is
  26 pixels high instead of 30, with less space around it. It opens sliding
  down under the row of the books and closes sliding up, so the list below
  moves instead of jumping, and while you type the books and sheets found come
  in with a short wave.
- **Icons on frames and code blocks.** On the Mac the bar of a drawing has a
  pencil for **Disegna** and a check mark for **Fatto**, and a chart a pencil
  for **Modifica**. On both systems the bar of a code block has icons for
  **Copia** (a check mark for a moment once copied) and **Elimina**; on the Mac
  the arrow that folds a block turns instead of changing, and the find bar of
  the sheet uses the same icons. Every icon keeps its name in the tooltip and
  for screen readers.
- **Lists move all the way down.** The cascade of the hosts in **Rete** reached
  only the first 14 rows on the Mac and the first 16 on Windows, and the others
  were simply there. Now every row on screen comes in, the last ones too, and
  with many rows the step shortens, so the wave still ends within half a
  second. On the Mac books and sheets open and close like a curtain — the rows
  below come in one after another, or withdraw while the list closes up — as on
  Windows. A book or a sheet that was moved, and a group of **Rete** that is
  opened, come in row after row, and on the Mac the picture of a section of
  **Impostazioni** gives a small jump, as on Windows.
- **The calendar arrives in about 220 ms.** The days rose in a wave that took
  594 ms before the last one was in place; now the wave is shorter and the
  whole month, with the column of the day, settles in about 220 ms.
- **The calendar reads well with a screen reader.** The days of the month are
  grouped in weeks, as a real grid, and an item of the day has two separate
  controls — its title opens it, its box ticks it — each reached with **Tab**
  and used with **Enter** or **Space**. The editor of the sheet on the Mac says
  it is a text box.
- **A UPS shows both its runtime and its load.** When **Autonomia 42 min ·
  Carico 23%** does not fit on the card, it becomes **42 min · Carico 23%**,
  then **42′ · Carico 23%**, instead of dropping the load. In the panel of a
  VLAN the actions wrap on a narrow window, so **Elimina** stays inside it.
- **The web pages build the same everywhere.** The packages of the editor, the
  map and the calendar are pinned to exact versions, and Playwright, which runs
  their tests, is declared with them.
- **Passwords and keys of the accesses are sealed on disk.** Without
  encryption, the SNMP passwords and communities and the API keys of
  **Impostazioni** › **Accessi** were written in clear in `settings.json`. Now
  they are sealed for the user of the computer — DPAPI on Windows, a key in the
  Keychain on the Mac (the secrets are encrypted with AES-GCM), a key readable
  only by the user on Linux — and opened again at start. A file of an older
  version is sealed at the first save. A secret sealed on another computer does
  not open here: it stays written as it was, and a notification says to write it
  again in **Accessi**.
- **The version shows its commit.** **Impostazioni** › **Sistema** shows the
  version with the commit it was built from (`0.0.45 (commit 1a2b3c4)`), so it
  is clear which build is in use.
- **Releases are built and published more safely.** Every job of the release
  workflow only reads the repository; a release is written by a job of its own,
  which builds nothing and runs only after every build and every test passed —
  the three .NET suites and the scenarios of the map, the calendar and the
  editor in Chromium. The GitHub Actions used are pinned to the commit of a
  verified tag, and an ordinary push never touches a version already
  published.
- **Undo in big maps costs less.** Every change photographed the whole map
  before knowing whether it joined the step before, so a name typed letter by
  letter, or a device moved with the arrows, copied a big map once per key. Now
  the map is photographed only for a new step, and the history keeps at most
  about 24 million characters of photos: a small map still has its 100 steps, a
  map of thousands of devices fewer, and the last step is always there.
- **The tests do not fail on a slow machine.** Waits of fixed length became
  waits with a deadline, and a scenario that cleared the messages of the page
  just after loading it no longer loses the readings the map asks by itself.
- **An update must come from the same publisher.** Besides the SHA-256
  published with the release and an intact signature, a new version takes the
  place of DuckNote only if it comes from whoever signed the one in use: on the
  Mac the same Team ID of a Developer ID signature and always the same bundle
  identifier, on Windows the same Authenticode certificate. Today's builds are
  not signed with a certificate, so for them the identifier and the published
  SHA-256 still decide; the day they are, an update without the signature, or
  signed by someone else, is refused and the version in use stays.

### Fixed

- **A click on a frame no longer paints the browser's selection.** On the Mac a
  click on a drawing, an image or a chart chose it with its orange edge, but
  the selection of the page also coloured the words on its bar and two bands
  above and below it — the dark theme's selection colour won over the rules
  meant to hide it, and WebKit ignored the unprefixed `user-select` of the
  editor. Now the chosen frame shows only its edge, in both themes. On Windows
  a click on a frame stays with the frame, instead of starting a text
  selection that covered it.
- **A done reminder does not come back.** A reminder stays on screen until it
  is opened or closed; once its item is done — in the calendar, from another
  notification — or removed, it now goes away by itself. The summary of the
  calendar that greets the opening of the note is said once a day: after
  unlocking, or after doing one of its items, it comes back only with
  something it had not said yet.
- **A map with only VLANs or people is kept.** A note with a single map and no
  devices or zones counted as having no map, so a map with only its VLANs, its
  people, its cables or a name of its own was not written into the note, and
  that work was lost at the next start. Now a map counts as empty only when it
  has nothing at all and keeps the name the page gives it; **Dati della mappa
  (JSON)** also exports a map with only VLANs or people.
- **An item being edited in the calendar is not dropped in silence.** With
  changes not yet saved, opening another item, starting a new one (also from
  **Rete** or the map), opening one from a notification or pressing **Esc**
  outside the form replaced the form and lost what was written. Now DuckNote
  asks first: **Annulla** (where the keyboard lands) keeps the item as it is,
  **Scarta** lets it go. Without changes nothing is asked; an item being edited
  that is deleted elsewhere closes with a line that says so.
- **A snoozed reminder survives locking.** **Rimanda** brought a reminder back
  later only if the note stayed open: locked for inactivity and opened again,
  the snoozed reminders were forgotten. Now they wait — one whose time came
  while the note was locked rings as soon as it is opened again — and one whose
  item was done in the meantime does not come back. Only the random id of the
  item and the day are kept, so nothing readable stays in memory while locked.
- **A note too large to open again is not written.** DuckNote reads a note
  back only within limits — 64 MB for a sheet or a frame, 512 MB in all, 20 000
  parts — but it wrote it without checking them: a note grown beyond them, with
  a very large picture for example, was saved and then did not open, or lost
  that sheet or that frame at the next start. Now the whole copy and the folder
  of the books check the same limits before writing anything; past them the
  save fails and says what is too large, and the files on disk stay as they
  were.
- **A sheet only in the books folder is not lost at start.** When the whole
  copy of the note wins over the folder of the books at start — a copy written
  by an older version, or put back from a backup — the sheets that only the
  folder had left the note, and with encryption on their files were removed.
  Now they go to the trash, from where they can be put back.

## [0.0.44] - 2026-12-18

**Ctrl+Z goes back one step at a time through tables, formatting and drawings,
the cursor stays where it was after the app's toolbar and menus, folded books
stay folded after a restart, every book has a colour of its own, and on
Windows a maximised window stays above the taskbar.**

### Added

- **Undo and redo inside a drawing.** While a drawing is in use, **Ctrl+Z** and
  **Ctrl+Y** (**⌘Z** and **⇧⌘Z** on the Mac) take back and put back its
  strokes one at a time, **Svuota il disegno** included; the new **Annulla**
  and **Ripeti** buttons on its toolbar do the same, and turn grey when there
  is nothing left. When the strokes are over the keys stop there instead of
  undoing the text; a click in the text, or a key, takes them back to the
  sheet.
- **Folded books and pages stay folded.** A book or a page closed in the
  sidebar is still closed when DuckNote starts again, and after the note is
  locked and opened. Only the random ids of what is closed go into
  `settings.json`, never names or titles, and books and pages that no longer
  exist are forgotten.

### Changed

- **A colour for every book.** Every book has a tile of its own colour, and
  its pages and their titles take the same colour, so it shows at a glance
  which book a page belongs to. Up to nine books never share a colour, and a
  book keeps its colour when other books are added after it.
- **The drawing toolbar, redrawn.** **Evidenziatore**, **Gomma**,
  **Annulla**, **Ripeti** and **Svuota il disegno** have icons of one family,
  on Windows and on the Mac, set in groups with a thin line between them; the
  tool in use is lit in orange, the chosen colour has a ring, and the
  thickness button shows the size of the nib.
- **No orange dot on the open row.** The page, or the title, where the cursor
  is shows in the sidebar by its highlight alone.

### Fixed

- **Ctrl+Z takes back tables and formatting.** On Windows some changes
  DuckNote makes by itself — the colours following the theme, the sheet
  photographed for saving, a frame moved with its grip — were recorded as
  steps of their own, so **Ctrl+Z** could seem to do nothing, and going back
  past them could turn a drawing, an image or a chart into an empty frame. They
  are no longer recorded: **Ctrl+Z** goes back through what was written and
  done — a table, a bold word, a title — one step at a time, and **Ctrl+Y**
  forward again. On the Mac a table sent from **Rete** with **Tabella nella
  nota** reloaded the sheet: it went to the end, the history of **⌘Z** was
  emptied and the cursor jumped to the top. Now it goes in where the cursor
  is, as one step that **⌘Z** takes away.
- **The cursor stays where it was after the toolbar and the menus.** On the
  Mac, after a click on the app's toolbar or on one of its menus, the cursor
  sometimes ended at the top of the sheet: when the page gets the keyboard
  back, WebKit puts the cursor at the start of the editor, and the editor
  followed it. Now a cursor that lands at the start without a click or a key
  in the sheet goes back where it was; **⌘↑** or a click still take it to the
  top.
- **A maximised window stays above the taskbar on Windows.** Maximised, the
  window covered the taskbar, and the bottom of the interface — the last
  buttons, the bottom line — went under it. Now it fills the work area of the
  monitor it is on, wherever the taskbar is, also with more monitors; with a
  taskbar that hides itself a strip of 2 pixels stays free, so the taskbar can
  still come up. The border and the margin go away while maximised.

## [0.0.43] - 2026-12-15

**Books can be put in another order by dragging them in the sidebar, and a new
table goes where the cursor is — on Windows and on the Mac.**

### Added

- **Drag a book to move it.** Pressed on its row and dragged up or down, a book
  lifts off the list and follows the pointer, while its pages stay where they
  are, faded, and an orange line shows where it will go: above the book under
  the pointer when going up, below it when going down. Released, the book takes
  that place with all its pages and their titles, and the bottom line says
  where it ended (`Libro "Rete" spostato: ora è il 1° di 3.`). Near the top or
  the bottom of the list it scrolls by itself; **Esc**, or letting go over the
  book itself, leaves everything as it was. A click without dragging still
  opens or folds the book, and with only one book there is nothing to drag.
- **Only the order changes on disk.** The new order is written in the index of
  the books, `.ducknote\libri.json` (the encrypted `.ducknote\libri.dn` with
  encryption on): no folder or page file is renamed or moved. The order also
  goes into the whole copy of the note, so an older DuckNote shows the pages in
  the new order.

### Fixed

- **A new table goes where the cursor is.** On Windows **Inserisci** ▸
  **Tabella** put the table above the line of the cursor, on the Mac below the
  whole line. Now, on both: on an empty line the table takes its place, with
  the cursor at the start of a line it goes above the line, at the end below
  it, and in the middle of a line the line is split and the table goes between
  the two halves. A line that holds only a drawing, an image or a chart no
  longer counts as empty, so the frame is not replaced. The cursor lands in the
  first cell, as before, and the command works the same after the menu has
  taken the focus from the sheet.

## [0.0.42] - 2026-12-15

**The note becomes a shelf of books: every book is a folder in
`Documenti\DuckNote`, every page a `.xaml` file in it, with its H1 and H2
titles as the index in the sidebar — and with encryption on, the names of
folders and files are encrypted too.**

### Added

- **Books in the sidebar.** The sidebar section is now called **Libri**: every
  book on a tile of its own colour with a book on it, its pages under it, and
  under each page its H1 and H2 titles, as before. A click on a book opens or
  folds it. The book button next to the search (**Nuovo libro**) adds a book at
  the end, with its first page, named `Libro 2`, `Libro 3`… and ready to be
  renamed in place; **+** adds a page at the end of the book of the open sheet.
  A right-click on a book offers **Nuova pagina** (**Nuovo foglio** on the
  Mac), **Nuovo libro**, **Rinomina libro** and **Elimina libro…**; on a page,
  **Sposta nel libro** ▸ moves it to the end of another book. **Elimina
  libro…** asks first and says how many pages go with it. The last book of the
  note stays, and so does the only page of a book: to remove it, delete the
  book. The counter reads `2 libri · 5 fogli`; the search keeps the books with
  something found, and a book found by its name shows all its pages.
- **A book is a folder, a page is a file.** The books live in
  `Documenti\DuckNote` on Windows (the Documents folder, wherever it is
  redirected), in `~/Documents/DuckNote` on the Mac, and in `Libri` inside
  `DUCKNOTE_HOME` when that is set. One folder per book, named like the book;
  in it one `.xaml` per page, named like the page — the same XAML a sheet has
  always been written in — and the framed drawings, images and charts in
  `riquadri`. Names are made safe for the file system (no `\ / : * ? " < > |`,
  no reserved names such as `CON`, no trailing dots or spaces, at most 80
  characters) and a second page with the same name gets ` (2)`. The real names,
  the order and the ids are kept in `.ducknote\libri.json`, next to the maps,
  the scan groups and the calendar; on Windows the `.ducknote` folder is
  hidden. Only what changed is written, one file at a time and atomically:
  renaming a book renames its folder, renaming or moving a page moves its file.
- **The folder decides.** A `.xaml` copied by hand into the folder of a book
  becomes a page at the next start, a new folder with a `.xaml` in it becomes a
  book, and a page whose file was deleted is gone; the bottom line says how
  many came and went (`1 pagina nuova dalla cartella dei libri.`). Files
  DuckNote does not know — a PDF next to the pages, `desktop.ini`, `.DS_Store`
  — are left where they are. A file renamed in Explorer or Finder comes back as
  a new page with the new name.
- **Encrypted books, names included.** With encryption on, the books folder
  holds only random names of 16 characters, folders and `.dn` files: neither
  the books nor the pages can be told by their names. Their real names and
  their order are in an encrypted index, `.ducknote\libri.dn`. Every file is
  encrypted on its own — AES-256-CBC with HMAC-SHA256, padded — with a random
  256-bit key of the books that lives inside `store.bin`, and is bound to its
  place: a file swapped with another one, or brought from another folder, does
  not open. What still shows is how many folders and files there are and
  roughly how large.

### Changed

- **The note becomes its first book.** At the first start of 0.0.42 the note
  becomes one book, **Note**, with all its pages in their order, written and
  read back before anything else; the bottom line says where (`La nota ora è
  divisa in libri e pagine: un libro per cartella, una pagina per file, in …`).
  Nothing is deleted: the file of the note stays, as the whole copy below.
- **A whole copy, for safety and for older versions.** The whole note is still
  written in one file — `note.xaml` in the data folder, or inside `store.bin`
  with encryption on — every 15 minutes, when the vault locks and when DuckNote
  closes, and at every save while the books folder cannot be written (`La
  cartella dei libri (…) non si scrive: la nota si salva intera, come prima dei
  libri.`). An older DuckNote opens that copy and shows all the pages in one
  list; if it saves, the next start of 0.0.42 finds the copy newer than the
  books and brings the books in line with it. A books folder that is missing or
  does not read is rebuilt from the copy.
- **The vault moves the books too.** **Attiva cifratura** first writes the
  encrypted books next to the plain ones and reads them back, then creates the
  vault, then overwrites the plain files one by one before removing them; if
  the encrypted books cannot be written, encryption is not turned on and
  everything stays as it was. **Togli cifratura** writes the plain books first,
  then removes the encrypted ones. Changing the password re-encrypts every file
  with a new key, and a change interrupted halfway is finished at the next
  unlock. Locking takes the key of the books out of memory together with the
  vault's.
- **On the Mac, the Documents folder asks first.** macOS asks once whether
  DuckNote may use the Documents folder. Without permission the note goes on
  being saved whole in the data folder, as before the books, and the bottom
  line says so.
- **Cancella tutto** also removes the books: plain files are overwritten before
  being deleted, encrypted ones deleted; the `DuckNote` folder itself goes only
  if nothing else is left in it.

## [0.0.41] - 2026-12-15

**Code blocks get a bar of their own — the name of the script, the language of
the colours, a fold that leaves only the name, Copia in one click and Elimina,
open or folded — and Enter leaves a block while Shift+Enter stays in it; a
right-click on a table adds and removes rows and columns.**

### Added

- **A bar on every code block.** On Windows and on the Mac every block has a
  bar on top: the arrow that folds it, the **name of the script**, written in
  place (`Nome dello script` until it has one; one line, up to 120
  characters), the language of the colours, **Copia** and **Elimina**.
  **Copia** copies the whole code in one click, blank lines included, and says
  **Copiato** for a moment, while the bottom line says `Codice copiato:
  backup.sh (3 righe).` **Elimina** removes the block, open or folded, and
  Ctrl+Z (⌘Z on the Mac) puts it back as it was; a right-click on the block
  offers **Elimina il blocco di codice** as well.
- **Colours by the language chosen.** The menu of the bar starts with
  **Automatica**, which guesses the language from the text and says which
  (`Automatica · PowerShell`), then Bash, PowerShell, Batch (CMD), Python, C#,
  JavaScript, TypeScript, JSON, YAML, XML / HTML, SQL, CSS, INI / config,
  Dockerfile, Rust and Go, and **Testo** for no colours. Keywords, strings,
  numbers, comments, calls, variables, tags and attributes each take a colour
  of the theme, light or dark, and Windows and the Mac colour the same code
  the same way: the tests hold both to one list of examples. ` ``` ` and a
  space at the start of a line still opens a block; ` ```powershell ` and a
  space opens it already in PowerShell, and the usual short names (`ps1`,
  `sh`, `py`, `yml`, `cs`, `js`...) work too.
- **A folded block shows only its name.** The arrow folds the block down to
  its bar: the name — or the language, or `Codice` —, how many lines (`3
  righe`), **Copia** and **Elimina**; the arrow opens it again, with the
  cursor at the start of the code. The cursor never goes inside a folded
  block: the arrow keys step over it, Backspace on the line below or Delete on
  the line above opens it rather than hiding the line in the code or pulling
  the code out, and a search that finds a word inside opens it. The block
  stays folded in the file.
- **Right-click on a table: rows and columns.** For the cell under the mouse:
  **Aggiungi riga sopra**, **Aggiungi riga sotto**, **Aggiungi colonna a
  sinistra**, **Aggiungi colonna a destra**, **Togli riga**, **Togli
  colonna**, then **Elimina la tabella**. The header stays the first row —
  nothing goes above it and it is not removed — and the last column stays. The
  **Tabella** menu of the bar has the same six commands; after **Togli riga**
  or **Togli colonna** the cursor stays in the cell that took the place of its
  own.

### Changed

- **Enter leaves a code block, Shift+Enter stays in it.** **Enter**, anywhere
  in the code, leaves the block without splitting it and puts the cursor on a
  normal line below, with the default formatting; **Shift+Enter** adds a line
  to the block. Lines pasted into a block stay in that block, as plain code.
- **Copied blocks keep their name and language.** A block copied and pasted in
  DuckNote keeps its name, language and folded state; other programs get the
  code itself, folded or not.
- **Name, language and fold are saved in the sheet.** They travel in a link at
  the start of the block (`ducknote://codice/?l=powershell&n=…`), the only
  thing besides text that the XAML of a sheet keeps, so a note opens the same
  on Windows and on the Mac; a block with none of them is written exactly as
  before. An older DuckNote shows the name as the first line of the block,
  with the code untouched.

## [0.0.40] - 2026-12-14

**A device put on the map is cabled to its port by itself when a switch or an
access point sees it — MAC table, LLDP, CDP or MNDP — or when it says so
itself, and the speed of that cable follows the port at every reading; a
device silent in SNMP is read through the UniFi console that knows it, and a
failed reading says how it was asked.**

### Added

- **A new device cables itself.** When a device is put on the map — dragged
  from the library or from **Dalla rete**, added with **Aggiungi tutti**, or
  given its address or MAC afterwards — DuckNote looks at the readings of the
  switches, routers, firewalls and access points of the map. The LLDP, CDP or
  MNDP neighbour that is that device, or its MAC in the table of a free port,
  puts the cable there, with the port, its speed, the VLAN of the port and,
  over several ports, the aggregate; a client of an access point goes on its
  radio, in Wi-Fi. On a copper port an ordinary device must be alone, with its
  own virtual machines and containers at most: other MAC addresses there mean
  something in between (an unmanaged switch, an access point, an IP phone) or
  an uplink. A switch or an access point heads its port whatever is behind it,
  but not below a network device of the map of the same rank or higher. A port
  cabled to a switch of the map that is not read, and has no other network
  device below it, means the device is behind that switch (a phone or a laptop
  only behind an access point). Between candidates the one lower in the tree
  wins — an upstream switch sees everything through its uplink —, then the
  port with less than half the MAC addresses of the other. If no one sees it
  but the device is read itself, its own neighbour is used when it is the only
  network device of the map it sees and that port is still free. Nothing is
  guessed: when it is not clear, the proposals of the card and **Collega da
  SNMP** remain. A device no one sees yet waits up to an hour, and the reading
  that sees it brings the cable; switches read more than a minute before are
  read again, at most once a minute. The cables are one step that one
  **Annulla** takes back, and they do not come back; a line says what
  happened: `Collegato da solo: «NAS» alla porta Gi1/0/5 di «Switch» · 1G ·
  tabella MAC. Si annulla con Annulla`. In view mode new devices wait for
  **Modifica mappa**; Internet, virtual machines and containers are never
  cabled to a port.
- **The speed of an automatic cable follows the port.** A cable made from a
  reading keeps its speed up to date: every reading of one of its ends writes
  the speed the port negotiated, with no **Annulla** step and in view mode
  too, so a NAS that drops to 100 Mbit/s shows it on the map. Under
  **Velocità** the card of the cable says `La dice la porta letta e si
  aggiorna da sola; scelta qui, resta fissa.`: a speed chosen by hand stays as
  chosen. The checks of slow ports treat a followed speed as not written.
- **Devices silent in SNMP are read through the UniFi console.** A device in
  **Automatico** that does not answer in SNMP — a UniFi access point, a UNAS —
  is asked of the UniFi consoles DuckNote already reads: the API accesses with
  a console address, and those without one at the address of the map devices
  that use them. The key goes only where it already goes. The reading then
  says `Non risponde in SNMP: l'ha letto la console UniFi, con le porte e
  l'uplink che conosce lei.`; a UNAS behind the console is not asked with the
  console's key, only told how to be read. The whole fallback takes at most 45
  seconds.

### Changed

- **A failed reading says how it was asked.** Under the error, **Lettura**
  says with what the device was asked: `Chiesta a 10.0.0.5 con l'SNMP
  predefinito delle Impostazioni (v2c).`, `Chiesta a 10.0.0.5 in SNMP v3 con
  l'accesso «Switch casa».`, `Chiesta a 10.0.0.1 all'API UniFi con «UniFi
  casa».` — nothing when it was not asked at all, as for an address that is
  not local. When the device did not answer with the default credentials and
  other devices of the map answer with a named access, it suggests it: `Altri
  apparati della mappa rispondono con «Switch casa»: se vale anche per questo,
  sceglilo in Accesso.` A community is never tried on a device by itself.

## [0.0.39] - 2026-12-14

**Two buttons in Lettura: Leggi l'apparato fills the card of a device from
what the device says, Esplora la rete adds to the map only what is missing,
pressed again too; a Gigabit port stuck at 100 Mbit/s is pointed out, and the
LED of a port with a problem blinks orange.**

### Added

- **Leggi l'apparato fills the card.** In **Lettura**, **Leggi l'apparato**
  reads the device at once and, when the answer comes back, completes its
  card with what the device says, by kind: the port panel with its SFP cages
  for a switch, a router, a firewall or an access point; the disk bays and the
  ports for a NAS or a server; power and runtime for a UPS; model, name,
  serial and firmware for all. Only what the card lacks: a field already
  written stays as it is, a name typed by hand too, and the panel changes only
  when the model is recognised and says otherwise. It is one step that one
  **Annulla** takes back, and a line says how it went: `«NAS» letto, scheda
  completata: 2 porte, 4 alloggiamenti per i dischi, modello, nome, seriale e
  firmware`, `la scheda ha già tutto quello che dice`, or that the device did
  not answer and the card stayed as it was. In view mode the button is
  **Leggi ora** and only reads.
- **Gigabit ports stuck at 100 Mbit/s.** A port that can do 1 Gbit/s or more
  and links at 100 Mbit/s or less is pointed out: `porta da 1 Gbit/s ferma a
  100 Mbit/s verso «NAS»: quasi sempre il cavo (una coppia interrotta) o la
  presa`. How fast a port can go comes from its name (`GigabitEthernet1/0/4`,
  `ge-0/0/1`, `TenGigabitEthernet`, a description with `10/100/1000` or
  `1000BASE-T`), from the MAU-MIB (RFC 4836) of the switch — what the port can
  do, what it announces and what the other end announces — and, through the
  UniFi API, from the kind of jack (GE, 2.5GE, SFP+…). When the other end
  announces 1 Gbit/s too, the cable or the jack is to blame; when a computer,
  a server or a NAS announces only 100 Mbit/s, its network card, then the
  cable; a printer, a phone, a camera, a UPS or a smart device at 100 Mbit/s
  is only noted, like a speed fixed by whoever manages the switch, and a
  100 Mbit/s module in an SFP cage is fine. The tooltip shows the speed in
  yellow, the grid of the card says `100 Mbit/s (porta da 1 Gbit/s)` on the
  port, **Porte** lists it, **Avvisi** groups it under `porte più lente del
  previsto` with what to do, and **Copia diagnostica** writes it. Where the top speed of a port is not
  known the rules of before apply (10 Mbit/s, a cable written faster, a
  computer, a server or a NAS at 100 Mbit/s): a MikroTik read through its REST
  API says only a speed fixed by hand, because the speed it negotiated comes
  from a command, and DuckNote only reads.
- **The LED of a port with a problem blinks.** The second LED of a jack
  blinks: orange for something to look at — a slow port, half duplex, packets
  discarded, a link that went down and came back, a cable on a disabled port —
  and red, faster, for new errors, PoE faulty or Spanning Tree broken. The dot
  of the port in the grid of the card blinks with it. Nothing blinks when the
  system asks for reduced motion.

### Changed

- **Esplora la rete adds only what is missing.** Pressed again, it compares
  what it finds with the map as it is now: the devices, cables and hosts
  already drawn — recognised by address, MAC, serial or name — are not
  proposed again, and only what was deleted since, or was never there, comes
  back; with nothing missing the summary says `La mappa ha già tutto: niente
  da aggiungere.`. A device drawn twice counts as present: nothing is proposed
  for it or hung from it, rather than a third copy.
- **Two buttons instead of an arrow.** **Leggi ora ▾** and its menu become
  **Leggi l'apparato** and **Esplora la rete**, side by side in **Lettura**;
  **Scoperta** no longer has a button of its own, and **Rivedi**, next to how
  the exploration went, opens its summary again. The switch of the reading
  says what it does: `Lettura ogni 10 minuti`.

## [0.0.38] - 2026-12-14

**The card of a device is split into tabs — Generale, Porte, Dischi, Lettura
and Avvisi — with clearer texts and its commands held at the bottom; a Dream
Machine says when its Internet connection is poor, a UniFi UNAS shows its
disks, a router just placed on the map tells everything it knows, and the
accesses are created and edited from the card.**

### Added

- **Tabs in the card of a device.** Under the name and the quick commands:
  **Generale** (proposals, network, device, line, notes), **Porte** (ports
  and cables; **Cavi** for Internet), **Dischi** (**Batteria** for a UPS),
  **Lettura** (how the reading went, Internet, discovery, health) and
  **Avvisi**. Only the tabs with something to show appear, **Avvisi**
  always; the chosen tab stays when moving from one device to another; the
  arrows, Home and End move between them and a line slides under the chosen
  one. A yellow or red dot marks the tab where something deserves a look, and
  **Avvisi** counts the warnings. On a narrow card the tabs close up, and if
  they still do not fit they scroll, fading at the edges.
- **Avvisi, a tab of its own.** The warnings that sat at the top of the card
  have their tab, each with its reason and what to do; with none, `Nessun
  avviso` says what DuckNote would point out — a device that does not answer,
  a port with errors, a disk or a battery in trouble, a poor Internet line, a
  reading that fails.
- **The Internet health of a UniFi gateway.** A Dream Machine, a Cloud Gateway
  or any UniFi gateway read through its API says how each Internet line is
  doing. **Lettura › Internet** gives each line its state — `Buona`,
  `Scarsa`, `Pessima`, `Di scorta`, `Giù` —, its jack and its provider, the
  availability over the period the console measures (`97,4% nelle ultime 24
  ore`), the mean latency, the drops, the targets the console checks with
  their own figures, and the packet losses, high latencies and outages of the
  last 24 hours. A line is yellow below 99% or from 100 ms, red below 95% or
  from 300 ms, and as the console itself says when it calls the line poor or
  down. The WAN port lights its second LED and names the problem
  (`connessione a Internet scarsa: …`) in its tooltip and in **Porte**;
  **Avvisi** warns of a poor line, a line down and a backup line without link,
  with what to do; **Copia diagnostica** puts it all in the text for the
  provider. Before, a UDM SE with a poor connection showed every port fine at
  1 Gbit/s.
- **The disks of a UniFi UNAS.** A UNAS (UNAS 2 and 4, Pro, Pro 4, Pro 8) read
  through the UniFi API shows its bays with their disks — model, size,
  temperature, SMART health, bad sectors, read errors, life left in an SSD —,
  the cache SSDs, the storage pools with their RAID level and state, the
  processor, the memory and the ports, from the UniFi Drive app of the UNAS:
  only GET requests, with its API key. A UNAS read with the access of the
  site's console is asked again directly with the same key; when it does not
  accept it, the reading shows what the console knows and **Lettura** says
  how to get the disks: a key created on the UNAS (**Integrations** in UniFi
  OS) in an API access chosen for it.
- **Scoperta: what a reading knows.** In **Lettura**, the reading of a device
  sums up the network devices it sees (`Switch, U7-Pro Sala, U6-Mesh
  Giardino · 1 già sulla mappa`), its clients — how many on Wi-Fi, with a
  name, already on the map — and the networks with their VLANs; after an
  exploration from that device, what all the devices read know.
  **Esplora e aggiungi alla mappa…** starts the exploration, **Rivedi cosa
  aggiungere…** opens its summary again.
- **A router placed on the map tells what it knows.** A router or a firewall
  just added to the map — or given an address, its reading switched on or a
  new access — explores the network by itself at its first good reading, once,
  and at the end the summary opens on **Quello che sa …**: the devices, the
  clients, the networks and the Internet lines it knows, then, under **Da
  aggiungere alla mappa**, the groups to add, as before. When the map already
  has everything, the summary says so and still shows what the router knows.
  Not in view mode, and not while another exploration runs.
- **Accesses from the card.** In **Lettura**, the gear next to the access
  opens **Modifica «Console UniFi»…** — the window of that access, for the API
  key, the community or the v3 user —, **Nuovo accesso API UniFi…** (or SNMP,
  with the protocol chosen in the card) and **Gestisci accessi…**, which opens
  **Impostazioni › Accessi**. Renaming an access in the settings carries the
  new name to every device that used it, on every map of the note and in view
  mode too, and they are read again with it.

### Changed

- **The card reads better.** Texts rewritten — labels, hints, empty states —,
  labels and values aligned on one column, each group with its icon and a thin
  rule after its title, a number never parted from its unit at the end of a
  line (`3 cadute`, `210 ms`); a tab slides in when it opens, the icon of the reading
  turns while it reads, the dot of a poor Internet line pulses — none of it
  when the system asks for reduced motion. **Promemoria**, **Duplica**,
  **Nascondi** and **Elimina** sit in a footer of their own, outside the part
  that scrolls: they no longer touch the bottom edge of the card, at any
  height.
- **One row per port and per disk.** The problems of the same port or disk are
  grouped in one row — its worst colour, then each problem on its line —
  instead of a row each; `da controllare` is no longer repeated for a disk that
  already shows its real problems, in the card and in the warnings.
- **Devices are read every 10 minutes** while the map is on screen (every two
  minutes before); **Leggi ora** still reads at once. The counters of the
  reading before stay valid for 12 minutes, so traffic and new errors are
  still measured between two readings.
- **The summary of an exploration stays under the toolbar:** when it is taller
  than the window, its list gets shorter and scrolls.

## [0.0.37] - 2026-12-13

**A device read via SNMP or through its API says how it is doing — processor,
memory, temperatures, fans, power supplies, PoE and Spanning Tree, in a new
Salute section —, the ports name their problems and give a verdict, the disks
of a NAS show like ports, and Leggi ora and Esplora la rete da qui are one
button.**

### Added

- **Salute, in the card of a device that is read.** Right after **Apparato**:
  a verdict — `Nessun problema` with what was checked (`processore, memoria, 7
  sensori, PoE e Spanning Tree nella norma`), or `2 problemi da guardare` with
  the problems, the worst first —; the processor and the memory, each with its
  bar and a line of the last 30 readings; the sensors the device reports —
  temperatures, fans, power supplies, voltages, currents, power draw — each
  with its value and state; the PoE budget (`14 W di 240 W (6%)`), the Spanning
  Tree (`7 cambi di topologia, l'ultimo 3 giorni fa`) and since when the device
  is on. The processor is yellow from 85% (red from 95), the memory from 90%
  (97); a temperature from the device's own threshold, or from 75 °C — 90 for a
  CPU, an ASIC or a PHY — when it gives none; fans and power supplies by the
  state the device reports, while a fan that stopped by itself with nothing
  wrong is only said (`ferma`); PoE when it is faulty or 90% of its budget is
  used; Spanning Tree when the topology changed three times or more since the
  reading before; a restart since the reading before or in the last hour.
- **Copia diagnostica** puts on the clipboard, as text, what the reading says
  of the device — name, address, model and uptime, the verdict with every
  problem (`[!!]` red, `[!]` yellow), the health, each port with its state, the
  disks and volumes, the UPS — ready to paste in a ticket or a message. No
  community, user or password goes in it.
- **The ports give a verdict.** **Porte**, in the card, says `Nessun problema
  sulle porte` — errors, discards, duplex, speeds and cables checked — or `3
  porte con problemi`, and lists them, the worst first. Besides errors, half
  duplex and cables on ports that are down or disabled, it now finds: PoE
  faulty on a port (red); a port broken by Spanning Tree (red), while a port
  it blocks is only noted as a backup path; a port at 10 Mbit/s, one slower
  than the speed written on its cable, or one at 100 Mbit/s towards a computer,
  a server, a NAS or a virtualizer; packets discarded, one a second or more
  over the reading; a port that went down and came back since the reading
  before. The second LED of each jack lights for these too, and resting on a
  port shows its PoE (`PoE: dà corrente (6,4 W)`) and its problems, or
  `Nessun problema`.
- **The disks of a NAS show like ports.** Each bay has two LEDs, the state the
  NAS reports and its problems, red or orange. Resting on a bay says the model,
  size and kind, the temperature, the SMART health, the bad sectors and how many
  are new, the read retries, the life left in an SSD and what the NAS says,
  then its problems or `Nessun problema`. **Dischi**, in the card, gives a
  verdict like **Porte** (`2 dischi con problemi`) and lists them; under each
  disk, its SMART line (`SMART buona · nessun settore danneggiato`).
- **New warnings on the card:** the processor or the memory under strain, a
  temperature too high, a fan or a power supply failing, PoE faulty or near its
  budget, a Spanning Tree that keeps changing, a restart; PoE faulty or
  Spanning Tree broken on a port, slow ports, discards, ports that went down
  and up; for the disks, their SMART health, bad sectors (red when they grow),
  hot disks (an HDD from 55 °C, red from 60; an SSD from 70, red from 80), SSDs
  almost worn out (20% left, red at 5%) and new read retries — each with its
  hint.

### Changed

- **Leggi ora and Esplora la rete da qui are one button.** In **Lettura**,
  **Leggi ora** reads the device at once; its arrow opens a menu with **Leggi
  ora** and **Esplora la rete da qui**, which waits while an exploration is
  running, here or from another device. The line below still says how the
  exploration goes, with **Rivedi** when it is done.
- **The SNMP reading asks for the health of the device:** the processor and
  the memory from HOST-RESOURCES and UCD-SNMP — the memory without the cache
  of Linux — or from the MIBs of Cisco, Fortinet, HP/Aruba and QNAP; the
  sensors from ENTITY-SENSOR (optical modules left out), CISCO-ENVMON,
  MIKROTIK-MIB, Synology and QNAP; the PoE budget and the state of each PoE
  port (POWER-ETHERNET-MIB); the Spanning Tree changes and the state of each
  port (BRIDGE-MIB); the discards of each interface (`ifInDiscards`,
  `ifOutDiscards`) and, from `ifLastChange`, the ports that went down and up.
  Synology disks add their SMART health, bad sectors, read retries, life left
  and role (DSM 6.2 and later), QNAP disks their SMART health; new bad sectors
  and retries are counted from the reading before, disk by disk.
- **UniFi and MikroTik say the same through their APIs:** UniFi the processor,
  the memory, the temperatures, the PoE budget, the PoE of each port with its
  watts, the discards and the Spanning Tree state; MikroTik the processor, the
  memory, the discards and the sensors of `/system/health`.
- **Sensors speak Italian:** the RouterOS names and the plain ones of other
  makers become `Temperatura CPU`, `Ventola 2`, `Alimentatore 1`, `Consumo
  apparato`.
- **A bay is an alloggiamento everywhere,** in the tooltip, the card, the
  warnings and the diagnostics.

## [0.0.36] - 2026-12-13

**The map says how each port really is: up, down or disabled and since when,
speed and duplex, and the errors it is counting — read via SNMP or through the
UniFi and MikroTik APIs, on the jacks, when resting on a port, in the card and
among the warnings.**

### Added

- **The jacks light as the ports are.** On a device read via SNMP or through
  its API, the link LED of each jack is green when the port is up and red when
  it is down while the map has a cable on it; a free port that is down stays
  off. A port shut down in the device's configuration (**disattivata**) is
  faded, with a dashed border and a bar across it. A second LED, on the other
  side of the jack, turns red when the port is counting new errors and orange
  when it runs in half duplex. Devices that are not read keep the LEDs of the
  ping, as before.
- **Resting on a port says how it is:** the state and since when (`Accesa da 3
  giorni`, `Disattivata da 40 secondi (spenta da chi gestisce l'apparato)`),
  speed and duplex (`1 Gbit/s · full duplex`, half in orange) and the errors —
  `12 errori negli ultimi 2 minuti` in red, or `Nessun errore nuovo (5.000 in
  tutto)`. A port that is up with no cable on the map says so (`Collegata, ma
  sulla mappa non c'è il cavo`); an empty SFP cage says `Nessun modulo nella
  gabbia`.
- **Porte, in the card, counts the ports** up, down, disabled and without a
  module (`4 accese · 4 spente · 1 disattivata · 1 senza modulo`), puts a dot
  of their colour on each cell of the panel and lists the ports to look at:
  errors, half duplex, a cable drawn on a port that is down or disabled.
- **Four new warnings on the card:** errors on a port (red from 100 in one
  reading or one a second, yellow below), half duplex, a cable on a port that
  is down and a cable on a port that is disabled, each with its hint — a
  damaged cable, connector or SFP module for incoming errors, a duplex
  mismatch for outgoing ones, both sides on automatic for half duplex.
- **Exported pictures carry the state of the jacks,** PNG and SVG alike, and
  the title of each jack says how its port is.

### Changed

- **The SNMP reading asks each interface for more:** its administrative state
  (`ifAdminStatus`), when it last changed (`ifLastChange`, against the
  device's uptime), its error counters (`ifInErrors`, `ifOutErrors`) and its
  duplex (`dot3StatsDuplexStatus`, EtherLike-MIB). Errors count only when they
  are new: the counters are compared with the reading before (within five
  minutes) or read again five seconds later, together with the traffic, and a
  counter that went back — the device restarted — gives no number rather than
  a wrong one. The millions of errors a switch has counted since it started
  raise no alarm.
- **The UniFi and MikroTik APIs say the same where they can:** which ports are
  disabled and their errors, counted from the reading before; UniFi also the
  duplex.

## [0.0.35] - 2026-12-12

**DuckNote closes on Windows without an error, and opens again at the size it
had.**

### Fixed

- **Closing DuckNote on Windows no longer stops with an error.** If the
  Mappa page had not been opened since DuckNote started — after working in a
  sheet or in **Impostazioni**, for example — or the note was locked, closing
  the window showed **Errore inatteso** ("Cannot set Visibility to Visible or
  call Show, ShowDialog, Close, or WindowInteropHelper.EnsureHandle while a
  Window is closing") and the window stayed open until it was closed a second
  time. The map is now asked for its last changes only when its page is really
  open, and the window closes at the first try.
- **The window opens at the size it had.** Its width and height were taken
  after the settings had been written for the last time, so DuckNote always
  came back at the default size; now they are saved with the rest when it
  closes.
- **When Windows closes DuckNote** — signing out, shutting down — the note
  gets its last save. That kind of closing cannot be cancelled, and it used to
  skip it.

## [0.0.34] - 2026-12-06

**The device card is rebuilt in a fixed order: the commands under the name,
every proposal in one list, and a Lettura section where the protocol — SNMP
v1, v2c, v3 or the maker's API — and the access are chosen on the spot, a new
access included.**

### Changed

- **The device card, always in the same order.** Under the name, the kind
  and the state with the response time; then one row of quick commands —
  **Controlla**, **In Rete**, the pages and services the scan found (web, SSH,
  remote desktop, shares) and **Accendi** for a device with a MAC that does
  not answer —; the warnings; **Proposte**; **Rete** (address, MAC and
  **Internet**, with the exposed ports and the public URL); **Lettura**;
  **Apparato** (model with the recognised maker, system or platform, serial
  and firmware, place, owner); then what the kind has — line, power, ports
  with the busiest ones, disks —, **Collegamenti** and **Note**.
  **Promemoria**, **Duplica**, **Nascondi** and **Elimina** close the card in
  a grid of two (four on a wide card), **Elimina** always last.
- **Every proposal in one place.** **Proposte**, at the top of the card,
  gathers what the scan knows for the empty fields, the name the readings
  know and what the readings see — of this device and of the others: a switch
  that sees a PC on one of its ports proposes the cable in the PC's card too,
  saying who sees it (`Dalla lettura di «Switch»`). Each proposal has its
  button; **Applica tutte** takes them all in one step that one **Annulla**
  takes back, each cable once, each port as the device it belongs to reads it.
  The name is proposed once, no longer also among the fields of the card.
- **Lettura chooses how a device is read.** **Protocollo** — **Auto**,
  **v1**, **v2c**, **v3**, **API** — and **Accesso**, which then lists only the
  accesses of that protocol: **Community predefinita** (the community of the
  default SNMP, with that version), **Utente v3 predefinito**, the accesses of
  the settings and **Nuovo accesso…**. **API** picks the access of the maker
  recognised on the card (a MikroTik router gets the MikroTik one); **v3**
  with no v3 user anywhere says so and offers to create one. A line under the
  menu says what will be used — the community, the v3 user, the summary of the
  access — or what is missing. The state says when and how the last reading
  came (`Letta alle 10:42 (SNMPv3) con «Switch v3»`) and, below, what it
  found; **Leggi ora** reads again.
- **The operating system and the platform** are chosen from a field with
  their logo that opens the list, instead of a grid always open.
- **With several devices selected**, **Accesso** offers the same choices,
  divided by protocol.

### Added

- **Nuovo accesso…**, in the card: the app opens the access window with the
  kind and the version already chosen, a free name and the device's address
  ready for **Prova**. Once saved, the device takes the access and is read
  with it at once — one step of **Annulla**. The credentials stay in the app;
  the map gets the name only.
- **Built-in accesses** for the card: the default SNMP of the settings with
  its version forced — v1, v2c or v3 — for a device that answers only one of
  them. **v3** with no user in the settings stops with a message instead of
  sending anything.

## [0.0.33] - 2026-12-06

**Every device on the map is read with its own access — SNMP v1, v2c or v3,
or the API of a UniFi console or a MikroTik router — routers and firewalls
included. NAS show their disks and bays, UPSes their battery, network devices
the logo of their maker; names and cables come from SNMP in one click, and the
device card widens to fit what it shows.**

### Added

- **Accesses per device** (**Impostazioni › Accessi**, **Aggiungi un
  accesso**): each access has a name and is either SNMP — **1**, **2c**, **3**
  or **3, poi 2c**, with its community or its v3 user, authentication,
  encryption and context — or an API: a **UniFi** console with its API key
  (created in UniFi Network, *Settings › Control Plane › Integrations*) and its
  site, or a **MikroTik** router with the user and password of its REST service
  (RouterOS 7, `www-ssl`). **Vale per** gives it by itself to addresses,
  networks (`10.0.0.0/24`), ranges (`10.0.0.1-50`) and names
  (`sw-*.example.local`). A device is read with the access chosen in its card
  (**Accesso**, in the **SNMP** or **API** section), otherwise with the first
  one that covers its address or name, otherwise with the default SNMP.
  **Prova** reads a device with the access before it is saved and says in one
  line who answered, how and what was seen (`crs-core risponde con l'API
  MikroTik · MikroTik CRS326-24G-2S+ · 26 porte.`), or what to fix. With
  several devices selected, their card switches the reading on or off and sets
  one access for all of them, in one step.
- **UniFi consoles through their API**: one reading of the console gives every
  device of the site, as an SNMP reading would — the ports with PoE and
  whether they are powering something, the radios with band, channel and
  width, the uplinks between the devices, the clients on each port or radio
  with their names, and the networks with their VLANs. It uses the official
  Network Integration API, plus the classic one when it accepts the same key.
  **Esplora la rete da qui** on a console read this way brings all its
  devices at once.
- **MikroTik through REST**: identity, board, serial and RouterOS version, the
  interfaces with their traffic, the front-panel ports (`ether`, `combo`,
  `sfp-sfpplus`, `qsfp`), the LLDP, CDP and MNDP neighbours, the bridge MAC
  table, ARP and the VLANs of the bridge (PVID and tagged ports). Exploring
  from a switch or a router follows the neighbours, each read with its own
  access.
- **Rinomina da SNMP** and **Collega da SNMP**, in a device's card, in the
  right-click menu and for a selection: the first gives the devices the name
  their readings know (the system name, LLDP and CDP, the UniFi console), the
  second draws the cables the readings see, with their ports, and completes
  the ports of the cables already drawn. One step each, which one **Annulla**
  takes back.
- **The disks of a NAS**: Synology (SYNOLOGY-DISK-MIB and SYNOLOGY-RAID-MIB),
  QNAP (NAS-MIB) and the others through HOST-RESOURCES-MIB (TrueNAS,
  ReadyNAS, any Linux) give their disks — bay, model, HDD, SSD or NVMe, size,
  temperature and state — and their volumes with RAID level, state and free
  space. The bays come from the model (the common Synology and QNAP ones), from
  the rows of the disk table or from the disks found. The card draws one
  drawer per bay, the empty ones dashed, and says `Dischi 3/4`; the **Dischi**
  section of the device card lists disks and volumes, and **Vani** sets the
  bays (2, 4, 6, 8 or 12 one click away).
- **The battery of a UPS**: charge, minutes left, load, mains or battery, the
  state of the battery (good, low, depleted, faulty, missing) and whether it
  has to be replaced, where the output power comes from (mains, battery,
  bypass, boost, trim, eco, test), temperature, input and output volts, watts,
  time on battery, the last self-test and the alarms (UPS-MIB, and the APC
  MIB). The card draws the battery filled as much as it is charged — green,
  yellow under 50%, red under 20% or when it has to be replaced — with a
  lightning bolt while the mains are there and a pulsing yellow edge while it
  runs on battery, and says the minutes left and the load; the **Batteria**
  section of the device card has the gauge, the numbers and the alarms.
- **New warnings**: a failed disk (red) or one to check, a degraded or failed
  volume, a volume over 90% full (red from 97%); a UPS on battery, a low or
  depleted battery, a battery to replace or missing, a load over 85% (red from
  100%), a failed self-test, an alarm of the UPS.
- **The logo of the maker** before the model of network devices, NAS, UPSes
  and printers: 61 makers — Cisco, Ubiquiti, MikroTik, HP, Aruba, HPE,
  Fortinet, Juniper, Palo Alto, Synology, QNAP, APC, Eaton and more —
  recognised from the model written on the card, from the SNMP or API reading,
  or from the maker of the network card. 32 come with their logo (Simple
  Icons, CC0); the others are written in their own colour. The model no longer
  repeats the maker, the device card says where the maker comes from (`Cisco ·
  dal modello`), and the SVG and PNG exports carry the logos.
- **Impostazioni › Sistema › Informazioni**: the version (installed, portable
  or the macOS app), the system with its build and architecture (`Windows 11
  (build 22631) · x64`, `macOS 14.5 · Apple Silicon`), the .NET runtime, the
  web engine of the map and the calendar, what the note holds (sheets, maps
  with devices and cables, calendar items, scan groups), how many addresses are
  in the sheets and how many are monitored, the vault and its key derivation,
  the last save. **Copia** puts it all on the clipboard without paths or names,
  ready for a bug report; **Dati** says how much the data folder takes.

### Changed

- **The device card fits what it shows.** Dragging its left edge widens it up
  to 640 pixels, never more than 60% of the map — the arrow keys do it too, a
  double click goes back — and the width is remembered. The fields fill their
  row; pairs of fields (serial and firmware, download and upload, power and
  runtime) sit side by side once
  the card is about 440 pixels wide; the port grid follows the front panel (a
  48-port switch is three rows of 16 on a wide card); the notes grow with
  their text.
- **The popups of the exploration and of the warnings** look like DuckNote's
  notices: a tab with the kind and the time, the accent line, the tile of the
  icon, title and text, then the list and the buttons.

### Fixed

- **Esplora la rete da qui** started from a device that does not answer: its
  card now says why — the community, the v3 user, the API key, the time —
  instead of only that nothing answered.
- **Calendar**: a selected day in a corner of the month no longer shows a
  black corner outside its rounded border.

### Security

- **Credentials stay in the settings**, inside the encrypted container when
  the vault is on; the map and the note keep only the name of the access, and
  the map page never sees a community, a key or a password.
- **SNMP and the APIs only towards the local network**: the device and the
  console it is read through must have a private address; the connection goes
  to the address that was checked, with no proxy and no redirects.
- **Self-signed certificates** of consoles and routers are remembered by their
  SHA-256 the first time, for each address, and from then on only that one is
  accepted, as with SSH; **Dimentica il certificato**, in the access, forgets
  it after a renewal.

## [0.0.32] - 2026-12-05

**The map fills itself in from SNMP: from a switch or a router, one click
explores the network behind it — devices, cables with the ports at both ends,
the hosts on each port, unmanaged switches, Wi-Fi clients and VLANs — and adds
what is missing in one step. SNMPv3 joins v2c, and UniFi consoles show their
real ports.**

### Added

- **Explore the network from here** (**Esplora la rete da qui**, in the SNMP
  section of a device's card): DuckNote reads the device, then, one after the
  other, the LLDP and CDP neighbours that are network devices with a local
  address — four at a time, at most 64 devices and five minutes; phones and
  computers are not read. When it is done a summary lists what the map lacks,
  group by group, each with its count and a few names: **Apparati di rete**,
  **Cavi fra gli apparati** (with the port at both ends: `eth3 ↔ sfp1`), **Host
  sulle porte**, **Switch non gestiti**, **Client Wi-Fi**, **Host senza
  indirizzo**, **Schede e cavi già sulla mappa** and **VLAN**. **Aggiungi** puts
  the chosen groups on the map in a single step that one **Annulla** takes
  back; the new devices go below the one they hang from and nothing already
  drawn moves. **Rivedi** opens the summary again later, without what the map
  has meanwhile.
- **Hosts on the ports**: each MAC address goes to the port that sees the
  fewest, never to the links towards the other devices read; its address comes
  from the ARP tables, its name and type from the scan or else from the maker
  of its card (a Hikvision is a camera, a Brother a printer, a Yealink a
  phone). Several devices on a port that nobody introduces mean an unmanaged
  switch in between: DuckNote draws one, with 5, 8, 16, 24 or 48 ports and a
  note that says why — also when two LLDP neighbours share one port. A computer
  behind an IP phone goes behind the phone, VMs behind their server, Wi-Fi
  clients on their access point. Exploring again later adds only the
  newcomers, next to those already drawn.
- **SNMPv3** in the settings of both apps (**Versione SNMP**: **1 e 2c**, **3**,
  or **3, poi 2c**): user, authentication (automatic, MD5, SHA, SHA-224,
  SHA-256, SHA-384, SHA-512), encryption (automatic, none, DES, AES-128,
  AES-192, AES-256 and the Cisco variants of AES-192/256) with its own password
  or the same one, and the context. **Automatica** finds the protocols from the
  answers of the device; the card says when a reading came via SNMPv3. The
  passwords are kept with the reserved settings: inside the encrypted
  container when the vault is on.
- **The whole card from SNMP**: maker and model (from a catalogue of UniFi
  consoles, gateways, switches and access points, ENTITY-MIB, the makers' own
  MIBs and the system description), type, name, place, and the new **Seriale**
  and **Firmware** fields; power and runtime of a UPS; the VLANs of the device
  and of each port (Q-BRIDGE-MIB; VTP and trunks on Cisco). They come as the
  other SNMP proposals: **Scheda**, **2 VLAN nella mappa**, **VLAN sul cavo**.
- **The real port panel**: the physical ports of the device — from the
  catalogue, from ENTITY-MIB, or from the interfaces that are ports — and the
  jack each cable sits on.
- **Serial and firmware in the inventory**: the CSV export of the devices has
  two more columns.

### Fixed

- **A UniFi Dream Machine SE showed 48 ports**: UniFi OS lists dozens of
  virtual interfaces as Ethernet (bridges, VLANs, tunnels). The console is now
  recognised from SNMP, from the model written on its card or from the
  Ubiquiti discovery (UDP 10001), and its panel has its 11 ports: 8 LAN, the
  WAN and the two SFP+.
- The radios of an access point are no longer counted as ports, and a Wi-Fi
  connection no longer gets a port proposed.

## [0.0.31] - 2026-12-05

**The map reads switches and routers via SNMP (who is on which port, traffic on
the cables), warns about what deserves a look, knows whose each device is and
wakes it up; groups fold into bubbles, devices hide, and the map lays out left
to right and exports to draw.io.**

### Added

- **Topology via SNMP**: an **SNMP** switch in the card of network devices,
  servers, NAS, virtualizers, UPSes and printers. While the map is on screen
  DuckNote reads the device every two minutes (or at once with the button next
  to the reading), with the SNMP community of the settings: its interfaces and
  their counters, the LLDP and CDP neighbours, the MAC addresses learnt on each
  port and the ARP table. SNMP v2c, or v1 when the device only speaks that;
  only towards local addresses (private, link-local, CGNAT, ULA), so the
  community never leaves the network.
- **Proposals from SNMP**: the card lists the cables the reading shows and the
  map lacks (**Collega «NAS»**: the ports on both sides, whether LLDP, CDP or
  the MAC table says so, and under which device it sits on the map now), the
  ports and speeds missing on the cables already drawn (**Completa**) and the
  port panel of the device (**Pannello: 24 porte e 4 SFP**). One at a time, or
  **Applica tutte**: a single **Annulla** takes them all back.
- **Traffic on the cables**: on every cable measured by a device read via
  SNMP, ↓ and ↑ in the middle, seen from the device below it (↓ is towards it);
  yellow above 70% of the port speed, red above 90%. The tooltip of the cable
  says which port, over how long and how full it is; the card lists the busiest
  ports.
- **Warnings on the cards**: a yellow or red sign (with the count when there are
  more) on the devices that deserve a look, the reason and what to do in their
  card, and the list at the bottom of the map, red first; a click goes to the
  device. They cover services that send passwords in clear (Telnet, FTP, rsh,
  VNC), risky services exposed to the Internet, public addresses in http and
  management pages only in http, certificates expired or expiring within 14
  days, slow cables (below 1 Gbit/s between network devices, 10 or 100 Mbit/s
  to computers, servers and NAS), two devices with the same address, a MAC that
  now answers at another address (**Usa …** writes the new one), and cameras
  and smart devices in the same network as servers and computers. **Ignora**
  silences one warning of one device and is written in the map.
- **People**: a **Persone** tab in the library to add, rename and remove the
  people of the map, and **Di chi** in the device card. Each person shows how
  many devices they have and a dot: green at home (one of their phones
  answers), grey away. A click on a person lights only their devices; the
  search finds devices by owner and the CSV export has a column for it.
- **Wake-on-LAN**: a power button next to the MAC in the card of a device that
  does not answer, and **Accendi (Wake-on-LAN)** in the menu of a switched-off
  host on the **Rete** page. The magic packet goes out on UDP 9 and 7 to the
  broadcast of the local networks; 45 seconds later the address is checked
  again.
- **Bubbles**: the devices below a switch or an access point fold into a bubble
  with how many they are, how many answer and how many do not; a click opens it
  again. With the middle button on the device, from its right-click menu
  (**Comprimi i figli**), or for every group over 8 end devices with **Comprimi
  i gruppi grandi** under **Disponi**. Its ports on the panel stay lit. Bubbles
  are remembered on this computer, map by map, and work while only viewing.
- **Hide a device** with everything below it (**Nascondi**, in the right-click
  menu and in the card); **Mostra i nascosti** at the bottom brings them back,
  faded. Hiding is written in the map.
- **Left to right**: **Disponi** lays the map out **Dall'alto in basso** or
  **Da sinistra a destra**, and the map remembers it.
- **Export to draw.io and JSON**: **Esporta** saves the map as a **draw.io**
  diagram (zones, devices with name and address, the Internet cloud, cables
  with ports and speed), to open and edit in diagrams.net, or as **JSON** with
  its devices, cables, zones and VLANs.
- **Notes on the cards**: a device with notes shows a small sign on its card,
  with the note as its tooltip.
- **Wi-Fi network and band** on Wi-Fi links, written on the cable
  (`IOT · 5 GHz`), and **aggregated cables** (LAG, 2 to 8 cables), written
  `2 × 10G`.

## [0.0.30] - 2026-11-29

**Nota on the Rete page shows what is written in the sheets, no host turns up
in Ricerca by itself, and the Internet cloud keeps its colour.**

### Changed

- **Nota** on the **Rete** page holds only the addresses written in the
  sheets; the devices of the maps are in **Mappa** (the switch of **Nota**
  still covers both). In the table a pencil marks what is written in a sheet
  and a small map what is drawn on a map. **Nota** in the library of the map
  follows.
- **The Internet cloud** on the map is outlined in its colour (blue; red when
  the line does not answer, dashed without an address), also under the mouse.

### Fixed

- An address checked while it was being typed (in a sheet or in a map card)
  and then changed or deleted came back in **Ricerca** when its check ended.
- **Ricontrolla** and **Analizza adesso** on a host found on the fly moved it
  into **Nota**, and on the Mac it could then vanish from the table; it now
  stays where it is.

## [0.0.29] - 2026-11-29

**Virtualization, UPSes, system logos, line speeds and Internet exposure on
the map; a Mappa group and a search that does not stay on the Rete page; host
fields copied with one click.**

### Added

- **Virtualization on the map**: a **Virtualizzatore** with its platform
  (Proxmox VE, VMware ESXi, Hyper-V, Docker, Kubernetes, QEMU / KVM,
  VirtualBox, Nutanix, LXC / Incus, Podman, TrueNAS) and its logo on the card,
  **Macchina virtuale** and **Container** devices, and the **Virtuale** link
  between them, drawn with the logo of the platform.
- **UPS** on the map, with its power (VA) and runtime (minutes) on the card.
- **System logos**: computers, laptops, phones, servers, NAS, VMs and IoT
  devices show the logo of their system (Windows, macOS, iOS / iPadOS,
  Android, Linux, Ubuntu, Debian, Raspberry Pi OS, FreeBSD) on a corner of the
  card; the scan suggests it.
- **The Internet line**: download and upload speed and the provider, written
  on the cloud.
- **Exposed to the Internet**: a switch in the device card, the exposed ports
  (`443, 8443/tcp, 51820/udp`, ranges too) and the public URL, opened in the
  browser with one click. The card gets an orange globe and lists the exposed
  ports, and the legend counts the exposed devices. Only web addresses open
  (http, https), and the app checks them again before opening.
- **A device card fills itself from its address**: when the scan already knows
  the address typed in a card, MAC, make and model, kind, name and system arrive
  at once; otherwise after its first check. Only empty fields are filled.
- **Mappa group** on the **Rete** page: only the devices drawn on the maps of
  the note, with **Controlla la mappa**. It is part of **Nota** and follows its
  switch.
- **Copy a field of a host**: in the host card on **Rete**, a click on a field
  copies its value; the row says **Copiato** for a moment.
- **Svuota** on the **Ricerca** group.
- **Click below the text to write at the end**: a click in the empty space
  under the last line puts the cursor at the end of the sheet; with `Shift`
  the selection reaches it.

### Changed

- **Ricerca is temporary**: what is found on the fly (**Analizza** in the top
  bar, **Analizza la rete** in a zone of the map) stays while DuckNote is open.
  It is not saved with the last scan, does not come back at the next start and
  adds no certificate deadline to the calendar. A host written in the note,
  drawn on a map or inside a group is kept as before.
- **The Rete table** highlights the clicked row only, with no box around the
  cell; the cell border is still there when the table is reached with `Tab`.
- Your own groups no longer take teal, the colour of the **Mappa** group and of
  its entry in the sidebar.

### Fixed

- Choosing a group on **Rete** that does not contain the open host no longer
  opens the card of another host.

## [0.0.28] - 2026-11-29

**Pictures, charts and drawings at full width, map cables that attach like
draw.io connectors and plug straight into a port, a Zona tool, tidier map
panels, and wizards and sheets that move.**

### Added

- **Insets at full width**: drag the right edge of a picture, chart or drawing
  to the end and it takes the whole column, with the text above and below and
  never beside it, also when the window changes size. A picture grows to fill
  the width with its own proportions; dragging back puts it beside the text
  again. Older versions show it as wide as it was.
- **Cable ends like draw.io**: an end is free (it leaves from the side facing
  the other device, and changes side when devices move) or fixed to the side
  where it was dropped, which it keeps. The ends of a selected cable can be
  dragged to another side, port or device; the cable panel shows each end and
  frees it again.
- **Internet and any device plug straight into a port**: drag from a device's
  handle, the Internet cloud included, onto a jack.
- **Collega a…** in the device card: the other devices of the map in a list to
  search (name, kind, address); pick one and the cable is there, on the first
  free ports when both have them. Handy on big maps.
- **Collega tutti a…**: with several devices selected, one cable from each to
  the device picked from the list, on its free ports from left to right as they
  sit on the map; one **Annulla** takes them all back. In the cable card the
  name of each end leads to its device.
- **Completa dalla rete**: when the scan knows more about a device than its
  card (MAC, make and model, kind, name), the card says so and fills the empty
  fields in one click; what was written by hand is never touched, and **Annulla**
  takes it back.
- **Ports picked on the panel**: in the cable card, a button beside each port
  opens the panel of that device; a free port is one click away, a taken one
  says where it goes, and the cable's own is lit.
- **Open a device from its map card**: the web page, the shares, SSH or the
  remote desktop that the scan found open, as on the **Rete** page, one click
  each. The page only names what to open; the app opens what it found itself.
- **Analizza la rete** in the card of a zone with a subnet: the scan of that
  subnet starts from there, keeping what the table already knows, and the hosts
  it finds are one click away in the same card (from /16 up; bigger networks
  are scanned from **Rete**).
- **The Zona tool**: press it (or `Z`) and drag on the map to draw one zone;
  it switches off after each zone. **Raggruppa in una zona** still puts a zone
  around the selected devices.
- **Wizards that move**: the steps of the vault and chart wizards slide like a
  carousel, the current step marker pops and the vault page changes with a
  transition. A deleted sheet slides out and the list closes up; a new one
  slides in.

### Changed

- **Map panels in groups**, with the labels beside the fields: a device has
  Rete, Apparato, Porte and Note, a type button with names instead of fourteen
  icons, and its commands always at the bottom; cables and zones follow the
  same layout. The panel is a little wider.
- **The map in narrow windows**: under 960 points the library opens over the
  map when asked for, instead of taking room from it.
- **Export and map menus** all have their icons.
- **Mac shortcuts that macOS keeps for itself** have their own in the editor:
  highlight `⇧⌘H`, quote `⌥⌘4`, clear formatting `⇧⌘Space`.
- Cables between devices close together or overlapping stay visible.

### Fixed

- On Windows a vault wizard step could show empty when coming back to
  **Impostazioni › Cassaforte**: an animation had left it transparent.
- On the Mac, clear formatting (`⌘Space`) opened Spotlight, highlight
  (`⌥⌘H`) hid the other apps and quote (`⇧⌘Q`) asked to log out.

## [0.0.27] - 2026-11-28

**A safer vault (standard Argon2id, verified migration, honest saving), a
clearer first start and sheet bar, and pages that work by keyboard and at
small sizes.**

### Added

- **Vault format 3**: Argon2id as in RFC 9106 for new and migrated vaults, the
  derivation written in the header. Format 2 vaults move after the unlock,
  through a verified `store.bin.v2` copy, an atomic write and a reopen check,
  with rollback on any problem.
- **A readable save state**: **Salvataggio…**, **Salvato alle 11.39**,
  **Salvataggio non riuscito · Riprova** (also `Ctrl+S`), with automatic
  retries; an encrypted recovery copy when a lock meets a full or read-only
  disk.
- **First start with two choices**, **Scrivi in chiaro** and **Proteggi con
  password**; the final step is **Attiva cifratura** and goes back to the
  sheet.
- **Restore from the backup copy** when the content of the vault is damaged:
  the damaged file stays aside as `store.bin.danneggiato`.
- **Sheet bar by frequency**: **Stile** (text, titles 1–3, quote, code, clear
  formatting), **Inserisci** (table, image, drawing, chart, separator),
  **Tabella** inside a table, find in the sheet; **Nuovo foglio** and **Cerca
  in tutti i fogli** when the sidebar is hidden; `Ctrl+N`.
- **Drawings in one format** on Windows and on the Mac, with smoothed strokes,
  three pen widths, highlighter, eraser and undo.
- **Map search by keyboard**: the matches with name, state and address, arrows
  and `Enter` to go there, `Esc` twice back to the whole map; announced to
  screen readers.
- **Calendar days with a full accessible name** (date, today, items) and the
  keyboard focus following the arrows.

### Changed

- **Reserved settings** (last range, SNMP community, DNS server) live in the
  vault, not in `settings.json`; old values move in at the first unlock.
- **Rete** at 1240×800 and narrower: the card of a host takes the place of the
  table with **Torna ai risultati** (back on the same row, also `Esc`); on
  narrow pages the groups go into a **Gruppi** menu and the range gets its own
  row. **Analizza intervallo** is named apart from **Controlla la nota**.
- **States without colour**: a host down shows a cross, one to check a
  triangle.
- **Contrast** to WCAG 2.2 AA: placeholders, secondary and tertiary text,
  green text, orange text (`AccentInk`) and focus rings (`AccentRing`);
  reduced motion is honoured by the native animations too.
- **Password strength** knows common words, years, keyboard rows and
  passphrases, and pasting from a password manager works.
- **Exports** say that the file is a cleartext copy outside the vault.

### Fixed

- A drawing made on the Mac was emptied when the note was saved on Windows.
- A failed save could look successful, and an edit could be lost when locking
  with a full or read-only disk.
- Creating a vault could leave a half-written container; unlocking a damaged
  one could delete the last cleartext copy.
- After a password change the backup copy still opened with the old password.
- Italian messages written with apostrophes instead of accents (è, più, già…).

## [0.0.26] - 2026-11-28

**Groups on the left of Rete like the sidebar, with their Ping switch; filters
that show the right hosts; cables pulled from port to port.**

### Added

- **The groups of Rete are a list on the left**, like the items of the
  sidebar: **Tutti**, **Nota**, your groups and **Ricerca**, each with its
  coloured tile, the red pill of the hosts down, the green one of the hosts up
  and its **Ping** switch. A click chooses the group: the table shows its
  hosts, and the filters and the search count and work inside it. The arrow
  opens a group in place, with its hosts (a click opens one) and **Analizza**
  and **Modifica**; **+** makes a new one.
- **Ping, group by group**: **Tutti** turns the whole monitor on or off,
  **Nota** the addresses of the sheets and the map, a group its own hosts,
  **Ricerca** the hosts found by range scans outside every group. Nota and
  Ricerca are saved in the note.
- **Cables from port to port on the map.** Hold a jack of a front panel, then
  pull: the cable leaves from that port and takes the jack it is dropped on,
  named like the device's other ports (`Gi1/0/5`, `ether5`, `eth4`, `sfp1`);
  on the body of a device it takes the first free port. A port holds one
  cable: a taken jack lights red and refuses it. Held on a taken jack, the
  pull moves that cable; a click on it selects the cable.

### Changed

- **The card of a host** opens beside the table when the window is wide
  enough, over it otherwise (like the card of a device on the map), and closes
  with **×**.
- **Opening a downloaded update closes DuckNote**, after saving: on the Mac the
  disk image opens and the app can be dragged over the old one; on Windows the
  installer or the new `DuckNote.exe` can take its place.

### Fixed

- **Tutti, Attivi, Spenti and Da controllare showed the wrong hosts** on the
  Mac when switching from one to another: the table was refilled while the
  previous button still looked pressed. The filter is now kept apart from the
  buttons.

## [0.0.25] - 2026-11-28

**The map drawn like Vantage, with the real ports and the VPN links; devices
recognised for what they are, and notifications without buttons.**

### Added

- **VPN links show their service.** A VPN link can say what carries it —
  Tailscale, NetBird, NordVPN Meshnet, ZeroTier, Cloudflare, WireGuard,
  OpenVPN, IPsec — and is drawn in the main colour of that service's logo,
  with the logo on the link by the device it reaches (red and dashed only
  when an end is down). Its ends are interfaces (`wg0`, `tailscale0`) and
  light no port; the legend gets one row per service, with its logo.
- **Ports on every device.** Not only switches, routers and firewalls: PCs,
  servers, NAS, access points, printers, cameras can have ports, chosen with
  one click among the usual numbers of their kind or written, plus **SFP**
  cages apart. On a device that counts from zero (Linux's `eth0`), `eth0` is
  the first port.
- **The card of a port.** Resting on a port of a front panel says its number
  and name, state and speed, what is at the other end and its VLANs, with the
  names of their zones.
- **Verifica le porte degli host offline**, in **Impostazioni** (on by
  default): a host that does not answer the ping is knocked on at the common
  ports and at those it had open before being called down, and one that
  accepts or refuses the connection is up. It applies to the analysis, to
  every check and to the monitor.
- **The card of a host says what it was recognised from** (**Riconosciuto
  da**), its model when the device says it, and the services it announces over
  mDNS.

### Changed

- **The map looks like Vantage, almost one to one.** Tabs astride the top edge,
  the coloured top border (red when down), a dashed border without an address,
  real front panels — RJ45 jacks with contacts and link LED, SFP cages, the
  VLAN bars under every port (tall: untagged), port numbers and the name of
  what is at the other end —, cables thick by speed with the speed written by
  the end they reach, no more labels for ports and VLANs (they are on the
  panel and in the colour of the cable). **Reti** and **Legenda** sit at the
  top right; the zoom, **Adatta** and **Modifica mappa** at the bottom left;
  the maps of the note are tabs at the top.
- **Devices are recognised from many clues.** Time-to-live, the maker of the
  network card (the whole IEEE registry is now built in, not two hundred
  lines), ports only some systems open (62078 iPhone and iPad, 135 Windows,
  5555 Android, 8008/8009 Google Cast, 8291 MikroTik, 8123 Home Assistant —
  tried on every host), names, what the device announces over mDNS (the model
  and macOS version of a Mac, Apple TV, HomePod, Chromecast, printers, HomeKit,
  Avahi), SSH, HTTP, SNMP and UPnP banners, WMI. Linux, Android, iPhone, iPad,
  Mac, Raspberry Pi, NAS, TV and console are told apart; with few clues the
  card says only the family.
- **Notifications have no buttons**: a click takes you to what they are about
  (the host, the calendar item, the update), **×** closes them; the **Fatto**
  and **Rimanda** of a reminder are in its right-click menu.

### Fixed

- **On the Mac every host looked like Windows.** .NET reports there the
  time-to-live of the ping it sent (128), not the one of the answer; DuckNote
  now reads the real one from the answer itself.
- A Samba share (a NAS, a Mac, a Linux server) or `xrdp` no longer makes a
  host *Host Windows*.

## [0.0.24] - 2026-11-27

**A map you read at a glance, a Rete page built around what you do, and no
more hosts called down by mistake.**

### Added

- **The map opens to look at.** Clean, without the library and the tools, with
  **Reti** (the zones with their VLAN and subnet, and the VLANs of cables
  outside every zone; a click lights up only that VLAN) and **Legenda** (only
  the kinds of cable the map uses) on the left. **Modifica mappa** (or `E`)
  opens the library, the tools and the editable card; **Fine** goes back. An
  empty map opens ready to draw; in the view, dragging a device moves the view.
- **Every device is a card**, with a tab for the name and the state (**UP**,
  **DOWN**, **?**), the icon of its kind, the model, the address and what is
  known now (response time and system, *non risponde*, the place). Switches,
  routers and firewalls carry their front panel on the map, every port a cable
  names lit in the colour of that cable. Internet is a cloud.
- **Commands in the card of a host**, in **Rete**: **Ricontrolla**; **Apri** ▾
  with its web pages, its shares (Finder, Explorer), SSH on the Mac and Remote
  Desktop on Windows — only what its open ports offer; **Promemoria**; and
  **⋯** to copy the address, **Mostra sulla mappa**, **Gruppi** ▸ and
  **Metti da parte**. The right-click menu of the table has them too.
- **Groups edited in one click**: a pencil next to the chosen group, **Modifica
  un gruppo** ▸ in the group menu for any of them, and from a host **Gruppi** ▸
  to add it to a group, take it out of one that lists it, or start **Nuovo
  gruppo con questo host…**.
- **Animations**: pages arrive in a quick fade (on the Mac the sheet, the map
  and the calendar fade by themselves); the map arrives in a wave from the top
  with its cables behind; the calendar day by day; the hosts of **Rete** in a
  cascade, and those a running scan finds slide in. *Reduce motion* turns them
  off.

### Changed

- **Cables run at right angles**, from side to side of the cards, around the
  other cards and without running over each other; a cable that names a port of
  a switch leaves from that port. Green when a device answers, red and dashed
  when one end is down, in the colour of its VLAN for an access port, light and
  thicker for a trunk, dotted for Internet and VPN, dashed for Wi-Fi, teal for
  fibre. Zone titles stay above the cables.
- **The Rete bar**: **Analizza** becomes **Ferma** while a scan runs (the
  separate stop button is gone); **Host della nota** is now **Controlla la
  nota** (with a group chosen, **Controlla «gruppo»**); the two unlabelled
  icons are one **Esporta** ▾ menu, **Tabella nella nota** or **File CSV…**.
- **Notifications look like the cards of the map**: a tab with what they are
  about (**Rete**, **Promemoria**, **Calendario**, **Aggiornamento**,
  **Errore**) and the time, a coloured line, the icon on its tile.
- **Elimina** in the card of a calendar item, and deleting from the editor,
  always ask first; an item that repeats asks whether to remove only that time
  or all of them.
- The SVG and PNG exports of the map draw the new cards and cables.

### Fixed

- **Hosts that were up no longer turn red during scans.** A host that misses
  one round of pings keeps its state and its details until the end of the
  scan, then is asked again calmly — pings with more patience and, if it had
  open ports, a connection to them — and turns red only if it is silent again.
  Pings go out in steps (the second 300 ms after the first, so it finds the
  ARP entry ready), at most 256 at a time in the whole app, instead of
  hundreds of ICMP sockets at once that lost replies. A ping that fails on this
  computer leaves the host **to check**, not down.
- A host that goes down no longer shows its last response time.
- A full scan no longer wipes names, MAC and ports of a host that missed a
  ping.

## [0.0.23] - 2026-11-27

**In the calendar, a click shows an item; the pencil edits it.**

### Changed

- **A click on an item opens its card, not the editor.** In the month, in the
  list of the day, in the search results and from **Apri** of a reminder, an
  item now opens a card to read: the day and hour of that time, how often it
  repeats, its reminders, the host or device it is linked to (with its state,
  one click opens it) and its notes. A thing to do or a deadline is marked
  **Fatto** from the card. The editor opens only from the pencil (or with `E`);
  **Annulla** and **Salva** come back to the card, `Esc` to the day.

## [0.0.22] - 2026-11-27

**A calendar with reminders, and scans organised in groups.**

### Added

- **Calendario**, a new page. Appointments, things to do, deadlines and notes
  for the day, in a month that starts on Monday, with the chosen day, what is
  late and the next 14 days on the right. Items repeat every day, week, two
  weeks, month, three or six months or year (until a date, if wanted; the 31st
  falls on the last day of shorter months), are dragged to another day, are
  searched, and a deletion can be undone. The calendar is saved inside the
  note, encrypted with it when the vault is on.
- **Reminders while DuckNote is open.** A reminder stays in the corner of the
  window until it is answered — **Fatto** (done), **Rimanda** (in 10 minutes,
  in an hour, tomorrow at 9) or **Apri** (open it) — and if DuckNote is behind
  other windows its Dock icon bounces on the Mac and its taskbar button flashes
  on Windows. No permission and no system notification are needed. When the
  note opens, a summary tells what is on today, what is late and which
  certificates are about to expire; the badge of **Calendario** counts today's
  and late items.
- **Certificate deadlines from the scans.** Every TLS certificate a scan reads
  becomes a deadline of its host, with reminders 30 days, a week and a day
  before (changed, or turned off, under **Certificati**). A renewed
  certificate moves its date at the next scan; **Ignora questo host** leaves
  out hosts that do not matter.
- **Items linked to hosts and devices.** An item can point at a host of
  **Rete** or at a device of the map: it shows its state, and a click opens it.
  **Aggiungi un promemoria** in the right-click menu of **Rete** and
  **Promemoria** in the card of a device start an item already linked — for a
  host with a certificate, a renewal deadline a week before it expires.
- **Scan groups.** Next to **Nota** (the addresses of the sheets and of the
  map), groups of networks, ranges, addresses and names, created and edited
  from the new group menu of **Rete**, with how many addresses they cover and
  the first line written wrong. The menu filters the table by group and the
  second button becomes **Analizza «gruppo»**; **Ricerca** keeps the hosts
  found by a range scan outside every group. Groups are saved inside the note.
- **Monitora**, group by group: the hosts of a monitored group are checked by
  the monitor like those of the note (single addresses at once, the hosts of
  its networks after their first scan); the monitoring card counts them.
- **Groups on the map too.** **Dalla rete**, in the map's library, shows the
  hosts group by group, and **Aggiungi tutti** brings in those of the chosen
  group.

### Changed

- A scan of a range no longer drops the hosts of the groups, and the hosts of
  a monitored group do not get the pencil of the note.
- A device chosen from the calendar opens on its own map, even when another
  map is on screen.
- The web pages of DuckNote (the map and the calendar) are built from one
  folder, `src/DuckNote.Notes/Web`, sharing their buttons, menus and colours.

## [0.0.21] - 2026-11-27

**The map opens on Windows.**

### Fixed

- **On Windows the Mappa page did not load.** Opening it stopped with an error
  about windows that cannot be shown ("Cannot set Visibility to Visible or call
  Show, ShowDialog…") and the map stayed empty. The web view that draws the map
  inside DuckNote's transparent window needs a piece of Windows (the WinRT
  graphics projection, `Microsoft.Windows.SDK.NET`) that the build did not
  include; the executable now carries it, for Windows 10 1809 and later. The
  portable `DuckNote.exe` grows by about 6 MB.
- **A web engine that cannot start no longer stops the window.** If the map's
  engine still fails (an old or reduced Windows, WebView2 Runtime missing), the
  Mappa page says what went wrong and the rest of DuckNote keeps working; the
  map saved in the note is untouched.
- **One error, one dialog.** An error raised while the error dialog was already
  open stacked a second dialog on the first, and the stack ended in the same
  "cannot show a window while it is closing" message. Now only the first one is
  shown.

## [0.0.20] - 2026-11-27

**Updates that do not get stuck on the Mac, and a map that shows what is really there.**

### Fixed

- **A field emptied in the card disappears from the map too.** Clearing the
  speed, the VLAN or a port of a cable left its old label on the map: the
  labels drawn on the map shared a style name with the state chips of the card,
  and that style kept them visible. Every field is checked now — cables (speed,
  VLAN, ports), zones (network, VLAN, name) and devices (address, number of
  ports) — by a new test that empties them one by one.
- **The Mac could not install an update by itself.** From 0.0.18, the update
  to 0.0.19 stopped at "non si e' potuta preparare" without saying why. Now
  every step has a second way — the disk image mounted where macOS chooses if
  it refuses DuckNote's folder, the new app copied into the temporary folder if
  it cannot go next to the old one — and the message says which step failed and
  what macOS answered; the details go to `DuckNote-update/aggiornamento.log` in
  the temporary folder.

### Changed

- **If the update cannot install itself, it opens.** On the Mac the verified
  disk image opens in the Finder (**Apri l'aggiornamento**): drag DuckNote to
  Applications. On Windows the installer opens, or the new `DuckNote.exe` is
  shown in Explorer. Either way nothing is downloaded again, and the copy
  downloaded by DuckNote opens without the **Privacy e sicurezza** detour.
- **Updates are checked every six hours**, not only at startup: a DuckNote
  left open for days updates too. A version that could not be prepared is not
  downloaded again in the same session.
- **Nothing stays highlighted in the sidebar while Rete, Mappa or Impostazioni
  is open.** The open sheet is marked again when you go back to the note.
- **On Windows the map stays open while you visit the other pages.** Once
  opened, the **Mappa** page keeps its web engine running and is only hidden:
  coming back is instant, with the map as it was. If the engine stops on its
  own, it starts again the next time the page is shown.
- **Ready for Apple notarization.** With a Developer ID certificate in the
  repository secrets (see *Building*), the release workflow signs the Mac app
  with the hardened runtime, has Apple notarize the app and the disk image, and
  staples the ticket: the app then opens at the first double click. Without the
  secrets nothing changes.

## [0.0.19] - 2026-11-26

**The network map: draw the network next to the note, and every device shows its state.**

### Added

- **Mappa, a canvas for the network as it is cabled.** A new page under
  **Rete**, on Windows and on the Mac: devices of 14 kinds (Internet,
  firewall, router, switch, access point, server, NAS, PC, laptop, phone,
  printer, camera, IoT, other), cables and zones. Devices are dragged from the
  library or from **Dalla rete** — the hosts DuckNote already knows, which
  arrive with their name, address, MAC, vendor and the kind of device the scan
  recognised; **Aggiungi tutti** brings in all those missing, each into the
  zone of its subnet. A note can hold several maps.
- **The devices of the map are checked like the addresses of the sheets.**
  Green up, red down, grey never checked; a cable to a device that is down
  turns red and dashed. The monitor pings them with the hosts of the sheets,
  and they count in the **Rete** badges. The sidebar shows how many devices
  are drawn.
- **Cables with ports, speed and VLANs.** Copper, fibre, Wi-Fi, VPN and WAN,
  each drawn its own way; the speed sets the thickness; the port at each end
  and the VLANs (`10,20,30-35`, `trunk`) are labelled on the cable. Labels
  never cover each other or the devices: each finds the first free place along
  its cable, then beside it, tied to it by a dotted thread when it has to stand
  aside. Two cables between the same devices run side by side.
- **Switches show their front panel.** With a number of ports, the card of a
  switch, router or firewall draws them, filled where a cable names them
  (`Gi1/0/12` is port 12; fibre uplinks are counted apart).
- **Zones for the subnets**, with network, VLAN and colour; moving a zone
  moves its devices. A **VLAN** filter, a search, **Disponi** (lays the
  network out from Internet down), align and distribute, snapping with guide
  lines, copy and paste with cables, undo and redo.
- **Export** to PNG, SVG and two CSV files: the device inventory and the cable
  list.
- The map lives inside the note file (`mappa.json`), so with encryption on it
  is in the vault with everything else, and it is wiped from the page when the
  note locks. The map page loads nothing from the network.

### Changed

- **The note file keeps what it does not know.** Entries written by a newer
  version are carried over unchanged when this one saves, instead of being
  dropped. (Versions before 0.0.19 do not know the map and leave it out when
  they save.)
- On Windows the map runs in Microsoft Edge WebView2, part of Windows 10 and
  11, in private mode; its working files stay in
  `%LOCALAPPDATA%\duck\DuckNote\WebView2`, and **Cancella tutto...** removes
  them with the rest. Without WebView2 the map page says what to install.
- The README is rewritten, with screenshots of the real application taken on a
  demo note.

## [0.0.18] - 2026-11-26

DuckNote updates itself, on Windows and on the Mac.

### Added

- **Updates from GitHub, by themselves.** A few seconds after startup DuckNote
  asks GitHub for the latest release (`api.github.com`, anonymous). If it is
  newer, it downloads the file for this installation — the portable exe, the
  installer, or the disk image for this Mac — keeps it only if its SHA-256
  matches `SHA256SUMS.txt` of the same release, and installs it when DuckNote
  closes, with the note already saved; **Riavvia e aggiorna** in the
  notification does it at once and reopens the app.
  - Portable exe: the running file moves aside as `DuckNote.exe.old` (removed
    at the next start) and the new one takes its place; on any error the old
    one goes back.
  - Installed copy: the new installer runs silently in the same mode as the
    existing installation (`/RELAUNCH=1` reopens DuckNote afterwards).
  - Mac: the new `DuckNote.app` is copied out of the disk image next to the old
    one, its signature checked, and swapped in once DuckNote has quit. A copy
    opened from the disk image or in a read-only folder shows the release page.
  - **Impostazioni › Sistema › Aggiornamenti** turns the check off, shows the
    state and checks on demand.

### Changed

- Avalonia's build tools no longer send build statistics: the release
  workflow and `packaging/macos/build-app.sh` set `AVALONIA_TELEMETRY_OPTOUT`.

Copies older than 0.0.18 do not update themselves: 0.0.18 is installed once by
hand, the next versions arrive on their own.

## [0.0.17] - 2026-11-26

The Mac window buttons find their place in DuckNote's title strip.

### Changed

- **Close, minimise and zoom sit in the title strip on the Mac**: centred in
  its 46 points and aligned with the sidebar button, instead of hugging the top
  edge as in a standard 28-point title bar. They are placed through AppKit, as
  Electron's `trafficLightPosition` does, and put back after every resize and
  after leaving full screen.
- **Full screen gives the space back**: when macOS hides the window buttons,
  the buttons at the top slide left to take their place, and slide back right
  when the window leaves full screen.

## [0.0.16] - 2026-11-26

The Mac version gets its click animations back, a new icon and a disk image
with a window of its own.

### Changed

- **Buttons answer the click again on the Mac.** Pressed, a button shrinks to
  95% in 110 ms and springs back on release in 520 ms; the segmented controls
  (the Rete filters, the Impostazioni tabs, the theme) slide an orange pill
  under the choice; the switches, the waiting ring and the day/night fade are
  drawn by DuckNote itself. They follow the curves of the Windows version,
  written by hand, instead of the toolkit's ready-made animations.
- **A new Mac icon**: the duck in front of a plain white tile.
- **The disk image opens on a window of its own**: ducks and the skulls of the
  author's GitHub profile around the edges, and an orange arrow from DuckNote
  to the Applicazioni folder (`packaging/macos/make_dmg_background.py`, laid
  out by dmgbuild).

## [0.0.15] - 2026-11-26

DuckNote on the Mac, and a fix for addresses written one after another.

### Added

- **A macOS application** (`src/DuckNote.Desktop`), for Apple Silicon and
  Intel: the interface rebuilt on Avalonia 12, the sheet a native web view
  (WKWebView) running a ProseMirror editor built for DuckNote. Pages, address
  colouring, Rete with the host card, Impostazioni and the Cassaforte wizard
  work as on Windows and read and write the same files: a note or a
  `store.bin` written by one version opens on the other (drawings excepted:
  Windows ink shows as a placeholder on the Mac, a Mac drawing shows empty on
  Windows, and both are kept until drawn again). The menu bar has
  Nota, Modifica and Vista; copy and paste in the sheet go through the
  Modifica menu, as Cocoa expects.
- **macOS packaging**: `packaging/macos/build-app.sh` builds `DuckNote.app`
  (Info.plist with the local network permission text, icon, ad-hoc
  signature) and a disk image per architecture; the release workflow builds
  them on a Mac runner and publishes them with the Windows files.
- The sheet format is readable without WPF: `DuckNote.Notes` reads and writes
  the sheets of `note.xaml` (FlowDocument XAML) and converts them to and from
  the editor's document, so both applications share one file format.

### Fixed

- **Addresses written one after another are all checked.** A host that
  appeared while another analysis was running (typically the one written just
  before) was dropped by the "new host" timer and waited for the next
  monitoring round, or forever with monitoring off; the periodic check also
  skipped the last address while the cursor was still next to it. Both
  applications now retry as soon as the running analysis ends, and monitor
  every address already in the table.
- The scan summary counted the up hosts of the whole table against the hosts
  of the last round ("3 host attivi su 1").

## [0.0.14] - 2026-11-19

Found by running the application and driving it with a simulated keyboard and
mouse, then fixed one by one.

### Changed

- **All the room to the sheet.** The formatting bar moved into the title strip
  of the window and the status strip at the bottom is gone: the sheet starts
  right under the title strip and ends at the bottom edge. The last event
  appears at the bottom left, stays long enough to be read and leaves (sooner
  if you go on typing).
- **The sidebar hides.** `F9`, `Ctrl+\` or the button next to the traffic
  lights slide it away and the sheet takes the whole window; hidden, it peeks
  over the sheet when the mouse rests on the left edge, and `Ctrl+Shift+F`
  brings it up with the cursor in the search. The choice is remembered. Every
  passage is animated and can be interrupted halfway; the note is laid out
  again once, not at every frame, and the right edge of the page stays still
  while the left one follows the sidebar.
- **Title and margins scroll with the text**: the title of the page is written
  at the top of the sheet and scrolls away with it, so the whole height is for
  the text; the line you write on keeps air below it instead of sticking to the
  edge, and Ctrl+Home shows the title again. Zooming enlarges the text, not the
  margins.
- A dot next to the version tells whether the note is saved (orange: changes
  waiting, green: on disk). The **Impostazioni** gear, pressed again, goes back
  to the page you were on; while the note is locked it is hidden, like the
  padlock.
- **Releases are built by GitHub Actions**: both files are compiled on Windows
  from the published source, and every release carries `SHA256SUMS.txt`.

### Fixed

- **Lists keep their shape at the edges.** Backspace at the start of a list
  item, a title, a quote or a code line removes the formatting instead of
  gluing the line to the one above with a stray bullet; Del at the end of a
  line joins the next one without its mark; the cursor does not enter the mark;
  numbered lists renumber from 1 when an item is added, removed or moved, and
  Shift+Enter in the middle of an item splits it into two.
- **Marks stop at the word.** Bold, colour and links applied to a selection
  leave out the spaces at its end, as in Word; *Togli la formattazione* works
  with nothing selected (the word under the cursor); `---` and Enter draw a
  separator.
- **No formatting the bar cannot show.** The text control's own shortcuts for
  superscript and subscript, font size, right and justified alignment, indents
  and line spacing, and the Ins key that switches to overwriting, changed the
  text in ways no button could display or undo. They are now inert;
  `Ctrl+Shift+L` and `Ctrl+Shift+N` do what they do in Word (bullet list,
  normal text) and Ctrl with `+` zooms on every keyboard.

- **Typing fast no longer scrambles the text.** The editor inserts typed
  characters a moment later, in batches; Enter, the Space that formats and the
  shortcuts acted at once, so a line break could land before the last letters
  typed. They now wait for the pending characters first.
- **Addresses written one under the other are all formatted.** Only the line
  under the cursor used to be repainted: lines left with Enter, or pasted, stayed
  plain. Every line touched by an edit is now repainted, and the line just left
  is finished at once.
- **Pasting many lines formats all of them**, the last one included; text pasted
  from outside (browser, Word, Excel) comes in as plain text with the note's
  style, text copied from DuckNote keeps titles, lists and marks.
- **Undo works again.** Colouring an address used to wipe the undo history;
  colour changes no longer touch the document, repainting is one step that
  Ctrl+Z skips, and Ctrl+Shift+Z redoes as well as Ctrl+Y.
- **The window no longer stops during a scan.** The scan ran partly on the
  interface thread and read the ARP table behind a lock with a blocking call: a
  slow `arp` could hang everything. The whole scan now runs on worker threads,
  the ARP table is read in the background with a time limit, WMI and DNS
  lookups are capped so they cannot use up every thread.
- **A host that answers is no longer shown as "Errore"** because a secondary
  probe failed; an error in the check itself counts as *da verificare*, not
  *spento*, in the dot, the counters and the note.
- **Saving does not interrupt writing**: only the sheets that changed are
  re-read, and compressing, encrypting and writing happen on another thread
  (the note, the last scan, the hosts set aside).
- **Long notes stay fluid**: counters and the address list are recomputed when
  you pause, not at every key or scan result; scan updates are grouped; pages
  that are not on screen do not refresh.
- **Rete**: columns use the whole table (addresses were cut), cells show the full
  text in a tooltip, the notification no longer covers *Analizza* (it appears at
  the bottom right), the card does not repeat the IP twice.
- **A new sheet takes the cursor** after you name it, and the sidebar highlights
  the sheet that is open; a new line no longer leaves a gap after Ctrl+A, Del.
- **Find shows the match**: an accent frame over the current occurrence.
- The *Forgiatura* indicator stops before an error message; Enter confirms a
  settings field; Esc closes the user menu; keyboard focus is an accent ring
  instead of the dotted rectangle; `- [ ]` makes a checkbox.

## [0.0.13] - 2026-10-23

**A new window, built from scratch on the Duck design kit.** Same features, same file formats: notes, containers and
`settings.json` written by earlier versions open as they were.

### Changed

- **Shell**: macOS-style window with traffic lights; at the top right the
  version, a padlock (lock now, or set up encryption), the **Impostazioni**
  gear and day/night, all the same size. Themes crossfade and can follow
  Windows live; toasts, illustrated headers and empty states, ducks swimming
  behind the pages.
- **Sidebar**: the duck with *DuckNote*; the current user (full Windows name,
  `utente su PC`, one of 26 ducks dressed up in a funny way chosen by the first
  letter of the name, a badge with the vault state). A click on the user opens
  a menu: lock the note or quit, or — without encryption — set it up.
  **Rete** with hosts down in red and up in green; then the **Fogli**, each on
  a tile of its own colour with its H1/H2 titles always at hand, a search and
  a + above them, and opening/closing animated; at the bottom the monitoring
  card with the button that checks the hosts in the sheets.
- **The sheet takes the whole window** and looks like paper: the title written
  on it renames it; words, page, last save, zoom and encryption under it.
- **The formatting bar comes from one table** (`NotesPage.Toolbar.cs`): toggles
  stay pressed where the cursor is, disabled commands are greyed out, tooltips
  carry name and shortcut, nothing wraps (the rest goes into ⋯), Alt+F10
  reaches it from the keyboard. New shortcuts (Word/Docs where they exist),
  text colour, and Markdown-style starts (`# `, `- `, `1. `, `[] `, `> `,
  ```` ``` ````). With no selection a mark applies to the word under the cursor.
- **Enter starts a clean line**, without title, list, quote, code, bold or
  colour; **Shift+Enter** keeps the formatting (next list item, next code
  line, same title).
- **Right-click** on a table, a separator, a code block or a quote deletes it;
  hosts set aside come back from the right-click menu of the sheet and of the
  Rete table.
- **Analisi and Host are one page, Rete**: table on the left with a coloured
  dot (green online, orange to check, red offline), the IP and the name; the
  card of the selected host on the right; filters by state and by origin
  (*Tutti, Nota, Ricerca*), search and the hosts set aside in one row above.
- **Full analysis once per start**: after it, the monitor and new checks only
  ping and keep names, MAC, ports and the rest; a host that comes back on is
  analysed again in full. A new range removes only the rows outside it;
  **Host della nota** keeps only the hosts written in the note.
- **Automatic scans are quiet**: no *Analisi finita* toast for the monitor or
  freshly written addresses.
- **Impostazioni** in tabs (*Aspetto, Nota, Scansione, Raccolta, Cassaforte,
  Sistema*), groups in two columns, every row with the text on the left and the
  control on the right, applied as you change them. **Cassaforte** is one of
  the tabs: a three-step wizard, then state, auto-lock, *Blocca adesso*,
  *Cambia password* and *Togli la cifratura*.
- **Unlocking** covers the whole window in one colour and shows a plain loading
  spinner while the key is derived.
- **The editor was rewritten** with the same behaviour: code blocks coloured by
  language, real tables, links, drawings, images and charts the text wraps
  around, addresses coloured by state.
- Logic that needs no window moved to `DuckNote.Notes`, with 49 tests: address
  recognition, code colouring, charts, the note file, the sheet tree, the table
  filter and CSV, settings.

### Removed

- The PowerShell original (`_old/`), editor settings (`.vscode/`) and the
  screenshots of the old interface (`docs/`) are no longer in the repository.

### Added

- **Host table: filter by state** (*Tutti, Attivi, Spenti, Da controllare*) and
  **search by field** (`ip:` `nome:` `mac:` `porta:` `os:` ...). `porta:22`
  wants port 22, not 2222.
- **CSV export** of what the table shows, with semicolons and a BOM so Excel in
  Italian opens it as is. Cells starting with `=`, `+`, `-` or `@` are escaped:
  a network banner cannot become a formula.
- **Send to the note**: the rows shown become a table in the open page.
- **Zoom**: Ctrl+wheel, Ctrl+plus, Ctrl+minus, Ctrl+0.
- **The last scan is kept** (`lastscan.json`, or inside the vault) and comes
  back at the next start, so states are there before the first check.
- **IEEE vendor list download** from Settings, kept in `oui.txt`.
- `Ctrl+K` for links, `Ctrl+Shift+V` to paste plain text.

### Fixed

- **The data folder is `%APPDATA%\duck\DuckNote`**, next to the other duck
  apps; the old `%APPDATA%\DuckNote` is moved there at the first start (if the
  move fails, the old folder keeps being used rather than starting empty).
- **The Rete table shows what a range scan finds**: it keeps its own list,
  rebuilt from the filters, and scan results always reach it on the interface
  thread.
- **A range scan no longer loses its rows when the note changes.** A row found
  by range is not tied to the note; only rows born from an address written in
  the note follow it.
- **`note.xaml.bak` is refreshed at most every 15 minutes**, as documented,
  instead of at every save, which made it a copy of the last few seconds.
- **Colours read from a saved note follow the theme.** Saving to XAML writes
  colours as fixed values; they are recognised on reading and tied back to the
  theme, so text written by day stays readable at night.
- **The background ducks follow the theme** and stop while you type.
- **Settings showed the wrong theme with *follow the system* on**, and Save then
  wrote `light`.
- **`settings.json` and `note.xaml` are written beside and moved into place**:
  an interruption leaves the previous file, not a truncated one.
- `SecretKey` called `kernel32`/`crypt32` unconditionally, so the vault tests
  could not run anywhere but Windows.

## [0.0.12] - 2026-10-16

### Added

- **A code block is coloured by the language it speaks.** Five roles instead of
  one flat grey: the words the language keeps for itself, text between quotes,
  numbers, comments, and the names of functions — a name up against an open
  bracket, called or declared, which for a reader is the same thing.

  Nothing says which language it is. There are no fences any more, so it is
  guessed from the signs a language leaves lying around — a `def `, an `fn `, a
  `$name`, a `SELECT`: C#, Python, JavaScript, Rust, PowerShell, SQL and shell.
  When the signs are not enough the answer is *no language*, and the block stays
  as it was: colouring at random is worse than not colouring.

  Open a comment and leave it open and the next line carries on in it; a quote
  left open does not, because a line being typed always has one and it must not
  tint the whole block. Inside a block an address is code, not a host.

  Measured in the real window, because repainting a paragraph is exactly how a
  caret gets lost: typing a letter in the middle of a block repaints it and the
  caret stays after the letter. It did jump a line at first — a line break is
  crossed in two steps and counting both skips a line.

### Changed

- **The separation line takes exactly one line, and leaves you on a new one.**
  It used to take a line and a bit — 23 against a text line's 18 — and the caret
  landed at the start of whatever was written below, so you carried on inside
  that text. The rule now goes on the line right under the one you are writing,
  what was below stays untouched, and you carry on on a line of its own beneath
  it. Measured: a band of 18 against a text line of 18.

### Fixed

- **An address you had just written stayed grey.** Writing `nb.zaick.net` put a
  row in the host table as *mai controllato* and then **nothing checked it** —
  the first look came from the monitor, up to a minute later. The whole chain
  was sound (measured end to end: the name is recognised, resolves to
  57.131.13.192, answers in 9 ms with TTL 54, three ports open, and the table
  row goes green); what was missing was anyone asking. A new address is now
  checked on its own 1.6 s after you stop typing, which is also why it waits:
  `nb.zaick.ne` is as valid a name as its continuation, and is not worth
  looking up.

  FQDN recognition was measured on twelve shapes while hunting for this, since
  it was the first suspect: long names, many labels, hyphens, mixed case, a
  trailing dot, `.museum`, punycode, a port suffix, inside a URL. All correct —
  and an email address is still not a host.

- **There was no way out of a code block.** Enter added a line to the block,
  always, so once inside you stayed inside. Enter on an empty line at the end of
  the block now closes it and leaves you on a normal line below — the usual way
  a block ends — and the empty line that asked for it is not kept. Shift+Enter
  still adds a line without leaving. A block emptied this way does not stay
  behind as a frame around nothing.

- **A separation line cut straight through an image.** A paragraph's border is
  drawn across its whole width, floating frames included, so a rule beside an
  image sliced it in half. The rule now clears floating frames and passes below
  them, where a separation means something. Measured: the line at y=185 against
  a frame ending at y=183.

- **Clicking the text while renaming a page saved the name.** The click reached
  the sidebar row, the row took the keyboard focus, the field lost it, and
  losing focus is what commits.

  There is one rule now, and it turns on where you click. **On the title text**
  the click stops in the field and behaves like text: the caret goes where you
  clicked, a double-click selects it all. **Anywhere else** — the sidebar row
  included — means you are done, and the name is saved.

  Both halves are measured: the click inside the field is stopped and the field
  stays open with the half-written name intact, and moving the focus to the row
  closes it with the page named as typed. Finding this took understanding why
  the harness could not reproduce it before — **a synthetic event raised on a
  control template's child is not routed to the templated parent**, so the
  simulated click never reached the handler that was supposed to stop it.

  Losing the focus was the only thing that committed the name, and a click does
  not always move the focus. A click anywhere in the window now commits it
  directly, and the menu entry says **Modifica titolo** — it edits a title, it
  does not set one for the first time.

- **An address was turned into a host half-way through typing it.** Writing
  `nb.zaick.net` goes through `nb.zaick`, which is a perfectly good name: it was
  coloured, scanned and listed under your fingers, and the row for the address
  you actually meant arrived next to it. The address under the caret is now
  still a word being written: it becomes a host when the caret leaves it — a
  space, Enter, a click elsewhere — or **five seconds after the last key**,
  because stopping is also a way of finishing.

- **An address was coloured in half.** `welcome.zaick` went grey as a host and
  the `.net` typed after it stayed white, two looks for one address. The painter
  read one text run at a time, and the letters you type after a dressed address
  are born in a *new* run: nothing ever put the two back together again, so the
  address stayed cut where you had paused. It now reads a **stretch** of the
  line — adjacent pieces dressed alike — because an address is a word of the
  line, not a word of a piece of the line. It goes grey whole, then green or
  red whole.

  Measured in the real window, typing through the keyboard's own door: stop at
  `welcome.zaick` and it is a host; carry on with `.net` and the whole thing is
  text again, in one piece; stop again and the whole `welcome.zaick.net` is the
  host. The harness used to insert text straight into the run under the caret,
  which is not what typing does — that is why it had never seen this.

  An address does keep its colour when the caret merely sits in front of it: it
  arrives there from outside, by a click or an arrow key, and is not writing.

- **The row for the address you had just written was torn out of the table, so
  it never went green or red.** The rule about the word under the caret had
  leaked into two places it had no business in. The table was *pruned* with the list that hides that word, so
  the row born five seconds after you stopped typing was thrown away one tick
  later, and the scan result with it. And the first check *filtered* its
  candidates with the same list, so the one address you had just written —
  the one with the caret still on it — was the only one never looked up: it
  waited for the monitor's sweep, up to a minute away.

  The rule belongs to adding a row and to colouring the text. Removing a row
  and deciding what to check both read the note as it is written, caret or no
  caret. Measured with the address typed at the end of a line and the caret
  left on it: the piece is painted with the *reachable* brush and the table
  row reads `Online`.

- **Deleting an address left its row in the table.** The table is a mirror of
  what the notes say, and a row that outlives the text speaks of a host that is
  not there any more. Rows born from a note now follow their note: delete the
  address and the row goes, while rows you scanned by range stay, because
  nothing in a note was claiming them.

- **Repainting counted as writing.** Each scan result recolours the addresses in
  the text, and WPF reports that as an edit like any other. Two clocks were
  listening: the one that waits five seconds of silence never got there while a
  scan was running, and the one that saves four seconds after an edit kept
  firing — a save every four seconds, for ever, each save feeding the next,
  since taking the frames out of the document to save them is also an edit.
  Neither repainting nor saving is writing now. Measured by counting the ticks
  that arrive: one, where there were none.

## [0.0.11] - 2026-10-13

### Removed

- **The Markdown layer is gone.** Formatting was reported as a nightmare, and
  the nightmare had one source: a parser running on every keystroke. It read the
  line under the caret, decided whether a marker had closed, and rewrote the
  line — replacing the text runs the caret was sitting in. Every caret jump,
  every swallowed character, every marker that fired when it should not have
  come from there. The toolbar buttons never went through it; they already
  styled the selection directly.

  So the parser is deleted — `MarkdownRenderer`, `InputRules` and `LineParser`,
  three files and the live-formatting setting with them. What is left only
  *dresses* a paragraph into a look (`Dresser`), and the live formatter now does
  two things: colour addresses and keep custody of the caret while it does.
  Asterisks, backticks and `#` are ordinary characters now. Notes written under
  the old rules open exactly as they were — the markers were never stored.

### Added

- **Drawings, images and charts inside the text.** The last three buttons in the
  bar put a framed box where the caret is, and the bottom edge of the frame
  drags to set its height.

  - A **drawing** is an ink sheet: six colours, three nib widths, an eraser.
    Its paper and ink do not follow the theme, because a sketch made in the
    dark theme has to stay legible in the light one.
  - An **image** comes from a file, or from Ctrl+V. Pasting an image used to
    produce an `InlineUIContainer`, which does not survive being saved: the
    picture would have disappeared on reopening. The paste is intercepted and
    becomes a frame instead.
  - A **chart** is built from a few typed lines — `gateway 3`, one per line,
    with `tipo:` choosing bars, line or pie and `titolo:` naming it. It stays
    text, so a wrong number is corrected rather than redrawn, and the dialog
    shows the chart live beside what you type. Colours come from the theme.

  How it is stored was settled by measurement, not by preference. A
  `BlockUIContainer` does **not** survive `TextRange.Save` — it comes back as an
  empty paragraph, which would mean losing a drawing in silence. A
  `Hyperlink.NavigateUri` does survive. So on screen a frame is a live control,
  and on disk it is a placeholder carrying `ducknote://riquadro/<id>` with its
  kind and height, while the bytes sit beside the page in the note container:
  ink as strokes, an image as its original bytes, a chart as its text. The swap
  is reversible and puts **the same** frames back, so a save while you are
  drawing does not interrupt you. A frame whose bytes are missing says so in the
  text rather than appearing as an empty box.

### Changed

- **A frame is as wide as it needs to be, and text wraps around it.** Drawings,
  images and charts used to take the whole column. Each now floats at the left
  of the line at its own width, and the text flows past it **line after line**,
  Enter included — a new paragraph beside a frame starts beside it too, and the
  text returns to full width once the frame ends. Measured: a 300×180 frame with
  three lines of text beside it, and a following paragraph starting at x=314
  against a frame ending at x=306.

  Two things had to be right for that. A floater anchored in a paragraph that
  **already has text** does not make it wrap: it settles on the next line and
  the words stay above it, which is what "I can't write beside the image" was —
  measured, the typed word landed at x=72 while the frame spanned 39 to 399. So
  a frame takes a line of its own when the caret's line has words in it, and
  frames always go at the **head** of their line, before any text.

  Each frame has a grip on its bottom edge for height and one on its right edge
  for width, and **the width stops at the page**: dragging 5000 px out lands on
  684 in a 684 px line, because past that the frame would hang off the page and
  the text would have nowhere left to wrap.
- **Two frames next to each other share the line.** Put a second one beside the
  first and they split the column evenly, tops aligned. Measured: 405 px each,
  both at the same height. Two things had to be true for that: they have to live
  in the **same paragraph** — in separate paragraphs each is anchored to its own
  line and they come out at different heights, which is what made them look
  crooked — and the line's usable width has to be asked of the control that
  scrolls the document rather than guessed by subtracting pixels from the
  window, leaving a few spare because a line filled to the last pixel wraps.
- **A page's title is set by hand, from the right-click menu.** It used to be
  guessed from the first large heading in the text, which meant a page renamed
  itself as you wrote. *Imposta titolo* is now the only way in, and a page with
  no name is *Senza titolo*.
- **Large headings are mapped in the structure.** The tree shows `#` headings
  under their page and `##` headings under the `#` that precedes them; an `##`
  with no `#` before it stays directly under the page. A heading written in the
  text is a heading of the text, and now appears as one instead of being
  silently promoted to the page's name.
- The chart's numbers button is a purple dot showing three small bars, matching
  the red dot that removes the frame.

### Fixed

- **Text typed on a new list item came out grey.** Press a list button, press
  Enter, type: the first line was right and everything after it was grey in a
  monospaced font. The caret was left immediately after the list marker, and a
  caret inherits the formatting of the run it sits in — that grey belongs to the
  bullet, not to what you are about to write. The pending formatting is now set
  explicitly where a marker is involved, which is what WPF applies to the next
  character typed.
- **A link written from the dialog lost its last letter** — "il sito" came out
  as "il sit". Finding the end of freshly inserted text by counting characters
  is off by one, because entering a run counts as a step; the run is now built
  and placed as an object, so there is nothing to count.
- **A selected frame disappeared under the selection veil.** Selecting text
  that spans a drawing or a chart put a translucent accent layer over it, so the
  thing you were about to look at was the thing you could no longer see.
  Measured: the drawing's paper went from `#F7F8FA` to `#BB9971` the moment the
  selection covered it. The veil is an **adorner** — it renders above the
  element and its children by construction, and a `Floater` does not escape it
  either (measured: veiled the same). The only lever WPF offers is
  `SelectionOpacity`, so that is the lever: when the selection takes in a frame
  the veil goes off and the frames say for themselves that they are selected,
  with an accent ring. Selecting plain text keeps the veil it always had.

- **The separation line had all its space on one side.** A paragraph's border is
  the last thing drawn in it, so padding could only ever put space *above* the
  line, leaving it glued to the text below — measured 30 px above, 10 below. The
  line's breathing now lives in its margins, which is the one paragraph in the
  note allowed to have any, and `Flatten` leaves it alone. Measured after:
  13 above, 10 below, the 3 px being the descent of the glyphs above it. It also
  no longer leaves a spare empty line behind it: if there is already a line to
  put the caret in, it goes there.

- **Turning a ticked checkbox into another kind of list kept its grey.** A done
  checkbox is the only look that paints the *text* rather than the paragraph —
  grey and struck through, on the runs. Undressing a paragraph did not take that
  off, so converting ticked rows to a bullet list left them grey while the first
  row stayed normal. Measured by rendering: rows at `#5F6369` against `#8E8E92`.
  Now undressing removes what ticking painted.

- **The chart's bars hung below their baseline, and the labels landed on top of
  them.** The bars were drawn down to the bottom of the plot while the baseline
  sits 18 px higher, which is exactly where the category labels go — so grey
  text ended up over green, blue and orange. One baseline is now computed once
  and everything measures from it, bars and line points included, and the labels
  took the full-contrast ink. The pie's legend is centred beside the pie and
  ellipsised instead of running off the frame.

- **A frame in the note broke the editor with a cascade of error dialogs.**
  Pressing the pencil or the chart button and waiting for the autosave filled
  the screen with error windows. The cause was not in the drawing or the chart:
  removing a UIElement from a live `RichTextBox` makes WPF build an undo record,
  and to build it **it hands the element to `XamlWriter`**. `InsetBox` carried a
  public `Func<string, string?>`; XamlWriter refuses generic types, the
  exception escaped while the text container was mid-edit, and from then on
  every layout pass threw again — forever.

  Measured, in this order: a *null* property of that type serialises fine, a
  *filled* one throws, and `[DesignerSerializationVisibility(Hidden)]` makes it
  pass. So the frame's two non-saved properties are hidden from serialisation,
  which is what they always were in meaning. `ChartView.Plan` turned out not to
  need it — a sabotage with the attribute removed left the harness green — so it
  does not carry one: every guard in the code is a guard some sabotage proves
  necessary.

  The gap in the tests is worth naming: the insets harness worked on *detached*
  documents, where there is no undo stack and the fault cannot appear. The new
  harness opens the real window, presses the real buttons and waits for the
  autosave — that is where it reproduced, 1296 red checks' worth.

- **The toolbar did not fit.** 28 buttons wanted 962 px in 883, so it scrolled
  sideways and the last three — the new drawing, image and chart — were the ones
  off the edge. The five table commands now live under one **Tabella** menu:
  they are a family, and four of them only mean anything with the caret inside a
  table. 24 buttons on one row, nothing cut off, nothing to drag. The row also
  wraps instead of clipping if the window is made genuinely narrow.

- **The caret in the find box sat where the text was not.** Measured: caret at
  x=21 while the placeholder started at x=10. The field template applied
  `Padding` as the content host's margin, and the TextBox inset its text by
  `Padding` again — the same nine pixels twice. One is enough: the caret is now
  at 12, next to the writing. Every field in the app was affected.

- **The link button did nothing without a selection.** It wrote "select the
  text to link" in the status line at the bottom of the window, which is not
  something anyone notices. Now the dialog opens either way: with a selection
  the text is shown and read-only, without one it is a field to type, and
  accepting writes the link where the caret is.

### Changed

- The button that removes a frame is the same red dot that closes a window,
  showing its cross when the pointer is on it, instead of the word *togli*.
- One walk through the document instead of two. `NoteDocument.Deep` descends
  lists, tables and sections once, and everything that looks for paragraphs,
  frames or a block's siblings filters that.
- Locking now zeroes the bytes of every frame along with the rest.

## [0.0.10] - 2026-10-11

The version is pinned here on purpose: work accumulates under 0.0.10 until there
is a reason to cut a new one. Four more numbers were minted during one day of
work and then withdrawn — this entry is the whole of it, newest first, with the
earlier rounds of the same day kept as sections rather than as versions.

### Fixed

- **The caret jumped to the start of the line after typing an address.** Write
  an IP or a domain name, press space, and the cursor was at column zero. Nothing
  to do with the space: 180 ms after the keystroke the live formatter repaints
  the line, and colouring an address means **replacing the runs it sits in** —
  the original run is removed and copies are inserted around the address. The
  caret was inside that run, so it was lost, and WPF put it back at the start.
  Measured: the offset went from 23 to 0, and only on lines that contain an
  address — a line without one came through untouched, which is exactly what you
  reported.

  The caret's character offset in the line is now taken before the repaint and
  put back after. The two halves — measuring an offset and finding the position
  for one — walk the text runs the same way, from one shared pair of functions,
  so they cannot drift apart. The input rules already had their own copy of that
  walk; they use the shared one now.

- **Addresses deleted from the note left their rows behind.** `SyncNoteHosts`
  only ever added: typing an address created a pending row, deleting it left the
  row in the host table and in the sidebar for good. The note's addresses are now
  pruned as well as added — but only the rows that were **never checked**. A row
  carrying a real result is scan history and stays, whether or not the note still
  mentions it.

### Security

Asked for, and the review found more than it was asked about.

- **No single-instance guard.** Two DuckNote processes could run at once, each
  with its own vault session writing the same `store.bin` — last writer wins,
  and a torn write is one explanation for the corrupted container the readme
  tells you to restore from `.bak`. Worse for the lock: **locking one instance
  left the other open and readable**, which defeats the point. A lock file in
  the data folder, opened without sharing and deleted on close, now refuses the
  second copy. It is keyed to the data folder rather than to the machine, so two
  instances on two different `DUCKNOTE_HOME` folders are still allowed — they
  share nothing.

  The first attempt used a named mutex, and the harness caught it: a mutex is
  re-entrant for the thread that owns it, so a second claim inside one process
  succeeded and one release left it held.

- **Only the open page was discarded on lock.** `Editor.Document` was replaced
  with an empty one, but the note is a collection: every other page's plaintext
  stayed in memory, fully formed. Locking now empties every page and drops the
  collection.

- **The monitor kept scanning while locked.** The lock stopped the save and
  format timers but not the periodic host check, so a locked DuckNote went on
  probing the network on a timer, reading hosts out of the note still held in
  memory. The lock now stops the monitor, stops the idle timer, cancels a scan
  in flight, and empties the host table and the set-aside list. Unlocking puts
  them back from the vault.

- **Child windows stayed up.** The host card was closed, but a settings or link
  dialog open when the idle timer fired would sit on top of the veil. Every
  owned window is closed on lock.

- **The set-aside hosts were written in plaintext.** `IgnoredHosts` went into
  `settings.json` outside the container — a list of exactly the addresses you
  care about, next to a vault whose whole point is that nothing is written in
  clear. The vault has had an unused `Private` section since the port; the list
  goes there now when the container is open, and a plaintext list left by an
  earlier build is moved in and blanked on first run.

What the review found already correct: the password never leaves a
`SecureString` in the UI, the bytes derived from it are zeroed in `finally`, the
Argon2id output is zeroed, the key-encryption key is zeroed after `Unlock`, the
pending key is zeroed on both commit and dispose, and vault sections are zeroed
when replaced or cleared. The password fields are now also cleared when the gate
window closes by any path, not only on the paths that already did it.

### Changed

- **Every open and close of a branch animates, and the stagger adapts.** The
  animation was there and could not fire: `SyncNodes` keeps the `SideNode`
  instances already in the list and copies values onto them, while
  `Outline.Build` makes fresh ones each pass — so the node arriving at the toggle
  belonged to an older generation and its `Children` were not the objects in the
  list. `ContainerFromItem` returned null for every one of them and the cascade
  had nothing to animate. Rows are found by page and kind now, against the list
  itself, with no instance identity involved. The delay between rows is
  `min(28 ms, 190 ms / rows)`, so three sections cascade and thirty still finish
  in under a fifth of a second.

- **Faster scanning, and more hosts at once.** The ping attempts went out one
  after another, so a silent host cost `attempts × timeout` — two seconds each,
  which is what a /24 sweep spends most of its time on. They go out together
  now: one timeout, whatever the count. With that out of the way the host
  concurrency default rose from 64 to 256, which is only safe with a ceiling on
  sockets: 34 ports × 256 hosts would ask Windows for more ephemeral ports than
  it has. A budget shared by the whole scan now caps TCP connects in flight
  (default 900), and both numbers are in the settings, with the reason written
  next to them.

- **The app opens on the note, with the structure in the sidebar.** It opened on
  the host list. The saved `SidebarMode` was written on close and never read by
  anyone, so it is gone rather than left looking meaningful.

### Verified

Six new tests in the scan suite: the socket budget hands out exactly its
budget, makes the next taker wait, is not widened by a double release, gives up
on cancellation, and never exceeds itself under 200 concurrent takers; and the
ping attempts measured against the clock, which fails if they are sequential
again. 132 tests pass.

In the harness: a note of two pages with a password written in it, held by
reference from outside, must come back empty after the lock — blocks gone, text
gone, the word itself gone; the host table and the set-aside list empty; and the
single-instance guard refusing the second claim and allowing one again after
release.

For the caret: the offset measured before and after a repaint, on four kinds of
line — after an IPv4, after a domain name, with text following the address, and
on a line with no address at all, which must come through untouched. And with the
caret in the middle of a line rather than at its end. For the pruning: an address
removed from the note loses its row, writing it again brings it back, and a row
carrying a real result survives being pruned.

Thirty-two sabotages, all caught — but four were worthless until the tests or the
sabotages themselves were fixed. One was stopped by the compiler before the
harness ran. One produced invalid XAML, so the harness failed on a parse error
instead of on the assertion. The page-wiping check read `book.Pages`, which is
empty by then, so it passed whether or not the documents were cleared. And the
instance-guard sabotage opened the lock file without share-delete, which
`DeleteOnClose` refuses anyway — it was proving the wrong thing. A sabotage that
fails for the wrong reason is the same as a sabotage that was not caught.

### Earlier the same day: the tree animation and the host card

- **The tree would not animate on opening at all.** The first cause was the
  template: the sidebar recycles its containers, and a recycled container does
  not raise `Loaded` again, so the entrance trigger fired when the list was first
  built and never on an expand. Driving it from code uncovered the second cause,
  the stale nodes above. Both are gone, and the `Loaded` trigger with them — the
  whole list already animates when the sidebar switches mode, and leaving the
  trigger in place made the two fight over the same properties.

- **"Mostra dettagli" no longer drags you to the network view.** It switched tab
  before opening the card. The card is its own window beside the main one, so
  there was never a reason to leave the note you were reading.

An animation needs frames, and the harness renders none, so what it checks is
the mechanism the animation hangs from: the translate transform the code looks
up by name inside the row template, for a page row and for a section row. Rename
it and the glide silently stops happening — the sabotage proves the check
catches exactly that. Twenty-four sabotages, all caught.

The cascade itself, and the tab staying where it is, are a few lines each and
were read, not measured.

### Earlier: the sidebar, two notches

**Two notches on yesterday's sidebar.**

#### Changed

- **Two more pixels between a page's icon and its name.** The sheet sat 3 px from
  the title; it sits 5 px away now. The tree step went 26 → 28 with it, because
  the step has to equal the page toggle plus the icon or a section's title stops
  lining up with its page's — the alignment check measures that through the
  layout, so widening the gap alone would have failed it.

- **The accent bar on the left of a selected row is gone.** The selection is one
  surface: a soft accent fill and an accent-dark label. One state, one signal.
  Both sidebar modes lose it together — they share the template.

#### Verified

The harness now reads the gap between the icon's right edge and the label's left
edge through the rendered layout, and the bar's absence by name. Twenty-three
sabotages, all caught.

Two of them were not worth anything until rewritten. One still pointed at the
transform of the bar that had just been removed, so it could never apply. The
other injected the bar back as a sibling placed before `Grid.RenderTransform`,
which is invalid XAML: the harness failed on a parse error instead of on the
assertion — caught, but for the wrong reason, which is the same as not caught.
Wrapping the presenter and the bar in a Grid makes it valid, and the assertion
fails on its own merits.

### Earlier: the sidebar, redrawn

**The structure sidebar, redrawn.** A page now carries a page.

#### Added

- **Pages wear a sheet icon.** A small outlined page with a folded corner sits
  before every page name, and nothing sits before a heading: the two kinds of row
  are told apart at a glance instead of by reading their weight. The icon follows
  the row's state — grey normally, accent when the row is selected — and the page
  you are reading keeps it in the accent colour with a heavier stroke. That
  replaces the accent dot that used to sit at the far right of the row: a page's
  own icon saying "you are here" beats a dot at the other end of the line.

#### Changed

- **The selected row was three signals for one state.** A soft orange fill, an
  orange border *and* a bar that popped in at the left, all at once, on a row 18
  or 25 px tall — which is what made it look like a dialog from 2012. It is one
  surface now: a soft accent fill with a 7 px radius, **no border**, the label
  turning accent-dark, and a 2.5 px rounded bar that **grows into place** with a
  slight overshoot instead of appearing. The bar sits in the item's own gutter, 4
  px outside the fill, so it no longer collides with the tree lines of a heading.
  Hover stays what it was: a barely-there neutral fill.

- **One template for both sidebar modes.** The structure rows and the host rows
  had the same visuals written twice, which is how one of them ended up modern
  and the other dated. There is one `PickedRow` template now, and both styles
  point at it.

- **A section's title lines up with its page's.** The sheet icon takes 12 px in
  front of a page name, which would have pushed page titles right of their own
  sections — undoing the fix from the round before. The page toggle narrowed from
18 to 14 px so
  that toggle plus icon is exactly the tree step, 26: a page title and the titles
  under it now start at the same x, with the elbow pointing at the heading from 4
  px away.

#### Verified

Measured, not reasoned about this time. The harness builds the real
`MainWindow`, takes `BranchRow` and `BranchItem` out of its resources, puts a
page and a heading through a real ListBox in a shown window, and reads the
rendered tree: the page shows the sheet and the heading does not, the open page's
icon is the accent brush itself, the unselected row is transparent with no
border, the selected row's fill is the accent wash with the border still absent,
the label turns accent-dark, and the bar's transform starts at a quarter height
so it has somewhere to grow from.

**And the alignment is measured through the layout**, by transforming each
label's origin into the list's coordinates and comparing: page title and section
title must start within 0.6 px of each other. Narrowing the tree step back to 13
fails that check — which is what it is for, and what the previous release could
only claim.

Twenty-one sabotages, all caught. One did not apply on the first run: the
replacement text spanned two lines written with `\n` against a CRLF file, the
same mismatch that corrupted the sources in 0.0.9. Anchored on a single line it
applies, and the border coming back is caught twice.

### Earlier: six things that looked wrong

**Six things that looked wrong.** Not broken this time — misplaced, misshaped or
the wrong colour.

#### Added

- **Right-click an address and open its card.** *Mostra dettagli* joins *Analizza
  adesso* on an IP or a domain name in the note: it adds the host to the table if
  it is not there yet, switches to the network view, selects the row and opens the
  side panel on it. An address set aside says so instead, rather than opening an
  empty card.

#### Changed

- **A section's title now sits where its line points.** A heading left room for a
  fold toggle it can never have — only pages hold sections — so every title was
  pushed 15 px right of its own connector, with a void in between. The toggle's
  place is now kept only for pages, and the tree step widened from 13 to 26 so a
  section's text lands just past its parent's, not before it. The elbow stops 4 px
  short of the text, which is a tree line pointing at a label rather than a gap.

- **The network table has no horizontal scrollbar.** Four columns were a fixed
  width and the rest had minimums adding up to 790 px, so a narrow window grew a
  scrollbar. All but the status dot are proportional now, with minimums that fit
  in half the space, cells trim with an ellipsis, and horizontal scrolling is off.

- **The settings window is laid out, not stacked.** Eight cards of rows at four
  different label widths and five different margins became one grammar: a header,
  a card, rows of a fixed label and a fixed field, and **a divider between every
  row**. Papere moved out of *Aspetto* into their own card, security sits above
  the scan details because it is what people come for, and the probes are under
  one heading that says what they are for. Out went the *Motore parallelo di
  PowerShell 7* checkbox: forced on, disabled, unchangeable — a leftover of an era
  that ended two versions ago.

- **An address set aside reads as ordinary text.** It kept its colour and its
  monospaced font, which said "I am watching this" about something deliberately
  not watched. It now loses both the moment it is set aside — the note repaints
  under your eyes — and takes them back when the host does. A note opened with
  hosts already set aside never marks them at all.

- **The host card is coloured by state.** It was always the same dark orange.
  Green when the host answers, red when it does not, orange when it has never
  been checked, with a dot next to the title in the same tone. The tint is a 12%
  wash, not a fill, so the title and the subtitle keep the label colour and stay
  readable in both themes.

#### Verified

The harness grew three groups. **Set aside:** the address is recognised, green
because it answers, monospaced; set aside it keeps its text but takes the plain
colour and loses the monospace, with nothing left marked as a host; taken back it
is coloured again; and a document rendered from scratch while it is set aside
never marks it. **Tone:** every rank maps to the colour the request asked for,
every token exists in both palettes, and every wash is transparent enough
(alpha < 0x60) that text over it stays legible. **Windows:** the host card, the
link dialog and the settings window are each constructed and filled in both
themes — the settings window was rewritten whole, and a window that throws on
open is the one defect a build cannot catch.

Sixteen sabotages, all caught. Two of them were worthless on the first run: with
the set-aside predicate stubbed out the *compiler* stopped the build before the
harness ran, because an unread primary-constructor parameter is an error here.
Rewritten to read the parameter and ask it the wrong question, they fail the way
a real defect would — 3 and 1 red checks instead of none.

### Earlier: eight things that did not work

**Eight things that did not work.** Three of them were dead on arrival — menu
entries wired to nothing — and the worst one locked you out of your own note.

#### Fixed

- **The unlock button stopped responding after the second lock.** You could
  type the password and press Enter, but the button was dead to the mouse. Two
  flags are turned off while the vault is being opened — the form's hit-testing
  and the button's own enabled state — and the screen that shows the lock reset
  neither. After the first successful unlock they stayed off for good. The veil
  now has one place that puts it back on stage, and the lock screen goes through
  it instead of repeating half of it.

- **The checkboxes were not clickable.** Every click was thrown away by a guard
  asking for the character under the pointer with snapping switched off, which
  returns nothing even dead centre on the box — measured. With snapping on, the
  position arrives; whether it counts is now decided by where it falls inside
  the marker, not by which run it landed in, so it keeps working after an
  address splits the line into several runs. The box and the space left of it
  toggle; the text does not.

- **Pressing Enter left too much space.** A paragraph's default margin in WPF is
  `Auto`, not zero, and six of the eight places that make one took the default:
  the new line after Enter, the separator and the line after it, the lines a code
  block unfolds into, a fresh page, an empty document. Only the two that said
  `Margin = 0` were tight. There is now one factory, so the mistake has nowhere
  left to happen, and notes already carrying automatic margins are flattened the
  first time they open.

- **The host panel lagged behind the window while dragging.** Moving the window
  only restarted a 90 ms timer, so the panel did not follow — it jumped to the
  end of each pause. It now follows every move, and the timer keeps doing what it
  was for, which is letting the ducks settle. The panel also stops rewriting its
  own height on every move: that forced a layout pass and was the jerk itself.

- **"Non analizzare" did nothing, and never appeared on an address in the note.**
  No item of either context menu was connected to anything. A host set aside is
  now dropped from the table, kept out of future scans — single hosts, ranges and
  the monitor alike — and written into the settings so it survives a restart. The
  list's menu names the host it will set aside and lists the ones already aside,
  each clickable to take it back.

- **"Analizza adesso" appeared on any selected text and did nothing.** It now
  appears only when the right-click lands on an IP or a domain name — found by
  the same reader that colours addresses in the note, so the two can never
  disagree — and it adds that host to the table before scanning it, without
  clearing the rows already there. "Copia indirizzo" names the address too, and
  cut, copy, paste, paste-without-format and select-all, equally unwired, now
  work.

- **A link had nowhere to keep its address.** `[testo](indirizzo)` rendered as
  underlined text with the address in a tooltip, and a tooltip does not survive
  the note being saved — nor does `Tag` — so the address was lost on reopening.
  A real `Hyperlink` with its `NavigateUri` does survive, measured both ways. The
  link button now opens a window in the same dress as the others: the selected
  text on one side, the address to write or correct on the other, and a way to
  take the link off that leaves the text behind. Without a scheme, `https://` is
  added; an address that is not http, https or mailto is refused, in the dialog
  and again before anything is opened. Ctrl+click opens it.

- **The find bar opened and found nothing.** It was a full-width strip with two
  fields and no search behind them. It is now a small panel over the top right of
  the note, sliding down as it appears: type and it jumps to the first match and
  counts them, Enter and the arrows walk them, F3 and Shift+F3 too, Esc closes,
  Ctrl+F opens it on whatever is selected. Matches are found across runs, so a
  word half in bold is still one word. Replace moved behind a toggle, so the bar
  stays small when all you want is to find something.

#### Verified

A harness drives the real editor, the real scan session and the real commands
without opening a window. Margins: every one of the six paths that make a
paragraph, plus repairing a note that already has automatic ones and not
repairing it twice. Checkboxes: a hit on the box, a miss in the middle of the
line, a miss on the first letter of the text, and the state flipping back and
forth. Search: counting with and without regard for case, stepping forward and
wrapping round, stepping back from the first to the last, a word that is not
there, replacing one and replacing all, and a match spanning two runs. Links:
the address tidied, a bad scheme refused, a link made from a selection, read
back after a save with its text, found again under a real mouse click and when
the caret lands at its edge, edited, and taken off leaving the sentence whole.
Hosts: set aside and the row goes, set aside twice does nothing, taken back and
the row returns, the name matched whatever its case, and the ones read from the
settings staying out.

Each was checked against sabotaged code before being trusted: the automatic
margin put back gave 8 failures, the click target widened by one character 1,
case folded always 1, the search not wrapping 2, any scheme allowed 1, the link
not looked for around the position 1, the set-aside row left in place 4, and a
set-aside host let back into the queue 2.

The first run of that pass let the widened click target through: the test
clicked at the end of the line, far from the boundary it was supposed to defend.
The boundary is the first letter of the text, and that is what it clicks now.

Two fixes are not in the harness, because both live in a window that has to
exist: the unlock button and the panel following the drag. The first is a reset
of two flags in one method, the second one call moved out of a timer.

## [0.0.9] - 2026-10-07

**The note stops being its own source.** Markdown goes in and formatting comes
out; the note holds pages with names you choose; and the structure is a tree you
can fold.

It is where the tables already went in 0.0.8, and it works for the same reason:
the note is saved as XAML, so styles, borders and backgrounds survive being
closed and reopened. A paragraph's `Tag` does not — measured — so the look of a
line **is** its state, and nothing has to be kept in sync.

#### The markers are gone

Write `**così**` and you get **così**: the asterisks said how to read it and
their job is done. Up to 0.0.8 they stayed in the text, dimmed, and the note was
its own source. Now the document holds the formatting and Markdown is the way
in.

- **A code block is one block.** It was three paragraphs — a fence, the text, a
  fence. Now it is a single paragraph whose lines are separated by internal line
  breaks, shaded and monospaced, with no fence in sight. Enter inside it adds a
  line to the block instead of breaking it in two; the button pressed again
  dissolves it back into ordinary lines.
- **A separator is a line.** No dashes left at all — the cut is the paragraph's
  own border.
- **A bullet is a bullet** (`●`), a checkbox is a checkbox (`☐` / `☑`), a
  heading is just bigger. The markers that produced them are consumed.
- **The buttons set styles, not syntax.** Bold on three lines puts bold on three
  lines; there is no `**` that has to open and close inside a line, so nothing
  refuses a multi-line selection. Underline and strikethrough now coexist.
- **Enter knows where it is**: a line in a code block, the next item of a list,
  the end of the list on an empty item, an ordinary line after a heading.
- **`2 * 3 * 4` keeps its asterisks.** A marker with a space against it from the
  inside is not a marker — without that rule, turning markers into styles would
  eat arithmetic and never give it back.
- **Addresses are coloured without redrawing the line.** The old way rebuilt a
  paragraph from its text on every keystroke, which is exactly what would now
  destroy its formatting. Address runs are found and split in place, keeping
  whatever they were wearing: an address inside bold text stays bold.
- **Old notes convert themselves on first open**, once. The note as it was stays
  in `note.xaml.bak`, which saving always writes first, and tables are not
  flattened by the conversion.

#### Pages

One note was one document; now it is a collection of them.

- **A page is named by the `#` heading it opens with.** A page starting with
  `# Spesa` is called Spesa. The `+` button in the sidebar makes a page;
  right-click renames it, and the name is written into a field on its own row in
  the structure — a dialog for three words would be more work for whoever writes
  and whoever reads the code. From then on the name you typed wins, even if the
  heading changes under it.
- **Right-click removes a page**, except the last: a note without pages is not a
  note.
- **All pages live in one block of bytes**: a zip with one entry per page, and an
  index holding their order and their names, one line each. The vault keeps the
  note as a single blob, so the pages had to fit inside it — and a zip is a
  format that already exists, opens with any archive tool, and needed no parser
  of its own. An index line without a name still loads: that page simply has
  none.
- **A note from before becomes the first page**, rewritten in the new shape on
  first open.
- **Addresses are collected from every page**, not only the open one, so the host
  list and the network table cover the whole note.

#### The structure is a tree

Pages are the roots, and under each one are **its `##` sections** — nothing
else. The first level is already the page's name and does not repeat under
itself; the third is detail inside a section, and in the structure it would only
be noise. Two levels, read at a glance.

- **Lines show what leads where.** Not indentation, not one guide: proper tree
  lines. Each row draws its own piece — a vertical for every ancestor that still
  has siblings below, an elbow into its own entry, the tail under the elbow when
  someone follows, and the start of the trunk towards its children — and from
  one row to the next they meet. A page has no elbow, because it hangs from
  nothing, but it does lower the trunk towards its headings.
- **Opening and closing are animated.** A row that appears slides in from the
  left and fades up; closing a branch fades its rows out before they go. The
  transform lives inside the row's template, not in a setter on the style: a
  setter would hand one transform to every row, and animating one would animate
  all of them.
- **The toggles tell pages from headings.** A page's is filled and larger, in
  the accent colour; a heading's is a thin chevron. Opening a page and opening a
  heading are not the same act and should not look like it. Both are as wide as
  a finger now, not as wide as a character.
- **The rows are tighter.** Out went the coloured dot, which meant host state
  and nothing here, and the second line of small print under every page. A page
  row is 25 px and reads as a section title; a heading row is 18 and reads
  smaller but still reads.
- **The open page carries one accent dot**, and a count appears only when a
  search found the word in a page's body.
- **Pressing a page takes you back to the top of it**, onto its title, even when
  it was already the open one — which is the whole point of pressing it again.
  Pressing a row that is already selected raises no selection event, so the
  press itself is watched; the fold toggle and the rename field are left out of
  that, since pressing them does not mean wanting to go anywhere.
- **Searching looks everywhere.** The filter matches a page's name, its
  headings, and the text inside it. Searching is for finding, not for filtering
  names.

#### Also

- **The `H1`, `H2` and `H3` buttons scale like the headings they make** — 15,
  12.5 and 10.5 — and sit on one baseline. Centred one by one, three different
  sizes read as crooked; the toolbar button template now takes its content
  alignment from outside instead of hardcoding centre.
- **The sources carry no comments.** 544 lines came out of 21 files. What they
  explained — the WPF traps, the measurements behind each decision — is in this
  changelog, where it is readable by someone who is not already inside the code,
  and in the history of this file.

#### Fixed

- **A converted note was converted again at every open.** The check read the
  text alone, and on a numbered list the preview is `1. voce` — character for
  character the Markdown marker. It now also asks what the line already is: a
  line already dressed has no markers left to consume.

#### Verified

Measured end to end on a note written in the old format and opened by the real
executable, with `DUCKNOTE_HOME` pointed at a scratch folder:

| | before | after |
|---|---|---|
| markers in the visible text | `**`×2 `~~`×2 `==`×2 `` ` ``×8 `](`×1 `# `×2 | none |
| preview glyphs | none | ● ☐ ☑ |
| paragraphs with a background (code blocks) | 0 | 1 |
| internal line breaks | 0 | 1 |
| tables | 1 | 1 |
| note on disk | 4582 bytes of raw XAML | a 1571-byte archive |

Second open converts nothing. That second open is what found the re-conversion
bug — and the probe that found it also showed that three earlier runs had not
been failing at all: the first-start vault prompt is modal, and killing the
process while it waits means the note is never loaded. Worth writing down,
because it looked exactly like a broken save.

Three harnesses drive the rest without opening a window. **Formatting:** eleven
kinds of markup read back marker-free, every line kind identified by its look,
the XAML round-trip preserving text and look together, input rules applying on
close and leaving unclosed markers and arithmetic alone, all seven style buttons
and all six line buttons across a three-line selection, Enter in each of its
four situations, an address inside bold text keeping its weight. **Pages:**
names chosen, guessed and cleaned of control characters; three pages saved and
reread with their order, ids, names, text and formatting intact; a single old
note turned into one page; bytes that are neither, refused without taking
anything down; the last page refusing to be removed. **Tree:** a page named by
the `#` it opens with, only its `##` sections listed — a `###` and a second `#`
both absent, and no section ever holding children — the right rail width and row
height per kind, the toggle only where there are children and its place held
where there are none, pages and sections carrying different toggles, the open
page marked, folding a page taking what is shown from 5 rows to 3, the connector
tail present on a row with siblings below and absent on the last of a row, a
page without sections drawing no lines at all, and searching by section, by
name, by body text with its count, by nothing, and ignoring case.

Each harness was checked against sabotaged code before being trusted: markers
kept gave 8 failures, fence detection disabled 12, nesting flattened 3, the page
name dropped from the index 3, the connector tail removed 1, and every heading
level let back into the structure 8.

That last one passed at first, and the check was wrong rather than the code: it
looked for a vertical anywhere in the row and found the one going down to the
children. Made exact, it failed for a second reason — the harness formatted
`19,5` with a comma while the geometry is written `19.5` with a point, which is
exactly why the geometry is formatted culture-invariant and not with the
ambient culture.

Taking the comments out was held to the same standard. The tool reads C# through
Roslyn, so a `//` inside a string or an URL is not a comment, and it refuses to
write a file whose token sequence changed — removing a comment cannot change a
token. Its first run corrupted the sources: the cut mask was indexed on the
original text while the lines were counted on a copy with the line endings
normalised, so every CRLF shifted the cuts by one, cumulatively, and
`Models.SideNode` became `Models.SideNo`. The trap file had been LF-only. With
the normalisation done once and the guard in place, that same sabotage is
refused instead of written, the LF and CRLF copies of a trap file come out
identical, and over the whole repository the diff is 545 removals against a
single addition — a `#pragma` line that lost its trailing comment.

## [0.0.8] - 2026-10-07

#### Fixed

- **Live formatting stopped after the first line.** `FormatAll` walked the
  document with a lazy enumerator and redrew as it went — and redrawing a line
  changes the document, which kills the enumerator. The exception was caught by
  an empty `catch` wrapped around the whole loop, so everything past line one
  was left unformatted and nothing said so.

  This is why a table looked like rows of text: the command built the table and
  asked for a redraw that never happened. The list is now taken before anything
  is touched, and a line that refuses no longer stops the others.

- **Every formatting button now applies to the whole selection.** Bold, italic,
  underline, strikethrough, highlight, inline code and link used to refuse —
  *"select text inside a single line"*. Headings, quote, bullet, numbered and
  checkbox ignored the selection entirely and changed only the caret's line.
  Clear refused too.

  Markers wrap each line on its own: `**` does not cross a line ending, so a
  bold opened on one line and closed on another would not be bold. The line
  prefix stays outside the markers — `- **voce**`, not `**- voce**` — because a
  prefix inside markers stops being a prefix.

- **A prefix now replaces the one already there.** The strip pattern knew only
  `#` and `>`, so pressing bullet on a numbered line produced `- 1. testo`. One
  pattern now covers headings, quotes, bullets, numbers and checkboxes.

- **A table is now a table.** The buttons inserted three lines of pipe
  characters and left them as text: the note showed `| Colonna | Colonna |`,
  not a grid. They now build a real `Table` in the document — a header row with
  its own background and weight, one-pixel borders that never double up,
  padded cells.

  This was possible all along and nobody had used it: the note is saved as
  XAML, so a table survives being closed and reopened exactly like bold does.
  Two brushes for it, `TableLine` and `TableHeader`, had been sitting in
  `EditorBrushes` unused since the port.

#### Changed

- **A separator line looks like a separator.** It used to render as three grey
  minus signs. The cut is now drawn by the paragraph's own border, edge to
  edge, with the dashes still in the text — small and dim, like every other
  marker this note shows rather than hides.
- **A code block shades its body**, not just its two fence lines: inside the
  fence the text is monospaced on the code background, and no Markdown is
  looked for — a `*` in code is a `*`.
- **`[testo](indirizzo)` renders as a link.** The link button has always
  produced that shape and the view had no idea what it was, so it showed as
  plain text. The label now reads as a link and the address stays visible and
  dim.
- **List and number markers are dimmed** like every other marker. They were the
  only ones still the colour of the text.
- **The numbered list counts.** Pressing it on five lines gave five `1. `;
  they are now numbered 1 to 5. Blank lines inside a selection are left alone —
  a list has no item made of nothing.
- **The code fence surrounds the selection**, instead of taking the caret's
  line and pushing it inside a new block.
- **Rows and columns move around the caret**, not at the end of the block: the
  new row goes under the one you are in, the new column beside the one you are
  in, and what you remove is what you are in. Deleting the header is still
  refused — it and nothing else names the columns.
- **Markdown already written is recovered, not abandoned.** With the caret in a
  block of pipe lines, the table button converts that block instead of adding
  another table: cells keep their text, and the row of dashes does not become a
  row — in the text it separated the header from the body, and now the header
  does that itself.
- **A table cannot be born inside a table.** With the caret in a cell the
  button refuses and says so, rather than nesting a grid in a cell.

#### Verified

Two harnesses build the real editor, press the buttons and read the document
back.

**Tables:** a new table has two columns and two rows with its header shaded and
bordered, it survives the XAML round-trip with its text and its background,
add/remove row and column land on the right counts, deleting the header is
refused with a reason, and a three-line Markdown block becomes a three-row
table with `Host`/`Stato` as its header and the dashes gone.

**Formatting:** all seven marker buttons pressed on a three-line selection wrap
all three and unwrap them when pressed again; all five prefix buttons do the
same; a prefix replaces the one already there across five differently prefixed
lines; the numbered list counts 1, 2, 3; a selection dragged to the start of the
following line does not take it; after a command the selection is still on the
lines it touched, so the next button finds them; the code fence lands around the
selection and shades the body; the separator draws a border and loses it when
the line stops being a separator; and every style is read back off the document
— size, weight, slant, decorations, backgrounds, monospace, marker colour.

Both harnesses were checked against sabotaged code before being trusted: with
`Fresh()` building three columns the table harness failed on three counts, and
with `Change` touching only the first row the formatting harness failed on
thirty-five, naming each.

#### Known

`An_open_port_is_found_and_named` still fails intermittently when both test
projects run at once, and passes on its own — the socket flake documented in
0.0.4, untouched by this release.

## [0.0.7] - 2026-10-07

#### Added

- **Tables.** The five table buttons did nothing at all. They now insert a
  Markdown table and add or remove its rows and columns. Tables here are text,
  not objects, so adding a column means rewriting every row of the block — and
  knowing where the block starts and ends, which is wherever the unbroken run of
  lines beginning with a pipe does.

  Deleting the header row is refused: it and the dashes underneath are what hold
  the table together, and removing them would leave rows that are no longer
  anything.

- **Code block** and **horizontal rule**, which were also unwired. The fence
  goes on lines of its own — a code block does not open halfway through a line.

- **The find button** opens and closes the search bar. The fields in it still do
  not search; the button at least opens what it promises.

#### Changed

- **Scanning the note's hosts no longer jumps to the network view.** Whoever
  presses that button from the note wants the addresses there checked, not to be
  taken somewhere else: the colours change under their eyes, in the text. The
  network view still opens when the scan starts from there, where the result is
  the table.

#### Verified

Every button on the format bar was pressed in a harness and checked for an
actual change to the note — in the context where it makes sense: clearing wants
formatted text, redo wants something undone first, table commands want the caret
inside a table. All 25 do something. The one that does not is the header-row
delete, which refuses on purpose and says so in the status bar.

## [0.0.6] - 2026-10-05

#### Removed

- **The grid behind the note.** A tiled pattern of faint lines with an orange
  one every 160 px, drawn under the editor since the PowerShell days. It read as
  graph paper, which the note is not. The backdrop is now plain.

  The two brushes it used — `GridMinor` and `GridMajor` — went with it, from the
  window resources and from both palettes: a colour nothing paints with is a
  colour someone has to wonder about later.

## [0.0.5] - 2026-10-05

Three fixes on the animations, and the documentation the repository was missing.

#### Fixed

- **Picking a heading in Struttura now goes somewhere.** It did nothing at all:
  the guard that routes sidebar clicks asked for an address, and a heading has
  none, so it was dropped before it could do anything. It now scrolls the note
  to that line, travelling rather than jumping.
- **The ducks no longer stutter.** The first two attempts made it worse — tying
  the motion to the frame took jank from 0.4% to 14%, taking layout out of the
  loop made it worse still. Measuring the time *inside* the step showed it costs
  0.0 ms: it was never our code. Turning the ducks off on the same window told
  the real story (12.8% janky with them on, 0.0% off), and the cause was drawing
  twenty-two 512×512 rectangles with an opacity mask, shrunk to size by a
  transform — the compositor pays for the declared size, not the visible one.
  They are now born the size they are shown at: 1.1% jank.
- **The loading rings no longer crowd the line beneath them** on the key screen.
  Same defect already fixed under the lock veil: while working, rings and duck
  grow by half, but the scale is a render transform and layout cannot see it —
  the box was 132 tall while the circle took 168.

#### Added

- A `CHANGELOG.md`, which this repository did not have.
- The README now mentions what the application already did and the page did not
  say: scrolling to a heading, and the ducks behind the editor.

#### Known

The scanner tests touch real sockets and fail intermittently — on this code and
on 0.0.4 alike, verified by cloning and running them. Widening the timeouts did
not help: the loopback packet does not arrive late, sometimes it does not
arrive. Those changes were reverted rather than left in, because a test made
slower to fail is still a test that fails.

## [0.0.4] - 2026-09-26

**Rewritten in C# on .NET 10.** Up to 0.0.3 DuckNote was a single PowerShell
script, 10,143 lines of it. The interface is the same one — the XAML was carried
over unchanged — and containers written by 0.0.3 still open: a compatibility
suite opens fixtures generated by the old script on every build.

The script had reached the point where every new feature cost more than it was
worth: two scan engines to support both PowerShell 5.1 and 7, Argon2id written
in a language without unsigned 64-bit arithmetic, and nothing that could be
tested without opening the window.

#### Added

- **126 tests**, running headless in about a second. `DuckNote.Core` and
  `DuckNote.Scan` have no reference to WPF, which is what makes them possible.
- **Host card** docked to the side of the window, with everything a scan
  collected in sections. It follows the window, switches side when it runs out
  of room, and closes when the same host is clicked again.
- **Addresses from the note appear in the network table** as *mai controllato*,
  waiting, so the sidebar and the table say the same thing.
- **Picking a heading in Struttura scrolls the note to it**, travelling rather
  than jumping.
- **`DUCKNOTE_HOME`** moves the data folder, for keeping a note and its
  container on a USB stick next to the executable.
- **An installer** (Inno Setup), alongside the portable executable.
- **A wrong password is shown, not written**: the screen shakes, the field and
  its label flash red, the rings change colour and speed up, and what was typed
  erases itself. No dialog to dismiss.
- **The padlock is always in the toolbar**, open when the note has no key:
  whoever declined encryption at first start can still turn it on.

#### Changed

- One scan engine instead of two: `SemaphoreSlim`, `Channel` and
  `IAsyncEnumerable`.
- One self-contained executable instead of a launcher that extracted a script,
  put a BOM back and checked its hash.
- Auto-lock now defaults to **15 minutes**, was 30.
- Every surface shares one glass material, and the window has no light border.

#### Fixed

- **Closing the key screen no longer opens the note.** The cross and *Piu'
  tardi* used to mean the same thing; whoever gave up at the first screen got
  the note anyway.
- **Containers with impossible KDF costs are refused** instead of killing the
  open with an exception. The header is in the clear and nothing covers it with
  a MAC, so a tampered file could declare a terabyte of memory.
- **Passwords read from the input boxes are disposed.** `SecurePassword` hands
  out a fresh copy on every read; the strength meter was taking one per
  keystroke and leaving them all to the garbage collector.
- **The ducks no longer stutter.** They were drawn as 512×512 rectangles with a
  mask, shrunk to size by a transform — and the compositor pays for the declared
  size, not the visible one. Measured: 12.8% of frames janky with ducks on,
  0.0% with them off, 1.1% after the fix.
- The loading rings no longer overlap the line beneath them, on the key screen
  and under the lock veil.
- The lock veil closes the host card, and carries its own close and minimise
  buttons: it covers the title bar, so without them a locked window could not
  be closed.
- A scan that fails no longer takes the window down with it, and an unexpected
  error saves the note before leaving.

#### Known

The scanner tests touch real sockets and fail intermittently on a busy machine.
It is the test harness that is unreliable, not the scanner.

#### Not ported yet

Visible in the interface but without code behind them: table filter and search,
the status dropdown, CSV export, sending results into the note, find and
replace, tables in the editor, zoom, right-click menus.

---

Releases up to 0.0.3 belong to the PowerShell era and are not in this
repository's history.
