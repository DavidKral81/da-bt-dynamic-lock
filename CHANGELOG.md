# Changelog

What changed between releases, newest first. Format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); the project uses
[Semantic Versioning](https://semver.org/).

The version lives in one place per program, and everything else reads it:
`app-2.0/App/AppInfo.cs` for the Windows application and its installer, and
`phone/build.ps1` for the phone app (numbered on its own since 2.0). Change it
there and nowhere else.

## Unreleased

- **Shortening the silence before locking no longer locks at once.** Cut
  below the silence already measured, the new time locked the screen that
  instant, with no countdown. After any change of that time the silence is
  now measured again from zero, and the log says so.
- **The cards in the settings window are the same width on every page.**
  Each page used to size itself to its own content, so the cards came out a
  little wider or narrower at every switch of page. The width is now set in
  one place for all pages, and the picture run (`--screenshot`) reports pages
  that differ.
- **The installer window is no longer a pixel short at 150 % display scale.**
  Its height was taken from the content measured before the window was on
  screen, which came out 1 DIP less than the content laid out there. The
  window now grows to the laid-out height whenever that is taller.
- **A maximised window no longer counts as "running full screen".** On a
  monitor without a task bar a maximised window covers the whole monitor,
  and the full-screen safeguard held the lock off with nobody at the desk.
  Only a window without a resizable frame counts now - a video, a game or a
  browser switched to full screen.
- **The log says when a safeguard starts holding the lock off, and which.**
  Until now only its end was written down. For the full-screen safeguard it
  also says which check saw the full screen: Windows itself, or the window in
  front measured against its monitor (with that window's class name).
- **The log says when watching stops, and why**: switched off, paused (and for
  how long), or connected to a saved Wi-Fi network (never which one). Until now
  only the return to watching was written down, so a computer that did not lock
  on a saved network left nothing in the log to explain it.

## 2.0.2 — 30 Nov 2026

- **No more crash on a click on the tray icon after days of running.** The
  program unpacks itself into the temporary folder at start, and temp cleanup
  could delete those files while it ran; the next settings window then took the
  app down. The app now holds those files for as long as it runs, so cleanup
  leaves them alone. `tools/check_extracted_files.ps1` plays the cleanup against
  a built program.
- **An error on a background thread is written to the log** before the app
  goes down. Before, a crash after start-up left no line at all.
- **A crash the app cannot write down itself reaches the log at the next
  start.** A crash inside the window toolkit ends the app before it can write
  anything; Windows records it in its own Application log, and the next start
  copies that record into the log (time, error code, module, process), once.
  `tools/check_crash_logged.ps1` crashes a built program and checks it.
- **A setting that could not be saved is now reported** with a notification,
  not only in the log. Before, the switch moved, nothing said otherwise, and
  the old value was back after the next start.
- **The settings window no longer freezes while the settings file is held**
  by another program. Saving runs in the background, so waiting out an
  antivirus scan or a sync client no longer stops the window for up to two
  seconds per change. Only a held file is waited out; a full disk is reported
  at once. The stand-in file written beside the settings is waited out too.
- **No "phone has not been heard" warning on a saved Wi-Fi network or during
  a pause.** Nothing is being watched there, so the warning that watching does
  not work was untrue. Off that network or after the pause, the warning comes
  as before after the set time without a signal. The guards for someone at
  the keyboard or a full-screen app keep it.
- **The log no longer carries the user's name.** Error messages name whole
  paths, and most of the app's files sit under the user's profile; every line
  now writes that folder as `%USERPROFILE%`. The log is what gets attached to
  a bug report.
- **The phone build looks for its tools in
  `%LOCALAPPDATA%\da-bt-dynamic-lock-build\android-tools`** instead of a
  folder next to the project, so the ~700 MB toolchain stays out of a folder
  that is synced to the cloud. Building only; the apps are unchanged.

## 2.0.1 — 27 Oct 2026

- **The 1.x code is gone from the tree** — the Python application, its
  installer and its tests. It stays in the history and in the 1.x releases.
  The check that every phone text exists in both languages moved into
  `tools/check_docs.py`, the reference measurement into `tools/`.
- **Settings survive a file held open for a moment.** Saving writes the new
  file beside the old one and moves it over; while an antivirus scan or a
  sync client holds the old one, that move is refused. It is now retried for
  up to two seconds instead of losing the change.
- **The setup file no longer carries its icon twice** (31.8 KB less).
- `app-2.0/build-setup.ps1` puts the finished setup in `_output/setup` and
  checks it before copying it there - the self-check, the file version and
  the icon - so a file that fails never replaces the last good setup. When
  the setup file is in use, it says why.

## 2.0 — 26 Sep 2026

The application has been rewritten. What it does has not changed: it listens
for a phone over Bluetooth Low Energy and locks the screen when the phone stops
being heard. How it is built, and what it looks like, have.

### Changed

- **Rewritten in C# on WinUI 3.** The 1.x line was Python packaged with
  PyInstaller: a 31 MB bundle that antivirus software regularly flagged as
  suspicious for no reason, drawing its own checkboxes and scrollbars because
  the toolkit's were a few pixels of white. 2.0 is an ordinary Windows
  application with the system's own controls, and it carries everything it
  needs, so **nothing has to be installed alongside it**.

- **One window, topics down the left, one page each.** *Signal monitor*,
  *Application*, *Phone and Wi-Fi*, *Locking* — instead of two tabs with the
  settings crammed into a two-column grid. The chart is no longer a tab to
  switch to: it is the first page, it takes the whole width of the window, and
  a wide or maximised window gives it more of it.

- **The window keeps the size it was left at**, maximised included.

- **The language is chosen from a drop-down** on the *Application* page rather
  than by clicking a flag. A flag names a country, not a language, and
  choosing between a British and an American one for "English" has no right
  answer.

- **The installer is the application itself** — the same file under the same
  name; run from anywhere but its installed home, it offers to install. It
  asks for administrator rights on its own instead of telling the user to
  arrange them, and shows what it did in the same window rather than a second
  one. Nothing on the machine needs a runtime installed for it to run.

- **Start at logon is one task per user.** Task names are shared by the whole
  machine, and 1.x used one name for everybody, so a second user's install
  replaced the first user's task and an uninstall removed it. The old task is
  taken over only when it belongs to the user doing it.

### Added

- **Do not lock while something runs full screen** — a second safeguard
  beside "the mouse or keyboard is in use", for a film that plays for two
  hours without a keystroke. Either one is enough; both are off by default,
  because anyone at the desk can postpone locking with them. When a safeguard
  stops applying, the silence is measured again from zero, so the countdown
  still comes before the lock.

- **The screen is watched again within five minutes of a crash.** The logon
  task now repeats, because Windows' own "restart the task if it fails" does
  not cover a program that dies — measured: Task Scheduler recorded the
  failing exit code and did nothing. The repeat runs from the moment the task
  is created, not from the next sign-in. Quitting the application deliberately
  still means what it says: it leaves a note that the repeat respects, so the
  app stays off until the next sign-in or until it is started by hand.

- **The tray menu offers what the 1.x one did**, submenus and all: the watched
  device, the silence before locking, the countdown, the sensitivity, the
  warning and the pause, the two safeguards under "Do not lock while…", and
  the switches for watching and start at logon. The values are the same ones
  the window offers, from one list, so the two cannot drift apart.

### Phone app 1.6

- **The language is picked by name**, top right: tapping it opens the list
  (Čeština / English). The flags are gone, for the same reason as on Windows.
- **Clearer wording.** The app speaks of the computer, not a laptop; *How often
  to broadcast* is now *Broadcast interval*, and its note no longer claims a
  battery cost that measurement did not find.
- **Its version is its own.** It is set in `phone/build.ps1` rather than read
  from the 1.x Windows app, so the two no longer share a number.

### Security

- **The signing key no longer stays behind in the temporary build folder.**
  The Android tools cannot read a path with diacritics, so the key is copied
  to a plain one to sign the APK; that copy used to be removed only by the
  *next* build, leaving it in `%TEMP%` indefinitely after the last one — or
  after a failed one. It is now removed as the signing step ends, however it
  ends. The keystore password also stopped being passed on the command line,
  where any process of the same user can read it, and goes through the
  environment instead.

## 1.5 — 12 Sep 2026

### Added

- **Wi-Fi networks where the screen is not locked.** For wherever locking is
  not wanted — an office, a workshop — the settings carry a list under *Wi-Fi
  networks*: tick one to add it, untick to remove it, and the network in use
  is marked. While the laptop is connected to a ticked network the screen
  stays unlocked and the tray icon says why. Off by default.

  A network has to match by its name **and** by the access point's MAC
  address, and **both are shown on every row** — a name on its own is
  trivially forged, and what this setting does is stop the screen locking, so
  being fooled here costs security rather than convenience. A mesh or a
  repeater therefore appears as one row per access point, each ticked
  separately, which needs no explaining because it is visible in the list.
  Being merely in range of a network is not enough: only an actual connection
  counts, because that one cannot be faked without the network's password.
  The network is read through `wlanapi` rather than by parsing `netsh wlan
  show interfaces`, whose output is localised and would stop being recognised
  after a language change (`trusted_network_pause` and `trusted_networks` in
  `config.json`).

- **The pause says how much of it is left.** The menu only ever showed what
  had been chosen, which is a different question — a pause runs down on its
  own and can be started from the tray as well, so the settings card now
  carries the remaining time under the menu.

### Fixed

- **A clicked row reacts at once.** Ticking a network under *Wi-Fi networks*,
  or picking a device in the phone card, only marked the list as out of date
  and left the drawing to a refresh that runs every two seconds — so the mark
  followed the click up to 2 s later and the window felt broken. Both lists
  now redraw as soon as the click has been handled.

- **The settings no longer open a hole between two cards.** On a wide window
  the cards were laid into one shared grid, so a card on the left and a card
  on the right took the same row, the row was as tall as the taller of the
  two, and under the shorter one a gap appeared — most recently above *Pause
  for a while*. Each column is now its own frame, which nothing outside it can
  stretch, and the spacing is measured by a test rather than looked for by eye.

- **Ending a pause, switching watching back on, or leaving a network without
  locking no longer locks the screen at once.** The silence kept counting while
  nothing was being watched, so the first moment afterwards could find it far
  past the limit and lock immediately, skipping the countdown altogether.
  Coming back from any of these now measures the silence again from that
  moment — the remedy the app already used after sleep and after unlocking.

- **The app now knows the screen is locked for as long as it is locked.** The
  check asked whether the secure desktop was in front, which is true only while
  the lock screen is being drawn — cross-checked against the Winlogon log, one
  night the session was locked for 10 h 40 min and the app saw it for one
  second of that. Everything built on it was therefore running blind: the
  pause introduced in 1.4 lasted a second, and the screen went on being
  "locked" again through the night. Windows is now asked for the session's own
  lock state (`WTSQuerySessionInformation`), with the old desktop test kept as
  a fallback for when that call fails.

- **A lock the radio cannot corroborate is held off.** The scanner on Windows
  goes progressively deaf, and the silence it produces looks exactly like a
  phone that walked away — both end with a locked screen. Before locking, the
  app now checks what the radio hears from *any* device: when that is nothing
  at all, the lock waits, the scanner is restarted and the silence is measured
  again. Bounded to two hold-offs in a row, so a genuinely quiet room cannot
  switch the guard off. Measured: a lock landed with the phone
  on the desk while the radio heard 3 advertisements from 1 device in 15 s,
  where the honest locks that night had 29–37 from 4–5 devices.

### Changed

- **The countdown appears on every monitor**, one box per screen, each centred
  on its own and at the height set in the settings. It used to be drawn on the
  primary monitor only, so anyone working on a second screen got no warning at
  all before the lock. Whoever prefers the old behaviour can switch on *Show
  the countdown on the primary monitor only*, right below the position in the
  settings (`countdown_primary_only` in `config.json`). The log now names each
  box — `Countdown box 1/2 at …` — so it stays possible to tell which screen a
  box landed on.

- **The chart's time axis shows the time of day** (`09:45`, `09:46`, …) instead
  of the distance from now (`−1 min`, `−2 min`). On the 2 minute range the
  labels carry seconds as well. The grid lines moved with it: they now sit on
  whole minutes or hours of the clock, where they used to sit on a random
  second, because they were anchored to the time since the computer booted.

## 1.4 — 25 Aug 2026

### Fixed

- **The app no longer counts down and locks behind the lock screen.** Once the
  screen was locked, a single advertisement from the phone started the whole
  cycle again: after the delay a countdown box was drawn where the lock screen
  hid it, and then the screen was "locked" a second time, which does nothing.
  Over four days that accounted for 41 of the 68 locks recorded in
  the log. Watching now pauses while the screen is locked, and the delay starts
  from zero when it is unlocked — so finishing your password is never followed
  by an immediate lock.
- **A failed lock is no longer reported as a success.** `LockWorkStation` can
  return an error, and it was never looked at: the log said "Locking", the app
  settled down to wait for the phone, and the screen stayed wide open. A
  failure is now written down, the tray says so, and the next tick tries again.
- **A broken log can no longer stop the app.** Writing to the log was
  unguarded, and the line that schedules the next tick sat where an error
  skipped it — one failed write and the app would sit in the tray watching
  nothing, for ever. Log rotation failing is reported once instead of silently.
- Settings that cannot be written are reported instead of passing unnoticed —
  the switch used to move while the file did not, and the old value came back
  at the next start.
- Turning start-at-logon on or off now verifies that it really happened rather
  than trusting the return code of `schtasks`, and says what went wrong when it
  did not. The installer's own "could not create the task" report can finally
  fire; the app always handed it a success code before.
- A damaged `history.json` no longer stops the app from starting. Only the JSON
  parsing was guarded, so a file that parsed but held the wrong shape raised
  while it was being read out, before any window appeared.
- Settings that could not be read were announced with `print`, which goes
  nowhere in a windowed app. The message now waits and reaches the log.
- A scanner that refuses to stop, a desktop size Windows would not report and a
  failed idle-time reading are all written to the log now. Each of them used to
  be swallowed, and the last two silently substituted a made-up value.

### Added

- When the countdown box appears, the log records where it actually landed, how
  big it is, whether Windows considers it visible and what window is in front
  of it. Until now the log only proved that a countdown had been *decided on*,
  which is not the same as anyone seeing it.
- The log can now tell a phone that went quiet from a radio that stopped
  listening. Both look identical from the outside — silence, then a lock — so
  the countdown starting and the scanner watchdog restarting both now say how
  many advertisements the radio picked up, and from how many devices. A
  countdown beginning next to `radio heard 0 advertisements from 0 devices`
  is a lock nobody earned; one beginning next to a hundred means the phone
  really did fall silent.

### Changed

- The link that leads to the phone app now says "for the phone" rather than
  "into the phone", in the app and the installer alike — it opens a download
  page, it does not put anything into the phone by itself.

## 1.3 — 20 Aug 2026

Versions 1.1 and 1.2 were never published. 1.1 was tagged and left behind when
the release was postponed; 1.2 was built only so the wake-up fix could be tried
on a real machine, and the two log corrections found during that test made it
obsolete. Everything they would have contained is in this release, so that no
two different builds ever carry the same number.

### Added

- The tray menu has a **Settings** item, above Quit. It opens the window on
  the settings tab — and unlike the chart item it never closes the window,
  only brings it to the front.
- The countdown window's height on the screen is now a setting, in tenths from
  the top (30 % by default). Horizontally it stays centred, on the primary
  monitor.
- The installer says which version it is installing, in its first window and
  in the one that reports the result. Uninstalling shows the version that is
  being removed.
- Both apps now show their version next to a link to the releases page, so
  updating no longer needs a cable: on the phone the browser downloads the APK
  and installs it over the existing app. Neither app talks to the network by
  itself — the link is handed to the browser, and you compare the version you
  see with the one on the page. The phone app still has no `INTERNET`
  permission.

### Fixed

- Waking the computer no longer locks the screen straight away. While the
  machine slept nothing was being measured, so the app woke up seeing a long
  silence and locked at once — with the phone lying on the desk, and with no
  countdown, because the countdown window had been skipped over entirely. The
  measurement now starts again after a gap, and guarding continues: a phone
  that really is gone still locks the screen after the usual delay.
- The log no longer reports good news it cannot know. After the measurement
  restarts, the clock reads zero, and that used to be announced as "Phone is
  advertising again" about a phone that had said nothing at all. A signal
  strength that was deliberately forgotten now reads `unknown` instead of
  `None dBm`, which looked like a measurement.
- A decision to lock is checked once more immediately before it is carried
  out. A Windows notification could sit in between and take several seconds,
  long enough for the phone to come back — the log then read `Locking
  (silence 0 s)`, a lock nobody had earned.

### Changed

- The language is switched with flags in the top right corner — in the app,
  the installer and the uninstaller alike. The drop-down in the settings is
  gone: one setting, one control. A flag also stays readable for someone who
  installed the app in a language they cannot read.

## 1.0 — 18 Aug 2026

First public release.

### Added

- Locks Windows when the watched Bluetooth LE device goes out of range, and a
  companion Android app that keeps the phone broadcasting.
- Live chart of the signal strength, from 2 minutes up to a whole day.
- Countdown window before locking, an idle guard, a temporary pause and a
  warning when the device stops being heard at all.
- Czech and English throughout, including the installer and the phone app.
- One program in both roles, installer and uninstaller; autostart through a
  Task Scheduler task the app creates itself.
