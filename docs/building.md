# Building and releasing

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

## Editing the look live

Run with `--dev-reload` and the notch watches its own `Themes/Design.xaml` (fonts, sizes, radii), `Styles.xaml` (control styles) and `Dark.xaml`/`Light.xaml` (colours). Save any of them and the notch restyles at once, without a rebuild or restart — everything in the UI reads these dictionaries through `DynamicResource`, so swapping one takes effect immediately. A file that does not parse mid-edit is reported in the pill and the working look is kept.

```
dotnet run --project src/Notch.App -- --dev-reload --pin-open
```

This covers the look. To also pick up C# and structural XAML changes, run under the SDK's hot reload, which rebuilds and re-applies method bodies and markup as you edit:

```
dotnet watch --project src/Notch.App run -- --pin-open
```

Settings live in `%AppData%\Notch\settings.json` and the shelf in `shelf.json` beside it; unexpected errors are logged to `%LocalAppData%\Notch\errors.log`, and plugin starts, stops and failures to `%LocalAppData%\Notch\plugins.log`.

## Releasing

Set `<Version>` in `Directory.Build.props` to match the tag; installed copies compare it with the latest release to decide whether a newer release exists.

Pushing a tag such as `v0.2.0` runs `.github/workflows/release.yml`, which tests, publishes a self-contained build, builds the installer (`installer/build.ps1`, with the setup program in `src/Notch.Setup`) and attaches it to a GitHub release, together with the sample plugin as a zip. Running that workflow by hand builds the installer as a workflow artifact without releasing.

## Layout of the repository

| Project | Purpose |
|---|---|
| `src/Notch.App` | WPF app: the notch window, tabs, settings window, tray icon, xterm.js assets |
| `src/Notch.Core` | UI-free logic: activity arbitration, agent status, timer, calendar parsing, settings, the plugin API and loader |
| `src/Notch.Platform` | Windows integrations: media sessions, audio, power, Bluetooth, ConPTY, stats |
| `src/Notch.Hook` | Small helper the Claude and Codex CLIs run to report agent status to the app |
| `samples/BreakReminder` | Example plugin |
| `samples/NeonTheme` | Example plugin that offers a theme |
| `builtin/NewAgeTheme` | The New Age theme, a plugin that ships inside Notch (copied to `plugins\new-age` next to Notch.exe) |
| `tests/Notch.Core.Tests` | xUnit tests for `Notch.Core` |
| `docs/` | Guides: using Notch, agents, automation, plugins, publishing, building |

[Back to the README](../README.md)
