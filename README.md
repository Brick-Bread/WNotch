# Notch

A dynamic notch for Windows 11, in the spirit of Atoll on macOS: a small black pill at the top-center of the screen that grows to show what is happening on your machine.

## Features

- **Pill and live activities.** Always on top, never takes focus. It widens for ongoing activity and briefly enlarges for system events.
- **Info strip.** The closed pill can grow wide (up to 900 px, or whatever you set) to show much more at a glance, in segments split by thin dividers either side of what it shows: the clock and date, the weather, the battery, agents working, waiting and done, the next calendar event, the next deadline, a running timer or Pomodoro, the song's progress and time left, CPU and memory, and segments from plugins. With nothing going on, the segments are the resting pill. Tick them and put them in order in Settings > Pill; the ones higher up get room first. On by default with the clock, weather, battery and agents.
- **Animation styles.** The notch opens and closes with springs, its content coming into focus and rising into place as the island grows. Pick Smooth, Bouncy, Snappy or Gentle (less movement) in Settings > Appearance. Activities come into the pill in their own way (an agent that needs you bounces in and wiggles now and then, a finished one pops, music slides in).
- **Out of the way of games.** While a game or any other fullscreen app shows on its display the notch is taken off the screen completely, HUDs and glow included, also when you are working on another display.
- **Media.** Whatever is playing (Spotify, a browser tab, any app that reports to Windows) shows with its artwork, and its title and artist scroll across the pill when they are too long to fit. The expanded view has play/pause, skip and click-to-seek.
- **System HUDs.** Volume, audio output changes, brightness, charger and low battery, Bluetooth devices connecting, Caps Lock switching on or off.
- **Shelf.** Drag files or folders onto the pill to put them aside, then drag them out into any app or folder when you need them. The shelf remembers where the files are; it does not copy them.
- **Terminal for Claude Code, Codex and opencode.** A real terminal inside the notch that runs the `claude`, `codex` and `opencode` CLIs (or PowerShell) in a folder you pick. The pill shows which agent is working, needs input, or is done, the folder it is in, and how many other sessions have something to report.
- **Agents anywhere.** Claude Code, Codex, opencode, Gemini CLI and Aider are found wherever they run (Windows Terminal, VS Code, any shell), listed on the Home tab with where they run, and clicking one brings its window to the front; in Windows Terminal, its own tab, when the tab's name tells it apart from the others. Whether an agent is working, waiting or done shows for the ones that report it through hooks, which you can switch on for all your sessions in settings (see [Agents](#agents-anywhere)).
- **OpenChamber.** Sessions in the [OpenChamber](https://github.com/openchamber/openchamber) desktop app are listed on Home under their titles as working, needs input or done, and clicking one opens it in OpenChamber. Its permission prompts can be answered from the notch as well, and the Terminal tab has an **OpenChamber ↗** button that opens the chosen folder in a new OpenChamber session. See [OpenChamber](#openchamber).
- **Answer agents from the notch.** When Claude Code or opencode asks to run a command, edit a file or anything else, the prompt shows at the top of Home with what it wants to do (the command, the change to the file) and **Allow**, **Always allow** and **Deny**. Claude's multiple-choice questions and plans get their options and a **Start** button too. The agent asks in its own window at the same time, and whichever you answer first counts. A prompt you leave alone goes back to the agent's window after two minutes, or the time set in Settings > Agents.
- **Agent usage.** An **Agent usage** widget for Home with bars for how much of Codex's five-hour and weekly limits is used and when they reset, read from Codex's own session files, and what opencode spent today (cost and tokens, from Notch's opencode plugin). Claude's five-hour and weekly limits can be added in Settings > Agents: that reads the sign-in Claude Code keeps and asks the same address Claude Code does, which is not a published API, so it is off until you switch it on.
- **Agent sounds.** Optional and off by default: a short sound when an agent finishes or needs you, one for each, from wherever it runs. Pick your own .wav for either in Settings > Agents. They never play while a game or other fullscreen app is showing.
- **Command palette.** A second hotkey (Alt+Shift+P) opens a search box over everything the notch can do: timers, tabs, terminal sessions, jumping to an agent, switching plugins, and whatever plugins add to it.
- **Clipboard history.** Optional Clipboard tab to search what you copied, pin things and copy them again. Kept in memory (only pins survive a restart), and copies that password managers mark as private are never kept.
- **Windows notifications in the pill.** Optional and off by default: shows who a notification is from and which app, never the message.
- **Scriptable.** `notch://` links, the `notchctl` command and an optional local webhook; see [docs/automation.md](docs/automation.md).
- **Glow effects.** The pill lights up in a colour and rhythm that matches what is happening, drawn in soft layers (a wide bloom, a halo, a tight core and a crisp lit rim) that blend from one state to the next: it pulses to the music in two colours from the album art that slowly drift, shimmers cyan into blue while an agent works, beats like a heart in amber when it needs you, turns green when it is done, and flashes for volume, charging, Bluetooth and low battery. Brightness is adjustable in settings.
- **Notch or Dynamic Island, top or taskbar.** The pill can grow out of the screen edge like a notch or float clear of it as an island, and sit at the top of the screen or in the far left of the taskbar, where it opens upwards.
- **Themes and colour.** A pure black island in the spirit of the Dynamic Island, or a light one, or following Windows, with an accent colour of your choice. Each comes in four looks: Classic (solid), Frosted (glass with the desktop blurred behind it), Paper (warm paper and serif figures) and Hairline (smoky glass with a one-pixel outline). Or New Age, a navy-black look with a cyan to violet glow and Bricolage Grotesque that comes with Notch as a plugin theme. Coding agents show with their own logos. The text is SF Pro when it is installed on the PC, otherwise Inter, which Notch ships. Stats, the timer and calendars each have their own colour.
- **Deadlines at the top of the screen.** The next deadline sits at the top of the pill as a small chip with the time left (`3d`, `5h`, `42m`), beside whatever else it shows. As it comes near (within a day, or whatever you set) it takes the pill over with its title and a countdown, glowing amber, orange in the last hour and red once overdue, and the pill lights up a day, an hour and 15 minutes before and when it is due. Add them on the Deadlines widget on Home (`fri 17:00`, `tomorrow`, `in 3d`), in the command palette (`Report by fri 5pm`), with `notchctl deadline`, from your calendar (events whose title starts with `Due:` or with the DEADLINE category, and tasks with a due date) or from plugins. Complete or snooze them from the widget.
- **Widgets.** A countdown timer with a Pomodoro mode (focus and break sessions back to back), your own presets and any length you type (`12`, `1:30`, `90s`, `1h20m`), upcoming events from iCalendar (.ics) feeds, and a Stats tab with CPU, memory, GPU (with CPU and GPU temperatures where the PC reports them), network and battery.
- **A Home tab you arrange.** The pencil on Home switches to edit mode: drag widgets to reorder them, make each full or half width, remove them, and set each one up with its gear. **+ Add widget** offers the media, agents, timer and calendar cards plus clocks for any time zone, system stats, the latest shelf files and clipboard items, the weather (from Open-Meteo, no key needed; click it for the next hours, the week and more), notes, to-do lists (tick, edit, drag to reorder, clear done), launchers that open apps, folders or links, buttons that run commands (in the terminal or in the background), text from a web link or JSON field, and plugin cards. Media, agents and the like can hide while they have nothing to show. The notch grows to fit, up to about twice its usual height, then scrolls.
- **Plugins.** Small .NET libraries can add their own activities to the pill (drawn by Notch or as their own animated closed view, with their own entrance, movement and two-tone or moving glow), segments to the info strip, cards to a Plugins tab, widgets to Home and tabs of their own, drawn in the notch's style or with their own WPF controls, as well as commands and search results in the palette and hotkeys. See [Plugins](#plugins).
- **Update notices.** An installed copy checks this repository's releases and shows a notice in the pill when a newer one is ready. Nothing is installed until you press **Update Notch now** in settings. The notices can be switched off.
- **Hotkey.** Alt+Shift+N opens and closes the notch from any app. Change it, or switch it off, in settings.
- **Settings.** From the tray icon: start with Windows, update notices, which display to use, position and style, the hotkey, theme, look (including themes offered by plugins) and accent colour, what the pill shows, glow brightness, timer presets, calendar feeds, plugins.

## Install

Download `Notch-Setup-<version>.exe` from the [releases page](https://github.com/Brick-Bread/WNotch/releases) and run it. It installs for the current user without admin rights and needs nothing else preinstalled. The installer is not code-signed, so Windows SmartScreen will ask for confirmation.

The terminal uses the WebView2 runtime, which ships with Windows 11.

## Using it

- Hover over the pill (or click it) to expand it. Move away to close it. Scroll over the row of tab icons to go from tab to tab. The hotkey (Alt+Shift+N unless you changed it) opens it and keeps it open until you press it again or move the pointer onto the notch and away.
- **Shelf tab:** drag files from Explorer onto the pill; the notch opens and they land on the shelf. Drag a tile out to use the file, double-click to open it, right-click for more. A file that has been moved or deleted leaves the shelf by itself.
- **Terminal tab:** pick a folder, then a launcher button (`+ Claude`, `+ Codex`, `+ opencode`, `+ Shell` by default). Settings → Terminal buttons lets you edit them or add your own, such as a Codex fork or a second account with its own `CLAUDE_CONFIG_DIR`. While the terminal has keyboard focus the notch stays open; click any other window to close it.
- **Timer:** press a preset, or **+ Custom** and type a length; a bare number is minutes. Enter starts it, Esc cancels.
- **Tray icon:** left-click for settings, right-click to switch theme or quit.

Things to know:

- Windows still shows its own volume and brightness flyout next to the notch's. There is no supported way to turn it off.
- Brightness HUDs only work for built-in panels; external monitors do not report brightness changes.
- The hotkey only works when no other app, and not Windows itself, already uses the same keys; settings tells you when it is taken. Windows keeps most combinations with the Win key for itself.
- Dragging a file from the shelf into an Explorer folder on the same drive moves it there, as dragging between two folders does; hold Ctrl to copy.
- Calendar events come from .ics links. Google Calendar and Outlook both offer one in their sharing settings.
- Updates are checked shortly after start and every four hours. The installer is only taken from this repository's release downloads and is checked against the size and SHA-256 digest GitHub lists before it runs. Updates are never installed in the background: pressing **Update Notch now** downloads the installer and restarts the app. Copies not installed by the installer (development builds) neither check nor update.
- Agent status in Notch's own terminal relies on hooks the app passes when it starts a CLI (`--settings` for Claude, a `notify` override for Codex). Codex only reports the end of a turn, so its "working" state is inferred from terminal activity. For agents started elsewhere see [Agents anywhere](#agents-anywhere).
- Updates are checked against the size and SHA-256 digest GitHub lists. Once the maintainer has set an update signing key (`installer/new-update-key.ps1`), an installer also needs a valid signature from that key before it is run.

## Agents anywhere

Notch looks at the running programs every few seconds and lists any Claude Code, Codex, opencode, Gemini CLI or Aider session it finds, wherever it runs. Sessions that only run in the background of a desktop app (such as the Claude or Codex desktop apps' own servers) and one-shot `claude -p` runs are left out. Settings has a switch for it and one per agent.

What an agent is *doing* is known only when it reports it. In **Settings > Agents**, tick *Let agents report what they are doing, wherever they run*: Notch then adds its hooks to `~\.claude\settings.json` and `~\.codex\config.toml` (after showing you the files, keeping a backup of each next to it, and never replacing a `notify` command of your own). Unticking removes them again. Without this, an agent found elsewhere is listed as "Open" and does not light the pill.

The same hooks are how prompts reach the notch: Claude's `PermissionRequest` hook waits while the prompt is in the notch and gives Claude your answer. Claude shows its own prompt in the terminal meanwhile, and answering it there takes the prompt out of the notch. Inside a background subagent Claude waits for the hook before it asks in the terminal, which is why a prompt you leave alone goes back to the terminal after a while. Codex has no hook for its prompts, so it keeps asking in its own window. If you ticked the option before Notch could answer prompts, Notch adds the new hook by itself the next time it starts.

**opencode** (version 2) has no hook settings, so the same option puts one small file, `plugins\notch.js`, in opencode's config folder (`~\.config\opencode`, or `OPENCODE_CONFIG_DIR`) when opencode is installed. The plugin tells Notch when opencode starts working, asks for a permission, or finishes, so the pill shows *working*, *needs input* and *done* for opencode in Notch's terminal and in any other window. It also shows opencode's permission prompts in the notch and passes your answer back to opencode. It writes to a pipe only you can read and sends nothing over the network; unticking the option deletes the file, and a file called `notch.js` that is not Notch's is never touched. The plugin reports the folder a session works in, which is how Notch matches it to a window: two opencode windows in the same folder show the same state. If you ticked the option before this was added, untick and tick it once to add the opencode plugin. opencode 1.x is not supported.

### OpenChamber

OpenChamber runs an opencode server of its own, which loads Notch's opencode plugin from the same folder, so the option above covers it too. The plugin says when it runs inside OpenChamber, and each OpenChamber session is then listed on its own, with its title, a subagent's work counted with the session that started it. While none has reported, OpenChamber shows as "Open". Clicking a session opens it in OpenChamber with an `openchamber://session/…` link. Inside OpenChamber the plugin also reads each session's title from opencode, and nothing else.

The **OpenChamber ↗** button on the Terminal tab asks the OpenChamber desktop app, through the local server its own command line tool uses (the port in `~\.config\openchamber\settings.json`), for a new session in the chosen folder, and opens it. OpenChamber is started first when it is not running. If it cannot make the session, OpenChamber still comes up and you pick the folder there. The button shows only when OpenChamber is installed. Sessions are listed under *Show sessions open in the Claude, ChatGPT and OpenChamber apps* in Settings > Agents.

## Plugins

Browse the [plugin list on the website](https://brick-bread.github.io/WNotch/plugins.html) and press **Install**: Notch opens, shows who made the plugin and what it says it uses, and installs it only if you agree. It lands switched off. **Settings > Plugins > Browse plugins** shows the same list inside Notch. To get your own plugin listed, see [docs/publishing.md](docs/publishing.md).

A plugin is a folder in `%AppData%\Notch\plugins` holding a `plugin.json` and a .NET library. To install one from GitHub, type its repository (`owner/name` or a link) into the box under **Plugins** in Settings and press **Install**, then save. Entering `Brick-Bread/WNotch` installs the sample plugin. A plugin folder can also be copied in by hand (Settings has an **Open folder** button) and ticked in the same list.

Plugins are not sandboxed: they run inside Notch and can do anything Notch can, so only switch on plugins you trust. Notch does check them first. **Plugin checks** (new in 0.11):

- A plugin runs only after you approved its files. Switching one on shows who made it, what it says it uses and anything risky Notch noticed inside it; if the files change later, you are asked again.
- Notch looks inside a plugin's libraries, without running them, and refuses one that reads the keyboard, captures the screen, fakes keyboard or mouse input or reaches into other programs.
- The plugin list on the website can withdraw a plugin for being harmful; Notch stops it, even while it is running.
- **Stop all** in Settings (or "Stop all plugins" in the command palette) ends every plugin at once. `--no-plugins` starts Notch without any, and Notch does that by itself after it stopped while plugins were starting.
- What each plugin did (started, blocked, approved) is written to `%LocalAppData%\Notch\plugin-audit.log`.

These checks catch plugins that announce what they do; a determined author can hide it from a scan. They are a safeguard, not a sandbox: see [Plugin checks](docs/plugins.md#plugin-checks).

To write one and publish it on GitHub so others can install it by name, read the [plugin guide](docs/plugins.md). [`samples/BreakReminder`](samples/BreakReminder) is a complete example: a card that counts down to your next break and a nudge in the pill when it is due.

## Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows 10 2004 or later.

```
dotnet build
dotnet test
dotnet run --project src/Notch.App -- --demo
```

Development flags for `Notch.exe`:

| Flag | Effect |
|---|---|
| `--demo` | Fake media and a loop of fake activities, to see every pill state |
| `--pin-open` | Keep the notch expanded |
| `--tab=home\|terminal\|stats\|shelf\|clipboard\|plugins` | Start on that tab |
| `--open=claude\|codex\|opencode\|shell` | Start a terminal session at launch (any launcher button, by its id) |
| `--settings` | Open the settings window at launch |
| `--theme=dark\|light\|system` | Show that theme for this run without changing the saved setting |
| `--no-plugins` | Start without running any plugin (safe mode) |
| `--plugin-theme=<plugin id>/<theme id>` | Show a theme a plugin offers for this run (see the plugin guide) |
| `--style=notch\|island`, `--position=topcenter\|taskbarleft` | Show that style or position for this run without changing the saved settings |
| `--display=<n>` | Use display *n* (as numbered in settings) for this run, e.g. to keep a debug build off the screen an installed copy is on |
| `--shared-data` | Debug builds only: use the installed copy's settings, plugins and data instead of their own (`%AppData%\Notch-Debug`). Two copies then overwrite each other's settings, so do not run both. |
| `--plugin=<folder>` | Load a plugin from its build output and run it whether or not it is enabled; can be repeated |
| `--trace-hover` | Log pointer enter/leave, opening, closing, window resizes and the hotkey to `%LocalAppData%\Notch\hover.log`, to diagnose hover problems |
| `--software-render` | Draw without the GPU, which makes rendering-timing problems easier to reproduce |
| `--dev-reload` | Watch the app's own look files and restyle the running notch the moment they change; see [Editing the look live](#editing-the-look-live) |
| `--reload-from=<folder>` | With `--dev-reload`, the source checkout (or `Notch.App`, or its `Themes` folder) to watch, for an installed copy that has no source beside it |

### Editing the look live

Run with `--dev-reload` and the notch watches its own `Themes/Design.xaml` (fonts, sizes, radii), `Styles.xaml` (control styles) and `Dark.xaml`/`Light.xaml` (colours). Save any of them and the notch restyles at once, without a rebuild or restart — everything in the UI reads these dictionaries through `DynamicResource`, so swapping one takes effect immediately. A file that does not parse mid-edit is reported in the pill and the working look is kept.

```
dotnet run --project src/Notch.App -- --dev-reload --pin-open
```

This covers the look. To also pick up C# and structural XAML changes, run under the SDK's hot reload, which rebuilds and re-applies method bodies and markup as you edit:

```
dotnet watch --project src/Notch.App run -- --pin-open
```

Settings live in `%AppData%\Notch\settings.json` and the shelf in `shelf.json` beside it; unexpected errors are logged to `%LocalAppData%\Notch\errors.log`, and plugin starts, stops and failures to `%LocalAppData%\Notch\plugins.log`.

### Releasing

Set `<Version>` in `Directory.Build.props` to match the tag; installed copies compare it with the latest release to decide whether a newer release exists.

Pushing a tag such as `v0.2.0` runs `.github/workflows/release.yml`, which tests, publishes a self-contained build, builds the installer (`installer/build.ps1`, with the setup program in `src/Notch.Setup`) and attaches it to a GitHub release, together with the sample plugin as a zip. Running that workflow by hand builds the installer as a workflow artifact without releasing.

## Layout

| Project | Purpose |
|---|---|
| `src/Notch.App` | WPF app: the notch window, tabs, settings window, tray icon, xterm.js assets |
| `src/Notch.Core` | UI-free logic: activity arbitration, agent status, timer, calendar parsing, settings, the plugin API and loader |
| `src/Notch.Platform` | Windows integrations: media sessions, audio, power, Bluetooth, ConPTY, stats |
| `src/Notch.Hook` | Small helper the Claude and Codex CLIs run to report agent status to the app |
| `samples/BreakReminder` | Example plugin |
| `samples/NeonTheme` | Example plugin that offers a theme |
| `builtin/NewAgeTheme` | The New Age theme, a plugin that ships inside Notch (copied to `plugins
ew-age` next to Notch.exe) |
| `tests/Notch.Core.Tests` | xUnit tests for `Notch.Core` |
| `docs/plugins.md` | Guide to writing plugins |



## License

MIT. The terminal bundles [xterm.js](https://xtermjs.org) (MIT).

- made by Brick_Bread
