<p align="center">
  <img src=".github/media/hero.png" alt="WNotch: a Dynamic Island for Windows 11" width="100%">
</p>

<p align="center">
  <a href="https://github.com/Brick-Bread/WNotch/releases/latest"><img src="https://img.shields.io/github/v/release/Brick-Bread/WNotch?style=for-the-badge&label=release&color=8b5cf6" alt="Latest release"></a>
  <a href="https://github.com/Brick-Bread/WNotch/releases"><img src="https://img.shields.io/github/downloads/Brick-Bread/WNotch/total?style=for-the-badge&color=0ea5e9" alt="Downloads"></a>
  <img src="https://img.shields.io/badge/Windows-11-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 10">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Brick-Bread/WNotch?style=for-the-badge&color=22c55e" alt="MIT licence"></a>
</p>

<p align="center">
  <b>A black pill at the top of your screen that comes alive with whatever your PC is doing:</b><br>
  music, coding agents, timers, deadlines, system HUDs and anything plugins add.<br>
  Hover to open it. Move away to close it. It never takes focus and hides itself for games.
</p>

<p align="center">
  <a href="https://github.com/Brick-Bread/WNotch/releases/latest"><b>⬇ Download for Windows</b></a>
  &nbsp;·&nbsp;
  <a href="https://brick-bread.github.io/WNotch/">Website</a>
  &nbsp;·&nbsp;
  <a href="https://brick-bread.github.io/WNotch/plugins.html">Plugins</a>
  &nbsp;·&nbsp;
  <a href="docs/features.md">Every feature</a>
</p>

<br>

<p align="center">
  <img src="site/themes/minimal-dark/home.webp" alt="The open notch: music, timer and calendar" width="88%">
</p>

## ✨ Highlights

<table>
  <tr>
    <td width="50%" valign="top">
      <img src="site/themes/minimal-dark/pill-media.webp" alt="Music in the pill">
      <h3>🎵 Music that glows</h3>
      Whatever is playing (Spotify, a browser tab, any app) shows with its artwork. The pill's rim glows in two colours taken from the album art and pulses to the beat. Play, pause, skip and seek without leaving what you are doing.
    </td>
    <td width="50%" valign="top">
      <img src="site/themes/minimal-dark/pill-agent-needs-input.webp" alt="A coding agent that needs input">
      <h3>🤖 Your coding agents, at a glance</h3>
      Claude Code, Codex, opencode, Gemini CLI, Aider and OpenChamber are found wherever they run. The pill shimmers while they work, beats amber when one needs you, and goes green when it is done. Answer their permission prompts right from the notch.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <img src="site/themes/minimal-dark/stats.webp" alt="System stats">
      <h3>📊 Much more when closed</h3>
      The info strip lets the closed pill grow wide, with the clock, weather, battery, agents, your next event or deadline, a running timer, song progress and CPU, split by thin dividers. You pick what shows and in what order.
    </td>
    <td width="50%" valign="top">
      <img src="site/themes/new-age/home.webp" alt="The New Age theme">
      <h3>🎨 Make it yours</h3>
      A notch or a floating island, at the top of the screen or in the taskbar. Dark, light or following Windows, an accent colour, four styles (Ultra minimal, Glassy &amp; vivid, Playful &amp; bold, Sharp &amp; techy), smooth, bouncy, snappy or gentle motion, and themes from plugins. Home is a bento grid of tiles you size and arrange, and the notch opens to the same width it has when closed.
    </td>
  </tr>
</table>

<details>
<summary><b>…and a lot more</b></summary>
<br>

