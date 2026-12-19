# Using Notch

- Hover over the pill (or click it) to expand it. Move away to close it. Scroll over the row of tab icons to go from tab to tab. The hotkey (Alt+Shift+N unless you changed it) opens it and keeps it open until you press it again or move the pointer onto the notch and away.
- **Shelf tab:** drag files from Explorer onto the pill; the notch opens and they land on the shelf. Drag a tile out to use the file, double-click to open it, right-click for more. A file that has been moved or deleted leaves the shelf by itself.
- **Terminal tab:** pick a folder, then a launcher button (`+ Claude`, `+ Codex`, `+ opencode`, `+ Shell` by default). Settings → Terminal buttons lets you edit them or add your own, such as a Codex fork or a second account with its own `CLAUDE_CONFIG_DIR`. While the terminal has keyboard focus the notch stays open; click any other window to close it.
- **Timer:** press a preset, or **+ Custom** and type a length; a bare number is minutes. Enter starts it, Esc cancels.
- **Tray icon:** left-click for settings, right-click to switch theme or quit.

## Things to know

- Windows still shows its own volume and brightness flyout next to the notch's. There is no supported way to turn it off.
- Brightness HUDs only work for built-in panels; external monitors do not report brightness changes.
- The hotkey only works when no other app, and not Windows itself, already uses the same keys; settings tells you when it is taken. Windows keeps most combinations with the Win key for itself.
- Dragging a file from the shelf into an Explorer folder on the same drive moves it there, as dragging between two folders does; hold Ctrl to copy.
- Calendar events come from .ics links. Google Calendar and Outlook both offer one in their sharing settings.
- Updates are checked shortly after start and every four hours. The installer is only taken from this repository's release downloads and is checked against the size and SHA-256 digest GitHub lists before it runs. Updates are never installed in the background: pressing **Update Notch now** downloads the installer and restarts the app. Copies not installed by the installer (development builds) neither check nor update.
- Agent status in Notch's own terminal relies on hooks the app passes when it starts a CLI (`--settings` for Claude, a `notify` override for Codex). Codex only reports the end of a turn, so its "working" state is inferred from terminal activity. For agents started elsewhere see [Agents anywhere](agents.md).
- Updates are checked against the size and SHA-256 digest GitHub lists. Once the maintainer has set an update signing key (`installer/new-update-key.ps1`), an installer also needs a valid signature from that key before it is run.

[Back to the README](../README.md)
