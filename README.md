<div align="center">

# Notchaluty

**A Dynamic Island-style notch for Windows 11.**<br>
Music, apps, calendar, timers, notes, file drop and live system stats, all in one black notch at the top of your screen.

<img src="docs/screenshots/hero.gif" width="560" alt="Notchaluty: hovering the notch, opening the panel and switching between Home, Music, Calendar and System stats">

[**Download**](../../releases/latest) · [Features](#using-it) · [Customise](#customise-it)

![Windows 11](https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white)
![.NET Framework 4.8](https://img.shields.io/badge/.NET_Framework-4.8-512BD4)
![License: MIT](https://img.shields.io/badge/License-MIT-green)
![~12 MB RAM](https://img.shields.io/badge/RAM-~12_MB_idle-black)

</div>

| Idle & hover | Music | Calendar |
|:---:|:---:|:---:|
| <img src="docs/screenshots/idle-hover.png" width="260" alt="The notch idle and on hover"> | <img src="docs/screenshots/music.png" width="260" alt="Music tab with Colour from album art on"> | <img src="docs/screenshots/calendar.png" width="260" alt="Calendar tab"> |
| **Clock** | **System stats** | **Apps** |
| <img src="docs/screenshots/clock.png" width="260" alt="Clock tab timer"> | <img src="docs/screenshots/stats.png" width="260" alt="System stats tab"> | <img src="docs/screenshots/apps.png" width="260" alt="Apps tab, empty on first run"> |
| **Lyrics** | **Light theme** | **Glass style** |
| <img src="docs/screenshots/lyrics.png" width="260" alt="Music tab with time-synced lyrics beside the player"> | <img src="docs/screenshots/light.png" width="260" alt="Home in the light theme"> | <img src="docs/screenshots/glass.png" width="260" alt="The notch on hover in the Glass style"> |
| **Song change** | **Lyrics and timer in the notch** | |
| <img src="docs/screenshots/song-peek.png" width="260" alt="The notch briefly showing a new song"> | <img src="docs/screenshots/live-activities.png" width="260" alt="The idle notch with the current lyric line and a running timer"> | |

## Why Notchaluty?

- **Featherweight:** ~0% CPU and ~12 MB of RAM at idle. It only does work while you're using it.
- **Nothing to install:** a single exe that runs on the .NET Framework already in Windows.
- **Gets out of your way:** it hides while apps are full screen and slides up out of view while you work.
- **Private by design:** everything is stored on your PC, and the clipboard history is never written to disk.

## About

A small "island" notch centred at the top of your screen for Windows 11.

The notch is one flat black (#000000) surface attached to the top edge of the screen, like a cutout. It has no border, shadow or gradient, and all text is white.

- **Idle:** compact, one eighth of the screen width, showing the time (`23:13`) in the centre.
- **Hover:** widens smoothly to about 30% of the screen width. CPU and RAM sit to the left of the time, battery and weather (°C) to the right, evenly spaced. The time never moves.
- **Music playing:** the cover shows left of the time and live audio bars to its right (they move with the actual sound, from Windows' audio level meter). On hover they sit between the stats and the time. Click either to open the Music tab. They stay while the player has a song loaded, playing or paused (the bars rest while paused), so pausing never changes the notch's size; they go away when the player is closed.
- **Click:** the same surface grows downward into a panel with nine tabs: **Home** (where it opens), **Control Center**, **Music**, **Apps**, **Calendar**, **Clock**, **Notes**, **Files** and **System stats**. It also has **ChatGPT** and **Claude** logo buttons and a settings gear. The panel resizes smoothly to fit each tab.

**Auto-hide:** on the desktop the notch is always visible. While an app window is active it slides up out of view; hover the top edge of the screen where it sits and it drops back down. Reminders also bring it down. Turn this off with **Auto-hide** in the gear view or `AutoHide=0`.

Hovering, opening, closing, switching tabs and resizing are animated: the surface morphs and content cross-fades. Animations are skipped when Windows' "Animation effects" setting is off (Settings > Accessibility > Visual effects), unless you set `Animations=On`.

**Lightweight:** it's built with WPF and the C# compiler that ship with Windows (.NET Framework 4.8), so there's nothing to install. On this PC, idle it used **0 s of CPU over a minute**, with about **11 MB of memory in use**. The clock updates once a minute. Readings and timers only run while the notch is hovered or the panel is open.

## Run it

Build it, which takes a few seconds and stops a running copy first:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Start it:

```powershell
.\bin\Notch.exe
```

To close it, click the notch, then the **gear**, then **Quit Notch** (bottom right). Only one copy runs at a time.

**Start with Windows** is a toggle in the gear view. It adds the standard per-user startup entry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `Notch`) pointing at this `bin\Notch.exe`, so Settings > Apps > Startup lists it and can switch it off too. If you move the folder, turn the toggle off and on again so the entry points to the new location.

## Using it

- **Hover** the notch for live stats. Hover any item for a tooltip with details, for example the weather description.
- **Click** the notch to open or close the panel. **Esc** or clicking anywhere else also closes it.
- **Home:** the panel opens here each time (dragging files, clicking the music cover or a notification still opens their own tab).
  - **Layout:** as wide as the Calendar tab. The left half is the music player, in a card that hugs it at the top: the Music tab's layout scaled down, with a bigger cover and a little more room above the progress bar. The notch's small cover and bars hide while it's on screen. Under it, without a frame, the **pinned apps**: the first six apps of the Apps tab as icons (click to open, hover for the name; add or reorder them in the Apps tab). The right half holds two widgets, one above the other.
  - **Widgets:** hover one and its **gear** slides in at the bottom right, next to the widget's **+**. The gear switches the slot to **Quick reminders**, **Timer** or **AI Usage**; picking the one the other slot shows swaps them. Default: Quick reminders and AI Usage.
  - **Quick reminders:** a checklist icon and the title in white, today's date (e.g. NOV 29) in blue (#027DFA). **+** adds (Enter adds another, Esc stops); click one to tick it off; hover for **×** to delete.
  - **Timer:** the Clock tab's timer in small: ring, play/pause, time left, and 5m/15m/30m when it's not running.
  - **AI Usage** (no title): Claude above ChatGPT, each name on the left with its bars on the right in its own colour (#D97757 and #10A37F), one per usage limit: the limit's length (5h, Week, Month) above the bar and the share used to its right. Hover for when each resets. See [AI Usage sync](#ai-usage-sync).
  - Saved in `notch.ini`: the widgets under `[Home]` and reminders under `[Reminders]`.
- **Control Center:**
  - Wi-Fi and Bluetooth: click a tile to switch it on or off.
  - Volume: drag the slider. Click the speaker icon to mute.
  - Brightness: drag the slider.
- **Music:** shows what's playing in Spotify, Apple Music, a browser, or any player that appears in Windows' media controls, laid out like iOS: cover, title, artist and live bars; a thin progress bar with time elapsed and remaining (drag it to seek, if the player allows it); shuffle, previous, play/pause and next. There's no favourite star: Windows doesn't let apps "like" a song.
- **Lyrics:** when the song has lyrics, a lyrics button (a speech bubble) shows on the right of the Music tab's controls, and on Home's player. Click it and the panel widens to show them beside the player. Songs found before are kept in `%LOCALAPPDATA%\NotchIsland\lyrics` (up to 500), so their lyrics show at once and work offline. Time-synced lyrics highlight the line being sung and scroll with the song; click a line to jump there, or scroll with the mouse wheel (it follows the song again a few seconds later). Lyrics without times scroll by hand.
  Spotify and Apple Music don't share their lyrics with other apps (Windows' media controls only carry the title, artist, album and length), so songs are looked up on [LRCLIB](https://lrclib.net), a free, open lyrics database with no account. Only the title, artist, album and length are sent, only while the Music tab or Home is open, and results are kept in memory. Turn it off in gear > **Music in the notch** > **Lyrics** (`[Music] Lyrics=0`).
- **Apps:** your own app shortcuts in a grid (five across) with their real Windows icons. It starts empty.
  - **Add:** the grey **+** shows your installed apps right in the panel (the Start menu's All apps list), with a search box. Click an app to add it (a tick shows it's in); click again to take it off. Enter adds the first match; **×** or Esc goes back to the grid.
  - **Anything else** (a specific `.exe` or a shortcut): drag it onto the notch. Drags made up only of `.exe` files or shortcuts open the Apps tab and are added there; everything else still goes to Files. An `.exe` is named from its description (e.g. Notepad), a shortcut by its own name.
  - Click an app to open it; right-click it for **Remove**. An app that's been moved or uninstalled shows dimmed. The list is saved in `notch.ini` under `[Apps]` (up to 30).
- **Files:** drag files or folders onto the notch (even while it's hidden: drag to the top edge where it sits) and they're **copied** (only `.exe` files or shortcuts go to Apps instead) into the chosen folder; the originals stay where they were. Downloads by default; **Change** picks another folder, **Open** shows it in File Explorer. While you drag, the drop area previews what you're carrying: up to four items with thumbnails (pictures, and documents or videos that have one) or icons, their names, the count and total size. Name clashes are saved as "name (2)" rather than overwriting. Recently saved items are listed (click to open, or show in Explorer). Only real files and folders can be dropped, not text or web content that isn't a file.
- **System stats:** four live area graphs of the last minute, like Task Manager's, each with its current value: **CPU**, **Memory** (with GB in use), **GPU** (the busiest GPU, with the temperature where the driver reports one) and **Disk** (activity, like Task Manager's "Active time", with the free space on your fixed drives underneath). CPU and RAM are the same readings as the hover row. They update every second and only while the tab is open: switching tabs or closing the panel stops them, and each opening starts a fresh graph.
- **Notes:** the left third is **Clipboard**: the last 15 things you copied (text, files, or a preview of pictures), newest first. Click one to copy it again, or its arrow to add it to the note. It's kept in memory only (never saved to disk, gone when Notch closes), and copies that apps mark as private, such as passwords from password managers, are never recorded. The **pin** on a text or file item keeps it at the top: pinned items aren't pushed out by new copies or removed by **Clear**, and (only these) are saved to `%LOCALAPPDATA%\NotchIsland\clipboard-pins.txt` so they're still there after a restart (up to 10). **Clear** empties everything else. The right two thirds hold quick Markdown notes saved into your notes folder. **+** starts a new note (if there are unsaved changes, press it twice to discard them); **✓** or Ctrl+S saves. A new note is named from its first 3-5 words (made safe for a file name); fewer than 3 words gives the date and time, like `28-11-26@17-51`. Names that already exist get " (2)", " (3)"... and are never overwritten; saving a note again updates the same file. The status line shows **Not saved** (amber) until you save. Unsaved text is kept when you switch tabs, close the panel or restart Notch. The two most recent notes are listed to reopen, and **Open in Obsidian** opens the note or folder there (or in File Explorer if Obsidian isn't installed).
  Notes are saved in `%USERPROFILE%\Documents\NotchalutyNotes` by default, and the folder is created automatically if it's missing. To use another folder, such as your own Obsidian vault, go to gear > **Notes** > **Choose...**. **Default** switches back. Obsidian adds the folder to its vault list the first time you use **Open in Obsidian**.
- **Calendar:**
  - Click a date to see its items. Dates with items have a dot.
  - Type a note and optionally a time (24-hour, e.g. `14:30`), then press Enter or **+** to add it.
  - Turn on the **bell** to make it a reminder.
  - Tag it with a colour (red, orange, green or blue) using the dots inside the text box; click a dot again to clear it. Tagged items get a coloured bar, the month shows a coloured dot for each colour used that day, and upcoming reminders show their colour.
  - Use the pencil to edit an item and the bin to delete it.
  - Upcoming reminders are listed under the month. When a reminder is due, the notch briefly shows it. Reminders without a time go off at 9:00.
- **Clock:** three icons centred at the bottom (hourglass, alarm clock, stopwatch) switch between **Timer**, **Alarm** and **Stopwatch**; a grey highlight slides behind the selected one, like the main tabs.
  - **Timer:** the amber (#FFA80C) play/pause button in the middle starts and pauses it; it has no border, just the icon. The ring around it starts full and empties counter-clockwise as time runs out. **5m**, **15m** and **30m** start a timer straight away; for another length type minutes and/or seconds and press Enter (or the play button). **×** resets it. The length is remembered.
  - **Alarm:** a list of alarms. The amber **+** button adds one at 00:00 with its time selected: type a 24-hour time (e.g. `7:30`) and press Enter, which switches it on. Click any time to change it. Each has a switch; hover a row for **×** to delete it. Each alarm rings once, then switches itself off.
  - **Chime** (the bell next to +): a white outline bell when on; a red bell with a line through it when off. When on, a sound plays as a timer ends (Windows' calendar chime) or an alarm goes off (`Alarm01`).
  - **Stopwatch:** the time shows as minutes:seconds; hover it to see hundredths too. The amber button on the left starts and pauses it. The grey button on its right records a **lap** while it runs (circular arrow) and becomes a red **×** to **reset** while paused. Laps are listed underneath, newest first, with each lap's own time (hover a lap's time for hundredths).
  - **When one goes off:** with the panel closed, the notch drops down and gently pulses "Timer done" or "Alarm". With the Clock tab open, the ring or alarm list pulses. On another tab, a card offers **Open Clock**.
  - All of them keep running while the panel is closed. Nothing ticks while no timer or alarm is set; while one is, Notch wakes only at the moment it's due (checking at least once a minute). The stopwatch needs no timer at all. The Clock tab redraws only while it's open and the shown view is counting (10 times a second for the ring; 5 for the stopwatch, 30 while you hover it for hundredths).
- **ChatGPT / Claude:** opens that app's own quick-chat panel. See [Quick actions](#chatgpt-and-claude-quick-actions) below.

## Customise it

Click the notch, then the **gear**. Settings are grouped like iOS Settings, and changes apply straight away (no Save button): switches when you flip them, sliders as you drag, the location when you press Enter, shortcuts as you press them. The list scrolls.

- **General:** Start with Windows, Auto-hide, Always on top (shown on and fixed while Auto-hide is on, since auto-hide keeps the notch on top anyway), Animations (Auto / On / Off) and **Clock** (24-hour or 12-hour; 12-hour shows 2:05 in the notch and 2:05 PM elsewhere).
- **Appearance:** **Theme**: **Dark** or **Light** (a light surface with dark text). **Text size**: Small, Medium or Large, in the notch and the panel. Both are set when Notch starts, so changing them shows a **Restart** button. **Style**: **Black** (flat #000000), **Graphite** (a soft dark grey) or **Glass** (a frosted, see-through tint with a soft sheen; there's no live blur, since Windows draws a blur separately from the notch and it couldn't keep in step with the animations). **Roundness** of the notch's and panel's corners and **Opacity** of the surface (40–100%), previewed while you drag. **Edge highlight**: a thin light rim (on by default with Glass). **Floating**: a small gap above the notch, so it sits like an island instead of hanging from the screen edge.
- **Idle notch:** **Size** (Small, Medium, Large) and **Show the time**: off leaves a plain, empty pill (the cover and bars still show while music plays).
- **Hover row:** what each of the four spots shows (two each side of the time): CPU, RAM, GPU, Disk, Battery, Weather, Date, Next event (today's next timed calendar item), Now playing, or nothing. Picking something another spot shows swaps them. GPU and Disk are the same readings as System stats, and are only read while a spot shows them (GPU needs Windows' GPU performance counters; without them it shows –).
- **Music in the notch:** the album cover, the audio bars (turning both off hides music in the notch), and **Colour from album art**: the bars are shaded in the cover's main colour (lighter at the top, deeper at the bottom), and the Music tab's panel fades from black into that colour at the bottom.
- **Lyrics** (in Music in the notch): on by default. See **Lyrics** under [Using it](#using-it). **Lyrics timing** (-0.5 s to +1 s) shows lines earlier if they lag behind the song in your player.
- **Live activities:** **Song change** (on): when the song changes, the notch briefly shows its cover, title and artist. **Timer in the notch** (on): a running timer or stopwatch shows in amber where the audio bars sit (dimmed while paused); click it to open Clock. **Lyrics in the notch** (off): the line being sung replaces the time while the notch is idle, for songs with synced lyrics. **Volume and brightness** (on): when they change (keys, the mixer, any app), the notch shows a slim level bar with the percentage; brightness only on screens that report it to Windows (built-in laptop screens). The timer and lyrics keep the notch showing while Auto-hide is on. The song change and level bar keep the notch's normal size.
- **Gestures on the notch:** scroll for volume; scroll sideways (tilt wheel or touchpad) or Shift+scroll for the next or previous song; double-click the cover or bars to play or pause (one click still opens Music).
- **Weather:** location, °C or °F (also used for the GPU temperature in System stats), and how often it refreshes (15 min, 30 min, 1 hr).
- **Notes:** the folder the Notes tab saves into (default `Documents\NotchalutyNotes`). **Choose...** picks any folder, for example an Obsidian vault. **Quick note** (Ctrl+Alt+N by default; Backspace in the box turns it off): opens a one-line box in the notch from anywhere. Enter adds the line, with the date and time, to `Quick notes.md` in the notes folder; Esc closes it. If another app already has the shortcut, Settings says so.
- **Quick chat:** the ChatGPT and Claude shortcuts.
- **AI Usage:** turn Claude and ChatGPT on or off on Home (both off by default), and how often it syncs while Home is open (1–10 min).

Everything else is in `bin\notch.ini` (or `%LOCALAPPDATA%\NotchIsland\notch.ini` if the exe's folder can't be written to, e.g. under Program Files). It's created with comments on first run and opens from the **Edit notch.ini** button. After editing, press **Reload**. A few options (such as `Rendering`) need a restart.

```ini
[Notch]
Monitor=Primary      ; or 1, 2, 3 ... (Windows' monitor order)
OffsetY=0            ; gap above the notch (pixels at 100% scaling); 0 = attached to the screen edge
Height=34            ; notch height
IdleWidth=0.125      ; idle width as a fraction of the screen width
HoverWidth=0.3       ; hover width (min 400)
PanelHeight=560      ; maximum panel height; the panel fits each tab's content up to this
Opacity=100          ; 100 = solid black
AlwaysOnTop=1        ; 0 = a normal window that other apps can cover (ignored while AutoHide=1, which needs it on top)
AutoHide=1           ; show on the desktop; slide out of view while an app is active (hover the top edge to show)
HideInFullscreen=1   ; hide while a full-screen app, game, video or presentation is in front
Animations=Auto      ; Auto (follows Windows), On or Off
TimeFormat=HH:mm     ; HH:mm = 24-hour, h:mm = 12-hour (Settings > Clock)
Roundness=100        ; corner roundness, 0-100 %
HoverItems=cpu,ram,battery,weather   ; the hover row's four spots: cpu, ram, gpu, disk, battery, weather, date, event, playing or none
MusicCover=1         ; album cover in the notch
MusicBars=1          ; audio bars in the notch
MusicBarsTint=0      ; colour from album art: shaded bars, and the Music tab's fade
Font=SF Pro Display, SF Pro Text, SF UI Display, SF UI Text, Inter, Segoe UI Variable Display, Segoe UI   ; first installed font wins (restart Notch after changing)
Rendering=Software   ; or GPU (see "Resource use")
Style=Black          ; Black, Graphite or Glass
EdgeHighlight=0      ; thin light rim (on by default with Glass)
IdleClock=1          ; 0 = no time while idle (a plain pill)
Theme=Dark           ; Dark or Light (restart Notch after changing it here)
SongPeek=1           ; briefly show a new song in the notch
TimerInNotch=1       ; a running timer or stopwatch in the notch
IdleLyrics=0         ; the current lyric line in place of the time

[Music]
Lyrics=1             ; lyrics button (looks songs up on lrclib.net)

[Weather]
Location=            ; e.g. London, or Paris, France
Latitude=            ; or set coordinates instead of a name
Longitude=
RefreshMinutes=30
Units=C              ; C or F

[Apps]
App1=Brave|C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Brave.lnk   ; set from the Apps tab: Name|Target[|fallback command]
App2=VS Code|Microsoft.VisualStudioCode   ; a Start app ID (Get-StartApps) works as the target too

[Files]
Folder=              ; where dropped files are saved (empty = Downloads); set from the Files tab

[Notes]
Folder=              ; where notes are saved (empty = %USERPROFILE%\Documents\NotchalutyNotes); set in the gear view

[Clock]
Timer=300            ; last timer length (seconds); set from the Clock tab
Alarms=07:00|1;08:30|0   ; alarms as time|on, separated by ; (set from the Clock tab)
Chime=1              ; sound when a timer or alarm goes off

[QuickActions]
ChatGPTApp=OpenAI.Codex_2p2nqsd0c76g0!App
ClaudeApp=AnthropicPBC.Claude_fnn82j28hfe8t!Claude
ChatGPTShortcut=Alt+Win+P
ClaudeShortcut=Ctrl+Alt+Space
LaunchDelayMs=2500
```

- **Screens:** the notch centres on the chosen screen (the primary one by default). It adapts to that screen's width and scaling, and moves back into place when you change resolution, scaling or monitors. If the chosen monitor number doesn't exist, it falls back to the primary screen.
- **Colours, spacing and fonts:** these are in [src/UI/Ui.cs](src/UI/Ui.cs).

## Integrations: what's used, and the limits

Every reading below comes from a supported Windows API or a documented service. Where something isn't available, the notch says so rather than showing a guess.

| Feature | Source | If it isn't available |
|---|---|---|
| CPU | `GetSystemTimes` (non-idle share since the last sample) | – until the second sample, about half a second |
| RAM | `GlobalMemoryStatusEx` (physical memory in use, like Task Manager) | – |
| Battery | `GetSystemPowerStatus`. The icon fills to the charge level and shows a bolt while charging. | "No battery" on desktops |
| Weather | [Open-Meteo](https://open-meteo.com): free, documented, no account or API key | "Set a location", "Location not found", "Weather offline" or "Weather unavailable". A failed refresh clears the old temperature rather than leaving it up. |
| Wi-Fi, Bluetooth | `Windows.Devices.Radios`, the same switches as Quick Settings | "Not available" if there's no adapter, or the reason if Windows blocks access (Settings > Privacy & security > Radios) |
| Wi-Fi network name | `Windows.Networking.Connectivity` | Just "On" if Windows hides the name |
| Volume and mute | Core Audio (`IAudioEndpointVolume`), the default playback device | "Unavailable" if there's no output device |
| Brightness | WMI (`WmiMonitorBrightness`): built-in laptop screens | "Unavailable". Most external monitors don't expose brightness to Windows. |
| Airplane mode | `Windows.Devices.Radios`: switches every radio Windows lets apps control (Wi-Fi, Bluetooth, mobile broadband) off together, and turns the ones that were on back on. Windows' own airplane-mode switch has no app API. | The tile shows **On** only when every radio really reports Off. If Windows refuses to switch one, a message names it and offers Settings. Quick Settings may still show its own airplane switch as off. |
| Night light | No supported API to read or switch it. The only way is an undocumented registry value, which the notch deliberately doesn't change. | The tile says **No app access · Settings** and opens Settings > Night light |
| Music | `Windows.Media.Control` (Global System Media Transport Controls): events, plus a check every 4 s (Windows doesn't always send the events, so a song, play/pause or a newly opened player could otherwise be missed) | "Nothing playing". Missing details show as "Unknown title/artist" and "Duration unavailable". |
| Shuffle | Windows media sessions | A small dot under the icon while shuffle is on; dimmed if the player doesn't support it. There's no queue button: Windows doesn't share the queue with other apps. |
| Lyrics | [LRCLIB](https://lrclib.net) (title, artist, album and length), since players don't share their own lyrics | The button stays hidden. With the lyrics open: "No lyrics for this song", or "Lyrics are offline" (tried again after 30 s) |

### Weather setup

Set **Location** in the gear view, for example `London` or `Paris, France`, then press Enter. The place name is sent to Open-Meteo's geocoding service to find its coordinates. To avoid sending a name, set `Latitude` and `Longitude` in `notch.ini` instead. Temperatures are always in °C.

### ChatGPT and Claude quick actions

These buttons use the installed apps themselves, with their own sign-in and chat. When you click one:
1. It closes the panel.
2. It starts the app if it isn't running and waits `LaunchDelayMs`.
3. It presses the app's own quick-chat shortcut.

No API keys are needed and there's no chat window of its own.

- **ChatGPT:** the ChatGPT Windows app opens its floating mini chat with **Alt+Win+P** (shown in ChatGPT under Settings > Mini & Pets). That's the default here. If you change it in ChatGPT, set the same one in the notch's gear view: click the box and press the keys. Don't use Alt+Space: Windows uses it to open the active window's menu (Restore, Move, Minimise...).
- **Claude:** the Claude Windows app has **Quick Entry**, a small floating prompt bar, on **Ctrl+Alt+Space** by default (on a Mac it's double-tap Option). That's the default here. If you change or turn off Quick Entry in Claude, set the same shortcut in the gear view, or clear it to have the button just open Claude.
- **Not installed:** if an app isn't installed, the button says so. If you installed it another way, set its app ID in `notch.ini`. Run `Get-StartApps` in PowerShell to list app IDs.

The notch can't confirm that the other app reacted to its shortcut, for example if another app took over that shortcut. If nothing appears, check the shortcut in that app's settings.

### AI Usage sync

**Off by default.** Turn on **Claude** and/or **ChatGPT** in gear > **AI Usage** to use it. Until then, Notch never reads either app's sign-in.

The figures come from the sign-ins of apps already on this PC (no keys to enter):

- **Claude:** Claude Code's sign-in (`%USERPROFILE%\.claude\.credentials.json`), asking Anthropic for the same 5-hour and weekly usage Claude Code's `/usage` shows. It shows **Sign in to Claude Code to sync** until you've signed in to the Claude Code command-line tool on this PC (the Claude desktop app keeps its own sign-in private).
- **ChatGPT:** the Codex app's sign-in (`%USERPROFILE%\.codex\auth.json`), asking ChatGPT for the limits Codex's usage screen shows. These are your plan's Codex limits: on the free plan that's one 30-day limit (**Month**); paid plans show 5-hour and weekly ones.

Notch only reads these sign-ins and never refreshes or changes them, so it can't sign either app out. When one expires the widget says **Sign-in expired: open … once to refresh it**. Neither service documents these usage figures, so they may stop working if Claude or ChatGPT change them; the widget then shows a short message rather than guessing. It syncs only while the Home tab is open: when you open it (at most once a minute) and every 2 minutes after.

**Privacy:** the sign-in tokens are only ever sent to the service they belong to (Claude's to `api.anthropic.com`, Codex's to `chatgpt.com`), only to read usage figures, and are never saved, logged or sent anywhere else. A service that's switched off in gear > **AI Usage** (the default) is never read or contacted.

### Calendar storage

Notes and reminders are saved on this PC in `%LOCALAPPDATA%\NotchIsland\calendar.json`, so no account is needed. Online calendar sync isn't built in. `src/Services/CalendarStore.cs` is the one place to add it. If the file is ever unreadable, it's kept as `calendar.json.unreadable-<time>` rather than overwritten.

## Extending it

**Add a panel tab:** create a class in `src\UI\Tabs` and add it to `TabList.Create()` in [src/UI/PanelTab.cs](src/UI/PanelTab.cs). It gets a round button automatically.

```csharp
public sealed class MyTab : PanelTab
{
    public override string Title { get { return "My tab"; } }      // tooltip
    public override string Glyph { get { return ""; } }      // Segoe Fluent Icons glyph
    public override FrameworkElement Build() { return Ui.Label("Hello", 14, Ui.Text); }
    public override double PreferredWidth { get { return 0; } } // optional wider panel; the height always fits the content
    public override void OnShown() { }   // start timers / read values
    public override void OnHidden() { }  // stop them
}
```

**Add something to the hover row:** see `BuildHoverRow` and `RefreshStats` in [src/UI/NotchWindow.cs](src/UI/NotchWindow.cs).

**Add a background service:** start it in [src/Services/Startup.cs](src/Services/Startup.cs). Keep slow work off the UI thread; `Brightness` and `Weather` show the pattern.

**Use the shared building blocks** in `Ui.cs` so new parts match the rest:
- `Pressable`: any button.
- `SlimSlider`: sliders.
- `Ui.Label`, `Ui.Glyph`, `Ui.Icon`: text and icons.
- `Ui.Animate`: animations that respect reduced motion.

The code is C# 5, because that's what the built-in compiler supports. String interpolation (`$"..."`), `?.` and `=>` members aren't available. Windows Runtime calls are awaited through `WinRt.AsTask(...)`.

## Project layout

| Path | Purpose |
|---|---|
| `src/Program.cs` | Entry point: single instance, settings, rendering mode, services |
| `src/UI/NotchWindow.cs` | The notch and panel: states, animations, placement, full-screen hiding, messages |
| `src/UI/PanelTab.cs` | Tab base class and the tab list |
| `src/UI/Tabs/` | Home, Control Center, Music, Apps, Calendar, Clock, Notes, Files, System stats |
| `src/UI/SettingsView.cs` | The gear view |
| `src/UI/Ui.cs` | Look and shared controls (buttons, slider, icons, battery) |
| `src/Services/` | System stats, weather, audio, brightness, radios, media, calendar and reminders, timer, alarms and stopwatch (`ClockService.cs`), installed apps (`InstalledApps.cs`), GPU usage and temperature (`GpuStats.cs`), disk activity (`DiskStats.cs`), the Home tab's widgets and reminders (`HomeStore.cs`), AI Usage sync (`AiUsageSync.cs`), quick actions |
| `src/Core/` | Settings (`notch.ini`), Win32 declarations, Windows Runtime helper |
| `assets/` | Images built into the exe (e.g. `folder.png`, the Files tab's folder); loaded with `Ui.Asset("name.png")` |
| `build.ps1`, `app.manifest`, `App.config` | Build script; per-monitor DPI; runtime options |

Error details, if any, go to `%LOCALAPPDATA%\NotchIsland\error.log`.

## Resource use

These were measured on this PC.

| Rendering mode | Idle CPU | Memory in use | Reserved memory |
|---|---|---|---|
| `Rendering=Software` (default) | ~0.02 s over 60 s | ~12–15 MB idle; ~70 MB with the panel open (all six tabs), back to ~4 MB about 1.5 s after it closes | ~55 MB idle, ~67 MB after using the panel |
| System stats tab open | ~0.33 s over 20 s (under 2% of one core) | | |
| `Rendering=GPU` | | | ~350 MB, which the graphics driver reserves |

Software rendering also used less CPU for the same interactions, so it's the default for this small see-through window.

## License

MIT. See [LICENSE](LICENSE).

## Credits

Built with help from [Claude Code](https://claude.com/claude-code).