| | |
|---|---|
| 🖥️ **Terminal in the notch** | A real terminal that runs `claude`, `codex`, `opencode` or PowerShell in any folder |
| 🗂️ **Shelf** | Drag files onto the pill to set them aside, then drag them out where you need them |
| ⏱️ **Timer & Pomodoro** | Presets or any length you type (`12`, `1:30`, `1h20m`), with focus and break sessions |
| 📅 **Calendar & deadlines** | Upcoming events from .ics feeds, and deadlines that take the pill over as they get close |
| 🔍 **Command palette** | Alt+Shift+P searches everything: timers, tabs, agents, plugin commands |
| 📋 **Clipboard history** | Search, pin and copy again; private copies from password managers are never kept |
| 🔊 **System HUDs** | Volume, audio output, brightness, charging, low battery, Bluetooth and Caps Lock |
| 🧩 **Home you arrange** | Weather, clocks, notes, to-dos, launchers, stats and plugin widgets, in your order |
| 🔔 **Notifications** | Optional: who a Windows notification is from, never the message |
| ⚙️ **Scriptable** | `notch://` links, the `notchctl` command and a local webhook |

The full list is in **[docs/features.md](docs/features.md)**.

</details>

## 🚀 Install

1. Download **`Notch-Setup-<version>.exe`** from the [latest release](https://github.com/Brick-Bread/WNotch/releases/latest).
2. Run it. It installs for your user only, needs no admin rights and nothing else preinstalled.
3. Hover over the pill at the top of your screen. That's it.

> [!NOTE]
> The installer isn't code-signed yet, so Windows SmartScreen asks you to confirm (**More info → Run anyway**). Updates show up as a notice in the pill and are only installed when you press **Update Notch now**.

**Shortcuts:** <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>N</kbd> opens and closes the notch, <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>P</kbd> opens the command palette. Left-click the tray icon for settings.

## 🧩 Plugins

Browse the **[plugin list](https://brick-bread.github.io/WNotch/plugins.html)** and press **Install**, or find them in **Settings → Plugins → Browse plugins**. Notch shows who made a plugin and what it says it uses, scans it before it runs, and asks before switching it on.

| Plugin | What it does |
|---|---|
| [Glow visualizer](https://github.com/Brick-Bread/wnotch-glow-visualizer) | Turns the glow into a music visualiser with eight animations |
| [PayNow sales](https://github.com/Brick-Bread/wnotch-paynow) | Celebrates every sale on your PayNow store in the pill |
| [UnstableMC](https://github.com/Brick-Bread/wnotch-unstablemc) | Players online, next KOTH, daily restart and store sales |
| [Calagopus servers](https://github.com/Brick-Bread/wnotchcalagopus) | Keeps an eye on the servers on a Calagopus panel |
| [Notch Glass](https://github.com/Brick-Bread/wnotch-glass) · [Catppuccin](https://github.com/Brick-Bread/wnotch-catppuccin) | Glass and Catppuccin themes for the whole notch |
| [WNotch-AgentStats](https://github.com/tinywifi/WNotch-AgentStats) | Coding-agent accounts and usage |

**Write your own** in C#: plugins can add activities with their own animated closed views, info strip segments, Home widgets, tabs, palette commands, hotkeys, glow animations and whole themes. Start with the **[plugin guide](docs/plugins.md)** and the [Break reminder sample](samples/BreakReminder), then [publish it](docs/publishing.md).

## 📚 Docs

| | |
|---|---|
| [Everything Notch does](docs/features.md) | The full feature list |
| [Using Notch](docs/using.md) | The tabs, the shelf, the terminal, and things worth knowing |
| [Agents anywhere](docs/agents.md) | How agents are found, the hooks, opencode and OpenChamber |
| [Automation](docs/automation.md) | `notch://` links, `notchctl` and the webhook |
| [Writing plugins](docs/plugins.md) · [Publishing](docs/publishing.md) | The plugin API, themes and getting listed |
| [Building and releasing](docs/building.md) | Building from source, development flags, editing the look live |

## 🛠️ Building

```powershell
dotnet build
dotnet test
dotnet run --project src/Notch.App -- --demo
```

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows 10 2004 or later. Development flags, live look editing and releasing are in **[docs/building.md](docs/building.md)**.

## 📄 Licence

MIT. The terminal bundles [xterm.js](https://xtermjs.org) (MIT); Notch ships the [Inter](https://rsms.me/inter/) font (SIL Open Font Licence).

<p align="center"><sub>Made by <a href="https://github.com/Brick-Bread">Brick_Bread</a></sub></p>
