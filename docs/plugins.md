# Writing plugins for Notch

A plugin is a small .NET library that Notch loads at start. It can:

- show **activities** in the pill, with a glyph or image, text, a progress bar and a glow;
- show **cards** on a Plugins tab in the expanded notch, which can react to clicks;
- show **pages**: tabs of their own with figures, buttons, an interactive console or free-form content (text, tables, charts, switches, sliders, text boxes);
- draw the **glow** around the pill themselves, for example as a music visualiser, and read how loud the PC's sound is;
- add **options** that users change in Notch's Settings, react to what the notch is doing, and talk to other plugins;
- keep **settings** and files between runs, and write to a log.

This guide walks through a first plugin, then documents every part of the API. A complete working example is in [`samples/BreakReminder`](../samples/BreakReminder); [`samples/NeonTheme`](../samples/NeonTheme) is a theme and [Glow visualizer](https://github.com/Brick-Bread/wnotch-glow-visualizer) (its own repository) turns the glow into a music visualiser.

- [Before you start](#before-you-start)
- [Your first plugin](#your-first-plugin)
- [How a plugin is packaged](#how-a-plugin-is-packaged)
- [The manifest: plugin.json](#the-manifest-pluginjson)
- [Lifecycle](#lifecycle)
- [Activities: the pill](#activities-the-pill)
- [Cards: the Plugins tab](#cards-the-plugins-tab)
- [Widgets: the Home tab](#widgets-the-home-tab)
- [Pages: tabs with a console](#pages-tabs-with-a-console)
- [The command palette](#the-command-palette)
- [Hotkeys](#hotkeys)
- [The notch's state, notices and messages between plugins](#the-notchs-state-notices-and-messages-between-plugins)
- [Themes: restyling the whole notch](#themes-restyling-the-whole-notch)
- [The glow and the sound: visualisers](#the-glow-and-the-sound-visualisers)
- [Settings and files](#settings-and-files)
- [Logging](#logging)
- [Threading and errors](#threading-and-errors)
- [Dependencies](#dependencies)
- [Developing and debugging](#developing-and-debugging)
- [Installing and sharing](#installing-and-sharing)
- [Publishing on GitHub](#publishing-on-github)
- [Compatibility](#compatibility)
- [Troubleshooting](#troubleshooting)

## Before you start

**Plugins are trusted code.** A plugin runs inside the Notch process with everything the user can do: files, network, other programs. There is no sandbox. For that reason Notch never runs a plugin just because it is installed; the user has to switch it on in Settings. Only install plugins whose source you trust, and say clearly what yours does.

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a copy of Notch (installed, or built from this repository).

## Your first plugin

This plugin shows the time on a card and flashes a message in the pill when it starts.

**1. Create a class library.**

```
dotnet new classlib -n HelloNotch -f net10.0
```

**2. Reference Notch.Core.** Edit `HelloNotch.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <!-- Makes the build output a complete plugin folder; see "Dependencies". -->
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>

  <ItemGroup>
    <!-- The API lives in Notch.Core.dll, next to Notch.exe. Notch supplies it at run time,
         so it must not be copied into the plugin's folder (Private=false). -->
    <Reference Include="Notch.Core">
      <HintPath>$(LocalAppData)\Programs\Notch\Notch.Core.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <None Update="plugin.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

</Project>
```

If you work inside a clone of this repository, use a project reference instead, as the sample does:

```xml
<ProjectReference Include="..\..\src\Notch.Core\Notch.Core.csproj">
  <Private>false</Private>
  <ExcludeAssets>runtime</ExcludeAssets>
</ProjectReference>
```

**3. Add `plugin.json`** next to the project file:

```json
{
  "id": "yourname.hello",
  "name": "Hello Notch",
  "version": "1.0.0",
  "description": "Shows the time on a card.",
  "assembly": "HelloNotch.dll",
  "apiVersion": 1
}
```

**4. Write the plugin.** Replace `Class1.cs`:

```csharp
using Notch.Core.Activities;
using Notch.Core.Plugins;

namespace HelloNotch;

public sealed class HelloPlugin : INotchPlugin
{
    private Timer? _timer;

    public void Start(IPluginHost host)
    {
        // A short notice in the pill. Transient activities go away by themselves.
        host.Activities.Publish(new Activity
        {
            Id = "hello",
            Tier = ActivityTier.Transient,
            Title = "Hello from a plugin",
            Glyph = "",
            Glow = new Glow(GlowColor.Violet, GlowPattern.Flash),
            Lifetime = TimeSpan.FromSeconds(4),
        });

        // A card on the Plugins tab, refreshed every second.
        _timer = new Timer(_ =>
        {
            try
            {
                host.Cards.Set(new PluginCard
                {
                    Id = "clock",
                    Label = "Time",
                    Value = DateTime.Now.ToString("T"),
                });
            }
            catch (Exception e)
            {
                host.Log.Error("Could not update the clock.", e);
            }
        }, null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    public void Stop() => _timer?.Dispose();
}
```

**5. Build and run it** without installing anything:

```
dotnet build
"%LocalAppData%\Programs\Notch\Notch.exe" --plugin=bin\Debug\net10.0
```

Quit a running Notch from its tray icon first; a second copy exits immediately. `--plugin=` loads the plugin from that folder for this run only and treats it as enabled. Hover over the pill and open the **Plugins** tab to see the card.

## How a plugin is packaged

A plugin is one folder:

```
yourname.hello\
  plugin.json          the manifest (required)
  HelloNotch.dll       the assembly named in the manifest (required)
  HelloNotch.deps.json written by the build; lets Notch find the plugin's dependencies
  ...                  any libraries the plugin uses
```

Installed plugins live in `%AppData%\Notch\plugins\`, one folder each. The folder's name does not matter; the manifest's `id` identifies the plugin. Folders without a `plugin.json` are ignored.

The assembly must contain **exactly one public, non-abstract class that implements `INotchPlugin`** and has a public parameterless constructor. That class is the entry point.

## The manifest: plugin.json

Notch reads the manifest to list a plugin in Settings before running any of its code.

| Property | Required | Meaning |
|---|---|---|
| `id` | yes | Unique, permanent identifier. Lowercase letters and digits in groups separated by `.` or `-`, at most 64 characters, e.g. `yourname.build-status`. Prefix it with your name to avoid clashes. It names the plugin's data folder, so changing it loses the plugin's settings. |
| `name` | yes | Shown in Settings. |
| `assembly` | yes | File name of the plugin's `.dll`, in the same folder. No paths. |
| `apiVersion` | yes | The plugin API version the plugin was written for. Currently `13`. See [Compatibility](#compatibility). |
| `version` | no | The plugin's own version, shown in Settings. |
| `author` | no | Shown in the plugin's tooltip in Settings. |
| `description` | no | Shown in the plugin's tooltip in Settings. |
| `repository` | no | Where the plugin is published, as `owner/name`. Lets Notch look for updates to a copy that was not installed from GitHub. A plugin installed from GitHub is checked without it. |
| `settings` | no | Options the user can change in Notch's Settings window; see [Settings and files](#settings-and-files). |
| `permissions` | no | What the plugin uses, as a list of words: `network`, `filesystem`, `terminal`, `shell`, `notifications`, `clipboard`, `audio`. Shown to the user before the plugin is installed from the plugin list. See below. |

**`permissions` is disclosure, not a limit.** (Notch does look inside your plugin before it runs; see [Plugin checks](#plugin-checks).) A plugin is .NET code running as the user, so Notch cannot stop it doing anything the user can. The list lets people see what you say the plugin does before they install it, and a plugin that lists nothing is shown as "does not say what it uses". Be honest: list what your plugin really does. Adding the property needs no new `apiVersion`; older Notch versions ignore it.

Property names are not case-sensitive. Comments and trailing commas are accepted. Unknown properties are ignored.

A manifest that cannot be used (missing property, invalid id, an id another installed plugin already has, an `apiVersion` newer than Notch offers) is listed in Settings, greyed out, with the reason.

## Lifecycle

```csharp
public interface INotchPlugin
{
    void Start(IPluginHost host);
    void Stop();
}
```

1. **Discovery.** At start, and each time the settings window opens, Notch reads the manifests in the plugins folder. No plugin code runs.
2. **Start.** For each plugin the user has enabled, Notch loads the assembly, creates the entry-point class and calls `Start(host)`. This happens shortly after the app starts, or when the user enables the plugin and saves settings.
3. **Running.** The plugin does its work on its own timers, tasks and event handlers, calling into `host`.
4. **Stop.** When the user disables the plugin or Notch exits, Notch calls `Stop()`. Afterwards it removes any activities and cards the plugin left behind, and ignores further calls the plugin makes on `host`.

Things to know:

- `Start` should return quickly. Start long work on a background task instead of doing it inline.
- If the constructor or `Start` throws, the plugin is marked as failed, everything it published is removed, and the error is shown in Settings and written to the log. To retry, the user switches the plugin off and on again.
- A plugin that is disabled and enabled again in the same session gets a **new instance** of its class, but its assembly stays loaded, so `static` fields keep their values. Do not keep state in statics.
- Because assemblies stay loaded, Notch has to be restarted to pick up a new build of a plugin that has already been started.
- When Notch updates itself it restarts, which stops and starts all plugins.

`IPluginHost` is the plugin's only connection to Notch:

| Member | Purpose |
|---|---|
| `Manifest` | The plugin's own `plugin.json`. |
| `PluginDirectory` | The folder the plugin was loaded from. Read-only by convention; an update replaces it. |
| `DataDirectory` | A folder for the plugin's own files. Created on first access. |
| `Activities` | [Activities: the pill](#activities-the-pill) |
| `Cards` | [Cards: the Plugins tab](#cards-the-plugins-tab) |
| `Pages` | [Pages: tabs with a console](#pages-tabs-with-a-console) |
| `Widgets` | [Widgets: the Home tab](#widgets-the-home-tab) |
| `Palette` | [The command palette](#the-command-palette) |
| `Hotkeys` | [Hotkeys](#hotkeys) |
| `Shell` | [The notch's state, notices and messages between plugins](#the-notchs-state-notices-and-messages-between-plugins) |
| `Bus` | [The notch's state, notices and messages between plugins](#the-notchs-state-notices-and-messages-between-plugins) |
| `Themes` | [Themes: restyling the whole notch](#themes-restyling-the-whole-notch) |
| `Glow` | [The glow and the sound: visualisers](#the-glow-and-the-sound-visualisers) |
| `Audio` | [The glow and the sound: visualisers](#the-glow-and-the-sound-visualisers) |
| `Settings` | [Settings and files](#settings-and-files) |
| `Log` | [Logging](#logging) |

## Activities: the pill

An activity is one thing the pill can show. Several can exist at once (music playing, a timer running, your plugin's status); Notch shows the most important one.

```csharp
host.Activities.Publish(new Activity
{
    Id = "build",
    Tier = ActivityTier.Ongoing,
    Title = "Building",
    Detail = "42%",
    Glyph = "",
    Glow = new Glow(GlowColor.Cyan, GlowPattern.Breathe, 0.8),
});

host.Activities.Remove("build");
```

| `Activity` property | Meaning |
|---|---|
| `Id` | Required. Identifies the activity within your plugin. Publishing the same id again updates it in place. Use a small, fixed set of ids. |
| `Tier` | Required. Its priority and behaviour; see below. |
| `Title` | Required. The main text. |
| `Detail` | Secondary text on the right, e.g. a time or a state. |
| `Glyph` | One character from the [Segoe Fluent Icons](https://learn.microsoft.com/windows/apps/design/style/segoe-fluent-icons-font) font, e.g. `""`. |
| `Image` | PNG or JPEG bytes shown instead of the glyph, e.g. a cover or avatar. Drawn at 22 × 22. |
| `Progress` | 0 to 1. On a `Transient` activity it draws a bar in place of `Detail`. |
| `Glow` | The light around the pill while this activity is the one showing. Null for none. |
| `Lifetime` | `Transient` only: how long it shows. Default 2 seconds. |
| `CountingFrom` | A moment, such as when a stopwatch started. Notch shows the time since then, such as "1:23:45", and keeps it ticking in place of `Detail`, so a running clock needs no update each second. To pause it, publish again with the stopped time as `Detail` and no clock. Also on `PluginCard` and `PluginStat`, in place of `Value`. API 9. |
| `Order` | `Glance` only: its place in the glance row, lower first; equal orders stand in the order of their ids. API 10. |
| `OpensPage` | The `Id` of one of your pages. Clicking the pill while this activity shows opens that page instead of Home (also when the pointer has just opened the notch on its way to the click). API 9. |
| `PillView` | Your own closed view: a function returning a WPF `FrameworkElement`, drawn in the middle of the closed pill in place of the glyph, title and detail. See [Custom closed views](#custom-closed-views). API 12. |
| `PillWidth` | How wide the pill is while it shows this activity, in DIPs, ends included (120 to 600). Null for Notch's usual width. API 12. |
| `PillEntrance` | How the activity comes into the pill: `Fade`, `Slide`, `Pop`, `Bounce` or `Blur`. `Default` lets Notch choose. API 12. |
| `PillEffect` | A movement it keeps making while it is in the pill: `Float`, `Pulse`, `Shake` (a short wiggle every few seconds) or `Glint` (a band of light passing over it). `Default` lets Notch choose; `None` keeps it still. API 12. |

**Tiers** decide which activity the pill shows. A higher tier always wins; within a tier, the most recently published wins. Updating an activity does not count as publishing it again, so a ticking progress value will not push your activity in front of others.

| Tier | Use for | Goes away |
|---|---|---|
| `Ongoing` | Background state: something is running. | When you remove it. |
| `Attention` | Something needs the user: finished, failed, waiting for input. | When you remove it. |
| `Transient` | A brief notice. The pill enlarges for it. | By itself, after `Lifetime`. |
| `Glance` | A figure to keep in view all day: a stopwatch, a player count, a build status. API 10. | When you remove it. |

**The glance row.** `Glance` ranks below every other tier, and it is the one tier that shares: while nothing else has the pill, every glance activity, from every plugin and the webhook, is drawn side by side in it, as its glyph (or `Image`) and its `Title`, or its clock when it has `CountingFrom`. They stand in `Order`, up to six, and the pill grows to fit them. Music, a timer, an agent or a pop-up takes the pill as usual, and the row comes back when they are gone. `Detail`, `Progress` and `Glow` are not drawn in the row; with `CountingFrom`, the `Title` becomes the item's tooltip. Clicking an item opens that item's `OpensPage`, so two plugins in the row each lead to their own page. Keep the title short (a few words; longer ones are cut off), and use one activity per figure rather than putting several in one title.

```csharp
host.Activities.Publish(new Activity
{
    Id = "players",
    Tier = ActivityTier.Glance,
    Title = $"{count} playing",
    Glyph = "\uE9D9",
    Order = 20,
    OpensPage = "island",
});
```

Use `Attention` sparingly and always give the user a way to clear it (a card click, or remove it once the condition has passed), otherwise it hides everything in the lower tier indefinitely.

**Glow** is `new Glow(color, pattern, strength)`. `GlowColor` has presets (`White`, `Blue`, `Cyan`, `Green`, `Amber`, `Orange`, `Red`, `Yellow`, `Violet`) or takes RGB bytes: `new GlowColor(0xFF, 0x4F, 0xA3)`. `strength` is 0 to 1 and defaults to 1.

| Pattern | Looks like | Convention in Notch |
|---|---|---|
| `Steady` | Constant light | Done, idle but present |
| `Breathe` | Slow rise and fall | Work in progress |
| `Pulse` | Quick, strong beats | Needs the user |
| `Flash` | Bright burst that settles | One-off event |
| `Audio` | Follows the loudness of what the PC is playing | Media |
| `Heartbeat` | Two quick beats and a rest (API 12) | Needs the user, gently |
| `Custom` | Your own curve: `Keyframes` (brightnesses 0 to 1, blended smoothly) looped over `Period` seconds (API 12) | Anything else |

A glow can also have a second colour and move along the pill (API 12). Set them with an initializer:

```csharp
Glow = new Glow(GlowColor.Cyan, GlowPattern.Breathe, 0.8)
{
    Accent = GlowColor.Violet,      // blends from Color at the left of the pill to Accent at the right
    Motion = GlowMotion.Shimmer,    // a brighter patch glides from end to end and back
    Period = 4,                     // seconds per round of the motion (or of Keyframes)
},

// A custom brightness curve: up quickly, a long tail, repeated every 2.5 seconds.
Glow = new Glow(GlowColor.Red, GlowPattern.Custom) { Keyframes = [0.1, 1, 0.6, 0.3, 0.1], Period = 2.5 },
```

| `Glow` property | Meaning |
|---|---|
| `Accent` | A second colour: the light runs from `Color` on the left to this on the right. Null for one colour. |
| `Motion` | `None`; `Shimmer` (a bright patch glides back and forth); `Sweep` (a bright band crosses from left to right, again and again); `Drift` (the two colours slowly trade places). |
| `Keyframes` | For `GlowPattern.Custom`: two to 64 brightnesses, spread evenly over `Period` and blended smoothly. |
| `Period` | Seconds for one round of `Keyframes` or of `Motion` (0.2 to 60). Null for the usual pace. |

Notch draws every glow in layers: a soft bloom carrying the colours along the pill, a wide halo, a tight core and a crisp lit rim. Changes of colour, brightness and motion blend over rather than switch. Notch's own activities use these too: an agent at work shimmers cyan into blue, one that needs you beats amber into orange, and music drifts between two colours from its album art.

The user can change the overall glow brightness, or turn glows off, in Settings; plugins do not need to handle that.

### Custom closed views

`PillView` lets an activity draw the middle of the closed pill itself (API 12). It works like a widget's `View`: a function that returns a `System.Windows.FrameworkElement`, called on the UI thread when the activity first takes the pill and again only when you publish it with a different function. Keep the function and change the element (on its `Dispatcher`) to update it, so it keeps its state and its own animations run on. The element is laid out about 20 DIPs tall (26 at most) and as wide as `PillWidth` less the pill's ends, so let it stretch sideways. It is used for `Ongoing` and `Attention` activities; `Glance` and `Transient` ones are always drawn by Notch. Your plugin needs `net10.0-windows` and `<UseWPF>true</UseWPF>` for this, as for widgets drawn with WPF.

```csharp
var meter = new MyMeter();                 // your own control, animating itself as it likes
Func<object> view = () => meter;
host.Activities.Publish(new Activity
{
    Id = "build",
    Tier = ActivityTier.Ongoing,
    Title = "Building",                    // still used for the tooltip, the palette and accessibility
    PillView = view,
    PillWidth = 340,
    PillEntrance = PillEntrance.Pop,
    PillEffect = PillEffect.Glint,
});
```

Entrances and effects work for every activity, with or without a view of your own; only the activity in the middle moves, never the info strip beside it. Notch leaves them out when the user picked the Gentle animation style.

### Info strip segments

While the user has the info strip on (Settings > Pill), the closed pill shows small segments either side of its activity, between dividers: the clock, the weather, the battery and so on. `host.Pill` adds segments of your own (API 12). The user places "Plugin segments" among Notch's own in the same list, and can switch them off.

```csharp
host.Pill.SetSegment(new PluginPillSegment
{
    Id = "players",
    Glyph = "\uE716",
    Text = "12",
    Detail = "online",
    Color = GlowColor.Green,
    Progress = 0.4,                        // optional: a small bar after the text
});

host.Pill.RemoveSegment("players");
```

| `PluginPillSegment` property | Meaning |
|---|---|
| `Id`, `Text` | Required. Setting the same id again updates the segment. Keep the text short; it is cut off past about 160 DIPs. |
| `Detail` | A quieter text after it, such as a unit. |
| `Glyph` | A Segoe Fluent Icons character before the text. |
| `Color`, `TintText` | Colours the glyph and the bar, and with `TintText` the text too. Deepened in the light theme. |
| `Progress` | 0 to 1 for a small bar. |
| `Order` | Place among all plugins' segments, lower first. |
| `View` | Your own element in place of the glyph and texts, at most 18 by 220 DIPs. Called on the UI thread each time you set the segment. |
| `ToolTip` | A longer description of the segment. The closed pill opens when the pointer reaches it, so this is rarely seen; put what matters in `Text` and `Detail`. |

A plugin can have four segments. Segments that do not fit within the widest the user lets the pill grow are left out, lowest priority first.

**Ids are private to your plugin.** Notch stores your activity as `plugin.<plugin id>.<your id>`, so `"status"` in your plugin cannot collide with the app's activities or another plugin's. Pass your own short id to `Remove`. `Clear()` removes everything your plugin has published.

## Cards: the Plugins tab

The expanded notch gets a **Plugins** tab while at least one plugin has a card. Cards are laid out three to a row in the order they were first added, across all plugins.

```csharp
host.Cards.Set(new PluginCard
{
    Id = "status",
    Label = "Build",
    Value = "Passing",
    Detail = "main, 4 minutes ago",
    Progress = null,
    Color = GlowColor.Green,
    Clicked = () => OpenBuildPage(),
});
```

| `PluginCard` property | Meaning |
|---|---|
| `Id` | Required. Identifies the card within your plugin. `Set` with the same id replaces the card in place. |
| `Label` | Required. Small caption at the top. |
| `Value` | The headline, large, on one line. Keep it short; long text is cut off with an ellipsis. |
| `Detail` | Smaller text below the value. It wraps; about two lines fit. |
| `Progress` | 0 to 1 draws a bar along the bottom. Null for no bar. |
| `Color` | A `GlowColor` for the value and the bar. Null (the default) uses the notch's own colours. Notch deepens it in the light theme so it stays readable. Needs API version 2. |
| `Clicked` | Called when the user clicks the card. Null makes the card non-interactive. |

A card is plain data: the plugin describes it and Notch draws it in its own style, so plugins need no UI framework and keep working when the notch's look changes. To change a card, call `Set` again with the new values. `Remove(id)` and `Clear()` take cards away.

`Clicked` runs on a background thread, not the UI thread. An exception it throws is logged and otherwise ignored.

There is currently no way to learn whether the tab is on screen, so update cards on a modest schedule: once a second at most, and less often for anything that costs something to compute or fetch.

## Deadlines

A plugin can hand Notch deadlines, such as a ticket's due date or a build that must ship by Friday. They show with the user's own: the next one sits at the top of the pill, takes the pill over as it comes near, lights up a day, an hour and a quarter of an hour before and when due, and is listed on the Deadlines widget on Home. Needs API version 11.

```csharp
host.Deadlines.Set(new PluginDeadline
{
    Id = "release",
    Title = "Ship 2.0",
    Due = new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.FromHours(1)),
    Detail = "acme/app",
});
```

`Set` with the same `Id` replaces the deadline; `Remove(id)` and `Clear()` take them away, and Notch removes them all when the plugin stops. A plugin can show up to 50. The user can complete one, which hides it until you set it with another due time, or snooze it. Titles are cut to 120 characters, details to 200.

## Widgets: the Home tab

A plugin can offer kinds of widget for the Home tab. They appear in the **Add widget** picker beside the built-in ones, and the user places, moves, sizes, sets up and removes them in Home's edit mode like any other. There can be several widgets of one kind, each with its own settings. Needs API version 8.

```csharp
host.Widgets.Register(new PluginWidgetType
{
    Id = "build",
    Name = "Build status",
    Description = "The last build of a branch",
    Glyph = "",
    Options = [new WidgetOption("branch", "Branch", WidgetOptionType.Text, "main")],
    Placed = widget => Refresh(widget),
    OptionsChanged = widget => Refresh(widget),
    Removed = widget => Forget(widget.Id),
    VisibleChanged = (widget, visible) => Pause(widget.Id, !visible),
});

void Refresh(PluginWidget widget) => host.Widgets.Show(widget.Id, new PluginWidgetContent
{
    Title = $"Build · {widget.Option("branch")}",
    Blocks =
    [
        new PluginValueRow { Label = "Status", Value = "Passing", Color = GlowColor.Green },
        new PluginButtons { Actions = [new PluginAction { Label = "Rerun", Clicked = Rerun }] },
    ],
});
```

| `PluginWidgetType` property | Meaning |
|---|---|
| `Id` | Required. Identifies the kind within your plugin. It is kept in the user's layout, so do not change it between versions. |
| `Name` | Required. What the picker and edit mode call it. |
| `Description` | One line for the picker. |
| `Glyph` | A Segoe Fluent Icons character for the picker and edit mode. |
| `FullWidth` | A new widget takes a whole row instead of half of one. The user can change it. |
| `Single` | Only one widget of this kind can be on Home. |
| `Options` | Settings under the widget's gear, as `WidgetOption`s: `Text`, `Lines`, `Toggle` (`"true"` or `"false"`) or `Choice` (give `Choices`). When there are any, the form opens as soon as the widget is added. |
| `Placed` | A widget of this kind is on Home: just added, or already there when your plugin started. Show something for it. |
| `Removed` | The user took it off Home. |
| `OptionsChanged` | The user saved its settings. |
| `VisibleChanged` | Home came on screen (`true`) or went off it (`false`). There is no need to keep widgets up to date while they cannot be seen. |

Each callback gets a `PluginWidget`: its `Id` (stays the same across restarts), its `TypeId`, and its `Options`, with the default for any the user has not set; `Option(key)` reads one. `host.Widgets.Placed` lists all of your widgets on Home now.

`host.Widgets.Show(id, content)` sets what one widget shows, and can be called again whenever it changes. A widget shows "Loading…" until the first call. `PluginWidgetContent` has:

| Property | Meaning |
|---|---|
| `Title` | The caption at the top. Null uses the kind's name; empty shows none. |
| `Blocks` | The body, built from the same blocks as a page (see [Back button, list, actions and blocks](#back-button-list-actions-and-blocks)). Notch draws them in its own style, so they match every theme. |
| `View` | Instead of blocks, a body you draw yourself with WPF (see below). |
| `Clicked` | Called when the user clicks the card outside its buttons and other controls. |

**Drawing a widget yourself.** For something blocks cannot show, set `View` to a function that returns a `System.Windows.FrameworkElement`. Your project then targets `net10.0-windows` with `<UseWPF>true</UseWPF>`. Notch calls the function on the UI thread, once per widget and again when you show content with a different function, so keep the function and change the element rather than making a new function each update. Change the element only on the UI thread, through its `Dispatcher`, and colour it with the theme's brushes by resource key (`TextBrush`, `SecondaryTextBrush`, `CardBrush`, `AccentBrush`) so it suits every theme:

```csharp
var text = new TextBlock { FontSize = 28 };
text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
Func<object> view = () => text;
host.Widgets.Show(widget.Id, new PluginWidgetContent { View = view });

// Later, from any thread:
text.Dispatcher.Invoke(() => text.Text = "42");
```

**Theme files and `UseWPF`.** With `<UseWPF>true</UseWPF>` the SDK compiles every `*.xaml` in the project into the assembly, so a theme file you ship next to it (as the Neon sample does with `None ... CopyToOutputDirectory`) silently stops being copied, and Notch falls back to its own look. Keep it a loose file:

```xml
<ItemGroup>
  <Page Remove="themes\*.xaml" />
  <None Remove="themes\*.xaml" />
  <None Include="themes\*.xaml" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

Blocks are the better choice when they will do: they cannot break the notch, and they keep up with its look as it changes. A view that throws, or returns something that is not an element, shows an error in the widget instead.

All callbacks run on a background thread, and an exception from one is logged. When your plugin stops, its widgets stay where the user put them and say that the plugin is not running; they come back to life when it starts again.

## Pages: tabs with a console

A page is a tab of its own in the expanded notch: up to eight figures in a row on top and a console below. It suits a plugin that watches one thing closely, such as a game server. Needs API version 3.

```csharp
host.Pages.Set(new PluginPage
{
    Id = "server",
    Title = "Survival",
    InputHint = "Send a command",
    Stats =
    [
        new PluginStat { Label = "State", Value = "Running", Color = GlowColor.Green },
        new PluginStat { Label = "Memory", Value = "2.1 GB", Detail = "of 4 GB", Progress = 0.52 },
    ],
    Input = line => SendToServer(line),
});

host.Pages.Append("server", "[12:00:00 INFO]: Done!");
host.Pages.Open("server");
```

| `PluginPage` property | Meaning |
|---|---|
| `Id` | Required. Identifies the page within your plugin. `Set` with the same id replaces the page and keeps its console. |
| `Title` | Required. The tab's name; keep it short. |
| `Glyph` | A Segoe Fluent Icons character for the tab where tabs are icons: the dock at the bottom of a notch that sits in the taskbar, with `Title` as its tooltip. Null shows the title's first letter. API 13. |
| `Stats` | Up to eight `PluginStat`s (`Label`, `Value`, `Detail`, `Progress`, `Color`, like a card). |
| `Input` | Shows an input line under the console and is called with each line the user submits (Enter or the Send button; Up and Down recall earlier lines). Null makes the console read-only. Runs on a background thread. |
| `InputHint` | Greyed text in the empty input line. |
| `Accept` | Instead of `Input`, for lines that can be wrong: return null to take the line (it empties), or a short message to refuse it, which keeps the text in the line and shows the message under it in red. Runs on a background thread; an exception counts as a refusal. API 9. |
| `Size` | `Large` (the default, 920 by 540, like the terminal) or `Compact`: 640 wide and as tall as what the page shows, up to the large height. A page with a picker and a few buttons looks better compact. API 9. |
| `Status` | One line of quiet text at the top of the page, beside the back button, such as "10 open, 20 done". |

- `Append(pageId, line)` adds a console line; the newest 500 are kept. The console follows new lines unless the user has scrolled up. `ClearConsole(pageId)` empties it.
- Outside Notch, `notchctl open page <your-plugin-id>/<page-id>`, `notch://open?page=...` and the webhook open it too, for a Stream Deck button or a script (see [Automation](automation.md)).
- `Open(pageId)` expands the notch on the page. Use it for something the user asked for (a click), not to interrupt them.
- Updating a page with `Set` is cheap; do it as often as the figures change, but not faster than once a second.
- The input line takes keyboard focus while the page is showing, like the Terminal tab. Notch does not echo what the user types: append it yourself if you want it in the console.
- `Remove(id)` and `Clear()` take pages away; the tab disappears with them.

### Back button, list, actions and blocks

A page can do more than show figures and a console:

| `PluginPage` property | Meaning |
|---|---|
| `Back`, `BackLabel` | A back button in the top left; `Back` is called when it is clicked. API 4. |
| `Choices` | A list of clickable rows (`Label`, `Value`, `Detail`, `Color`, `Clicked`) shown in place of the console. API 4. |
| `Actions` | Up to six buttons in the top right, e.g. Start, Stop, Restart. Each has a `Label`, `Color`, `Enabled`, `Hint` (tooltip) and `Clicked`. Set `Confirm = true` on one that cannot be undone: the first click changes its label to "Click again" for a few seconds, and only a second click runs it. API 5. |
| `Blocks` | Free-form content in a scrolling column, shown in place of the console (a page with `Choices` shows those instead). Up to 100 blocks. API 5. |

The body of a page is one of: the list (`Choices`), the blocks (`Blocks`), or the console, in that order of precedence. For rows together with other content, put a `PluginChoices` block among the blocks instead of using `Choices`.

**Blocks** are plain records; Notch draws them in its own style:

| Block | Shows |
|---|---|
| `PluginText` | A paragraph. `Style` is `Body`, `Heading`, `Muted` or `Code`. |
| `PluginValueRow` | A caption on the left and a value on the right. |
| `PluginProgress` | A caption, a value and a bar (`Progress` 0 to 1). |
| `PluginTable` | A header row and rows of text, up to 8 columns and 200 rows. |
| `PluginChart` | A line chart of `Values`, oldest on the left, up to 240 points. `Max` sets the top. |
| `PluginButtons` | A row of `PluginAction` buttons. |
| `PluginChoices` | Clickable rows (`PluginChoice`, the same as a page's `Choices`) among the other blocks, e.g. under a `PluginSelect` picker or after a message. Up to 200 rows. API 9. |
| `PluginToggle` | A switch. `Changed(bool)` is called when the user flips it. |
| `PluginSlider` | A slider with `Min`, `Max`, `Step` and `Unit`. `Changed(double)` is called when the user lets go. |
| `PluginSelect` | A row of choices; `Changed(string)` is called with the one picked. |
| `PluginTextField` | A text box with a button (and Enter) that calls `Submitted(string)`. `Secret = true` hides the text. `ClearOnSubmit = true` empties the box once it is submitted, for a field that takes one thing after another (API 9). `Changed(string)` is called as the user types, once they pause for about 150 ms, for a list that filters as they type (API 9). `Lines = 4` makes a box of several lines, where Enter starts a new line and Ctrl+Enter submits (API 9). |
| `PluginImage` | A picture from bytes (PNG, JPEG, ...). |
| `PluginSeparator` | A thin line. |

You describe the state and send the page again with `Set` whenever it changes; Notch updates the controls that are already there. Text the user is typing in a `PluginTextField` is left alone until they leave the box. The callbacks of blocks, actions and rows run on a background thread, and exceptions they throw are logged.

```csharp
host.Pages.Set(new PluginPage
{
    Id = "home",
    Title = "Lights",
    Actions = [new PluginAction { Label = "All off", Color = GlowColor.Red, Confirm = true, Clicked = AllOff }],
    Blocks =
    [
        new PluginToggle { Label = "Living room", Value = _livingRoom, Changed = on => Switch("living", on) },
        new PluginSlider { Label = "Brightness", Value = _brightness, Unit = "%", Step = 5, Changed = SetBrightness },
        new PluginChart { Label = "Power", Values = _watts, Height = 64 },
    ],
});
```

### Drawing a page yourself

For a layout blocks cannot make, such as a list on the left and the open item on the right, set `View` on the page (API 9). It works like a widget's `View` (see [Widgets](#widgets-the-home-tab)): a function that returns a `System.Windows.FrameworkElement`, called on the UI thread when the page is first shown and again when you set the page with a different function. The element fills the page below its top row, in place of the figures, list, blocks and console; `Back`, `Status`, `Actions` and `Input` still work around it. The open notch is as wide as the closed pill was (600 to 920 device-independent pixels) and about 500 tall, so let the element stretch rather than fixing its size. A click in one of its text boxes gives the notch the keyboard, as on Home, and the notch gives it back when the box loses focus.

```csharp
var desk = new DeskView();                 // your own UserControl
Func<object> view = () => desk;
host.Pages.Set(new PluginPage { Id = "desk", Title = "Chomp", View = view, Actions = [newProject] });
```

Keep the function and change the element (on its `Dispatcher`) rather than setting the page with a new function for each update, which would build the element again.

## The command palette

`host.Palette` (API 9) puts your commands in the palette, which opens with its own hotkey and finds things as the user types.

**Fixed entries** are ranked with Notch's own by what the user types: the title, then `Keywords`.

```csharp
host.Palette.Set(new PluginPaletteEntry
{
    Id = "add-todo",
    Title = "Add a to-do",
    Detail = "Chomp",                  // the grey word on the right; defaults to your plugin's name
    Keywords = "task new",
    Glyph = "\uE710",
    Invoke = () => host.Pages.Open("todos"),
});
```

**Live results** are for what cannot be listed up front, such as files, a project by name or a sum. Set one provider; Notch calls it on a background thread each time the user pauses typing, and shows up to five of its results below the best fixed matches, in your order, without ranking them again. The token is cancelled when the text changes, and an answer that takes longer than about two seconds is dropped, so return quickly and pass the token on.

```csharp
host.Palette.SetProvider(async (query, token) =>
{
    var projects = await FindProjectsAsync(query, token);
    return [.. projects.Select(p => new PluginPaletteEntry
    {
        Id = p.Id,
        Title = $"Start timer on {p.Name}",
        Invoke = () => StartTimer(p),
    })];
});
```

`Image` shows a picture in place of the glyph, such as an app's icon. `Invoke` runs on a background thread once the palette has closed, and an exception it throws is logged. Notch removes your entries and provider when the plugin stops; `Remove(id)`, `Clear()` and `SetProvider(null)` do it sooner.

## Hotkeys

`host.Hotkeys` (API 9) gives a plugin keyboard shortcuts that work from any app:

```csharp
_openChomp = host.Hotkeys.Register("Alt+Shift+C", () => host.Pages.Open("chomp"));
```

The chord is written as in Notch's settings: `Ctrl`, `Alt`, `Shift` and `Win` and a key, joined by `+`. `Register` throws `ArgumentException` for one Notch cannot read. A chord that Notch itself (its open or palette hotkey), another plugin, Windows or another app already uses is refused with a warning in the plugin log, and the handle you got does nothing. The callback runs on a background thread. Dispose the handle to give the keys back; Notch does it for you when the plugin stops. Settings lists each plugin's hotkeys under it, so the user can see where a shortcut comes from.

## The notch's state, notices and messages between plugins

`host.Shell` (API 5) tells a plugin what the notch is doing, so it can poll quickly only while someone is looking:

| Member | Meaning |
|---|---|
| `IsExpanded` | The notch is expanded. |
| `IsPageVisible(pageId)` | The notch is expanded on one of your pages. |
| `AreCardsVisible` | One of your cards is on screen: the notch is expanded on the Plugins tab, or on Home with one of your cards placed there. |
| `IsCardVisible(cardId)` | That card is on screen, on the Plugins tab or on Home. API 9. |
| `IsDark`, `Accent` | The theme and the accent colour the user chose (null when switched off). Colours you give Notch adapt by themselves; this is for plugins that draw their own, such as images. |
| `Changed` | Raised, on a background thread, when any of the above changed. |
| `Notify(title, detail, glyph, color, lifetime)` | A short notice in the pill, without the bookkeeping of publishing a transient activity. |
| `OpenSettings()` | Opens Notch's Settings window, where your options are. |

`host.Bus` (API 5) lets plugins talk to each other. `Publish(topic, payload)` delivers a message to every plugin subscribed to the topic; `Subscribe(topic, handler)` returns something to dispose when you want to stop (Notch stops it when your plugin stops). Topics are plain strings; prefix yours with your plugin's id. Handlers run on a background thread, and one that throws does not affect the others. Payloads are strings, usually JSON.

Notch itself talks on the bus too (API 9), from the sender `notch`, on topics that start with `notch.`; plugins can subscribe to those but not publish on them.

| Topic | When, and the payload |
|---|---|
| `notch.timer` | The built-in timer started, was paused, resumed or cancelled, or finished: `{"event":"finished","kind":"pomodoro-focus","seconds":1500,"name":"Focus 2 of 4"}`. `event` is `started`, `paused`, `resumed`, `cancelled` or `finished`; `kind` is `timer`, `pomodoro-focus`, `pomodoro-short-break` or `pomodoro-long-break`; `seconds` is the length it was started with. Each Pomodoro phase finishes and the next starts. |
| `notch.media` | Another track, or play and pause: `{"event":"changed","playing":true,"title":"…","artist":"…","album":"…","app":"Spotify.exe"}`, or `{"event":"stopped"}` when nothing plays. |

```csharp
host.Bus.Subscribe("notch.timer", message =>
{
    using var json = JsonDocument.Parse(message.Payload!);
    if (json.RootElement.GetProperty("event").GetString() == "finished"
        && json.RootElement.GetProperty("kind").GetString() == "pomodoro-focus")
    {
        LogFocusBlock(TimeSpan.FromSeconds(json.RootElement.GetProperty("seconds").GetInt32()));
    }
});
```

## Themes: restyling the whole notch

`host.Themes` (API 6) lets a plugin offer a look for the whole notch. The user picks it under **Plugin theme** in Settings, and it replaces the Dark / Light / Follow Windows choice, and the Style (Ultra minimal, Glassy & vivid, Playful & bold, Sharp & techy), for as long as it is picked. A plugin can offer several themes, and a plugin that does nothing else is a fine plugin: [`samples/NeonTheme`](../samples/NeonTheme) is one, and so is [`builtin/NewAgeTheme`](../builtin/NewAgeTheme), the New Age theme that ships with Notch, which also shows a theme bringing its own fonts.

```csharp
public void Start(IPluginHost host) =>
    host.Themes.Set(new PluginTheme
    {
        Id = "neon",                       // unique within your plugin, no slash; the choice is remembered by it
        Name = "Neon",                     // shown in Settings
        File = "themes/neon.xaml",         // inside your plugin's folder
        Base = PluginThemeBase.Dark,       // Dark or Light: what the file builds on
        Description = "Purple and pink.",  // optional
    });
```

The theme itself is a XAML file whose root element is a `ResourceDictionary`. Ship it in the plugin folder (in the project file: `<None Include="themes\*.xaml" CopyToOutputDirectory="PreserveNewest" />`; a project with `<UseWPF>true</UseWPF>` also needs `<Page Remove="themes\*.xaml" />`, see [Widgets](#widgets-the-home-tab)). Notch merges it after its own dictionaries, so it only has to say what is different: **every key it leaves out comes from the base theme.** Nothing in the notch is drawn from a value that a theme cannot replace.

| Key | Type | What it changes |
|---|---|---|
| `IslandBrush` | Brush | The island itself. Gradients and images work. |
| `IslandBorderBrush`, `IslandBorderThickness` | Brush, Thickness | The island's rim, drawn inside its edge. None by default; the side against the screen edge never shows. |
| `TextBrush` | Brush | Text, icons and the agents' logos. |
| `SecondaryTextBrush` | Brush | The text that comes second: artists, folders, times, labels, help in Settings. |
| `AccentBrush`, `AccentHoverBrush`, `AccentPressedBrush` | Brush | The selected tab, progress bars, focus rings, button hover and press. Defining `AccentBrush` makes the theme own the accent: the accent colour chosen in Settings is then not applied. |
| `CardBrush`, `ControlBrush`, `HoverBrush`, `PressedBrush` | Brush | Panels, and the resting, hovered and pressed fills of controls. |
| `TrackBrush` | Brush | The unfilled part of a progress bar. |
| `CardBorderBrush` | Brush | The edge of panels. Transparent by default: panels are a fill only. |
| `SelectedBrush` | Brush | The round fill behind the selected tab. |
| `WorkingBrush`, `AttentionBrush`, `DoneBrush` | Brush | What an agent is doing: working, needs input, done. They colour the state next to an agent, never its logo. |
| `DangerBrush` | Brush | Errors, such as a plugin theme that cannot be used. |
| `WindowBrush`, `SidebarBrush`, `SwitchOnBrush`, `OnAccentBrush` | Brush | Settings and Notch's other windows: their background, the sidebar of Settings, a switch that is on, and text on an accent-filled button. |
| `UiFontFamily`, `UiFontSize` | FontFamily, double | The font and base size of all text. Notch's own is SF Pro when it is installed, otherwise Inter, which Notch ships. |
| `DisplayFontFamily` | FontFamily | The font of the large figures: the timer, the Stats values, the song title. |
| `CodeFontFamily` | FontFamily | The monospace font of the terminal and of plugin code blocks. |
| `IconFont` | FontFamily | The icon font. The glyphs are Segoe Fluent Icons code points, so use a font that has them. |
| `CardRadius`, `ControlRadius`, `SmallRadius`, `IconButtonRadius`, `RowRadius` | CornerRadius | Corners of panels, of buttons / text boxes / tabs, of small thumbnails, of round icon buttons, and of the rows of a list (clipboard, palette). WPF draws a radius bigger than half a control's height as an ellipse, so keep `ControlRadius` at 12 or less. |
| `IslandRadiusScale` | double | Multiplies the corner radius of the island in every size it takes. `0` is square, `1` the default. |
| `CardPadding` | Thickness | Padding inside panels on Home, Stats and Plugins. Default `14,11`. |
| `CardLabelFontSize`, `CardLabelFontWeight` | double, FontWeight | The small label on top of a panel. Default 11, SemiBold. |
| `CardValueFontSize`, `CardValueFontWeight` | double, FontWeight | The figure under it (Stats, plugin cards). Default 22, Medium. The Stats tab grows with it. |
| `FigureFontSize`, `FigureFontWeight` | double, FontWeight | Large figures: the weather's temperature and clocks, in `DisplayFontFamily`. Default 34, Light. |
| `TimerFontSize` | double | The timer's digits. Default 40. |
| `MediaArtSize` | double | The artwork on the media card, square. Default 96. |
| `MediaTitleFontSize`, `MediaTitleFontWeight`, `MediaArtistFontSize` | double, FontWeight, double | The song's title and artist. Default 15, SemiBold, 13. |
| `FigureFontFamily` | FontFamily | The font of the figures alone, where they should differ from `DisplayFontFamily`, which is the default. |
| `MediaArtRadius`, `MediaBarHeight` | CornerRadius, double | The corners of the artwork (default: `CardRadius`) and the thickness of the bar under the song (default 4). |
| `MediaArtTransform`, `MediaArtShadowBrush` | RotateTransform or another Transform, Brush | Turns the artwork, and draws a hard shadow behind it. None by default. |
| `MediaTileBrush`, `MediaTileBorderBrush`, `MediaTilePadding` | Brush, Brush, Thickness | A panel behind the media card. None by default. |
| `IslandPatternBrush` | Brush | A pattern over the open island, under its content. None by default. |
| `HomeGap` | double | The room between Home's tiles. Default 14. |
| `PillFontFamily`, `PillFontSize`, `PillArtRadius`, `PillGlyphs` | FontFamily, double, CornerRadius, Boolean | The closed pill: its text (default: `UiFontFamily`, 11.5), the corners of the artwork in it (default 10, round) and whether its segments have icons. |
| `GroupRadius`, `GroupPadding`, `GroupBorderThickness`, `GroupBorderBrush`, `FieldRadius`, `ButtonRadius` | CornerRadius, Thickness, Thickness, Brush, CornerRadius, CornerRadius | Settings and Notch's other windows: the panels their settings sit on (default 12, `14,6`, 1, `CardBorderBrush`), text boxes and drop-downs (8) and buttons (15). |
| `FieldBorderBrush` | Brush | A thin outline around drop-downs in those windows. None by default. |
| `HeadingFontFamily`, `SectionTitleFontSize`, `SectionTitleFontWeight`, `SidebarSelectedBrush`, `SidebarSelectedTextBrush`, `SwitchKnobBrush` | FontFamily, double, FontWeight, Brush, Brush, Brush | The same windows: headings (default: `UiFontFamily`), a section's title (15, SemiBold), the chosen section in the sidebar (default: `ControlBrush` and `TextBrush`) and the knob of a switch that is on (white). |
| `TabNames` | Boolean | The tabs along the top are names rather than icons, where they fit. Off by default. |
| `PlainFigures` | Boolean | Loads, the battery and the timer in the text's colour rather than colours of their own. Off by default. |
| `HomeAsList`, `HomeStatusStrip` | Boolean | Home as a list with each widget's name at the left, and a line of system figures on top of Home. Both off by default. |
| `MediaWashOpacity`, `MediaWashWidth`, `MediaWashHeight` | double | The artwork's colour washed over the island behind the media card. Default 0.4, 340 by 240. |
| `TerminalBackgroundBrush`, `TerminalForegroundBrush`, `TerminalCursorBrush`, `TerminalSelectionBrush` | Brush | Terminal colours. They default to `IslandBrush` and `TextBrush` (solid colours only). |
| `TerminalAnsi0Brush` … `TerminalAnsi15Brush` | Brush | The terminal's 16 ANSI colours, black to bright white. Left out, they come from the base theme's palette. |
| `IconButton`, `PillButton`, `PillTextBox`, `TabButton`, `Card`, `CardLabel`, `CardValue` | Style | The control styles themselves, for changes colours and radii cannot make: a different template, padding, borders, effects. A replacement must have the same `TargetType` (`Button`, `Button`, `TextBox`, `RadioButton`, `Border`, `TextBlock`, `TextBlock`). |

Brushes in a theme may be any `Brush`; `Color="#AARRGGBB"` takes an alpha, which is how the translucent card and control fills sit on any island colour. Relative paths in the file (images, fonts, further dictionaries) are resolved against the file's own folder.

Things to know:

- `Base` also decides whether Notch counts as dark or light for what is not XAML: the colours Notch gives to activities and cards are deepened on a light base, `host.Shell.IsDark` reports it, and the terminal starts from the matching palette.
- A key with the wrong type (say `IslandBrush` as a number), a style for the wrong control, a file that is not a `ResourceDictionary` or one that fails to load makes Notch ignore the theme and show the user's normal one; Settings shows why under the Plugin theme box. Notch itself is never affected.
- The theme file is read again whenever it changes on disk and `Themes.Set` is called, or the user opens Settings and saves. While writing one, run `--plugin=<build output> --plugin-theme=<plugin id>/<theme id>` to start with it applied, and call `Set` again after saving the file.
- The user's choice is kept by `plugin-id/theme-id`. If the plugin is switched off or its theme is removed, Notch shows the normal theme, and the theme comes back when the plugin does.
- `Remove(id)` and `Clear()` take themes away; Notch removes them when the plugin stops. `Set` throws `ArgumentException` for a blank id or name, an id with a slash, or a `File` that is not a relative path to a `.xaml` file inside the plugin's folder.

## The glow and the sound: visualisers

Two parts of the API (API 7) are made to work together: `host.Audio` says how loud the PC's sound is, and `host.Glow` lets a plugin draw the light around the pill. A plugin that reads one and writes the other is a music visualiser; the [Glow visualizer](https://github.com/Brick-Bread/wnotch-glow-visualizer) plugin is one, with eight animations.

```csharp
// Called about 30 times a second, for example from a Timer.
AudioFrame audio = host.Audio.Latest;
host.Glow.Set(new GlowFrame
{
    Color = GlowColor.Violet,
    Intensity = 0.15 + (0.85 * audio.Bass),
    Reach = 0.8 + audio.Level,
});
```

### Audio

`host.Audio.Latest` is the newest `AudioFrame`: `Level` (overall loudness), `Bass`, `Mid`, `Treble`, and `Bands`, `PluginAudio.BandCount` (16) values from the lowest pitch to the highest, each covering the same musical interval. Everything is 0 to 1 and already scaled to a useful range, so a normal song moves most of them. When nothing is playing, or the sound output cannot be read, the frame is `AudioFrame.Silent`.

- It is **levels only**: a plugin never receives the sound, only these numbers.
- Notch listens to the sound output (what the PC plays, not the microphone) **only while a running plugin has read `Latest`**, and stops when the last such plugin stops. The first read starts the listening, so poll it on a timer; do not read it once.
- List `"audio"` under `permissions` in the manifest. It is disclosure, like the others.
- A silent output delivers nothing, so `Latest` turns into `Silent` a moment after the sound stops. Beat detection, smoothing and anything else that moves like light are yours to do; that plugin's `Signal` class shows one way.

### Glow

`host.Glow.Set(frame)` shows a `GlowFrame` in place of the glow of the activity that is showing:

| `GlowFrame` property | Meaning |
|---|---|
| `Color`, `Intensity` | One uniform glow: its colour and brightness, 0 to 1. |
| `Reach` | How far the light spreads, as a multiple of the usual size (0.25 to 3, default 1). |
| `Segments` | Colours and brightnesses (`GlowSegment(Color, Intensity)`) laid out evenly from the left edge of the pill to the right and blended into each other, up to 64. A spectrum, a travelling wave, a flame. When set, `Color` and `Intensity` are ignored. |

- **Resend it.** A frame is shown until the next one arrives, `host.Glow.Clear()` is called, or about a second passes, so a plugin that crashes or hangs cannot leave the pill lit. A steady glow still has to be resent at least once a second. The notch redraws about 25 times a second; sending faster is wasted.
- **Step aside.** Call `Clear()` when you have nothing to show (the Glow visualizer does it after a second of silence) and the glow goes back to the activities: the media activity's own audio glow, a timer's breathing, and so on. If several plugins set frames, the most recent one wins.
- It is drawn whenever the notch is not expanded, including on the plain pill that has no activity, and respects the user's glow brightness and the "glow effects" switch. While the notch is expanded nothing is drawn, so skip the work: `host.Shell.IsExpanded` tells you.
- Numbers out of range are pulled back in; `NaN` counts as 0.

## Settings and files

`host.Settings` stores small values as JSON in `settings.json` inside the plugin's data folder:

```csharp
int minutes = host.Settings.Get("intervalMinutes", 50);   // 50 if missing or not a number
host.Settings.Set("intervalMinutes", minutes);
host.Settings.Remove("obsoleteKey");
```

- `Get<T>(key, fallback)` returns the fallback when the key is missing or holds a value of the wrong type. It never throws for bad data.
- `Set<T>(key, value)` accepts anything `System.Text.Json` can serialize and saves immediately.
- Options that are not listed in the manifest (see below) have no settings UI: users change a plugin's options by editing `%AppData%\Notch\plugin-data\<plugin id>\settings.json` and restarting the plugin. To make options discoverable, write the defaults back on start, as shown above, so the file lists them. Validate what you read: clamp numbers, check strings.

For anything bigger (caches, downloaded files, databases) use `host.DataDirectory`, which is `%AppData%\Notch\plugin-data\<plugin id>\`. It survives plugin updates and Notch updates and is not removed when Notch is uninstalled.

Do not write into `host.PluginDirectory`; replacing the plugin with a new version discards it.

**Options in Notch's Settings window (API 5).** List them in `plugin.json` under `"settings"` and users get proper controls under the plugin in Settings, without editing JSON:

```json
"settings": [
  { "key": "url",    "label": "Server address", "type": "text", "hint": "https://example.com" },
  { "key": "token",  "label": "API token",      "type": "secret" },
  { "key": "poll",   "label": "Check every (seconds)", "type": "number", "min": 5, "max": 300 },
  { "key": "quiet",  "label": "Quiet mode",     "type": "bool" },
  { "key": "mode",   "label": "Mode",           "type": "choice", "options": ["fast", "slow"] },
  { "key": "hosts",  "label": "Hosts",          "type": "list", "description": "One per line." }
]
```

Types are `text`, `number` (`min`, `max`, `step`), `bool`, `secret`, `choice` (needs `options`) and `list` (stored as an array of strings). Every field may have a `description` under it. The values are stored in the plugin's `settings.json` under `key`, so `host.Settings.Get` reads them as before. A `secret` is typed into a hidden box, never shown again, and left unchanged when the box is empty; Notch stores it as typed, so encrypt it yourself if you want it protected (the Calagopus plugin does).

When the user presses Save and an option changed, Notch restarts the plugin so it starts from the new values. A plugin that would rather apply changes without restarting subscribes to `host.Settings.Changed`, which is raised with the key of each changed option; Notch then does not restart it.

## Logging

```csharp
host.Log.Info("Connected to the build server.");
host.Log.Warn("No token configured; showing public builds only.");
host.Log.Error("Could not fetch builds.", exception);
```

All plugins share `%LocalAppData%\Notch\plugins.log`. Each line carries a timestamp, the level and the plugin's id; Notch itself (as `notch`) records every plugin start, stop and failure there. The file is rotated to `plugins.log.old` at about 1 MB, so do not log on every tick.

## Threading and errors

- `Start` and `Stop` are called on a background thread, one at a time.
- Every member of `IPluginHost` and its parts is **thread-safe**. Call them from any thread, timer or task; there is no UI thread to marshal to.
- Exceptions thrown from `Start`, `Stop` and `Clicked` are caught and logged by Notch.
- **Exceptions on threads you start are yours.** An unhandled exception in a timer callback, a `Task.Run` body that is never awaited, or an `async void` method ends the whole app, as in any .NET program. Wrap the body of every callback in `try`/`catch` and log the error, as the examples do.
- After `Stop`, calls on the host do nothing, so a timer tick that was already in flight is harmless. Still dispose timers and cancel work in `Stop`.
- Never block for long inside `Start`, `Stop` or `Clicked`.

## Dependencies

A plugin can use NuGet packages and other libraries. With `<EnableDynamicLoading>true</EnableDynamicLoading>` the build copies them into the output folder and writes a `.deps.json` that tells Notch where they are, including native libraries.

Each plugin is loaded into its own `AssemblyLoadContext`. Libraries found in the plugin's folder are loaded privately for that plugin, so two plugins can use different versions of the same package without conflict. Anything not found there comes from Notch: the .NET runtime and `Notch.Core`.

Two rules follow:

- **Never ship `Notch.Core.dll` with a plugin.** `<Private>false</Private>` on the reference keeps it out of the output. (Notch ignores a copy if one slips in, but it is dead weight.)
- Plugins may target `net10.0` or `net10.0-windows`. Notch is a 64-bit Windows app, so native dependencies must be available for `win-x64`.

## Developing and debugging

Run a plugin from its build output with `--plugin=<folder>`; the flag can be repeated for several plugins. Such plugins are always enabled, show as "(development)" in Settings, and do not change the saved list of enabled plugins. A build with the same id as a plugin you have installed runs in its place, but keeps its options and files in `plugin-data\<id>.dev` (from Notch 0.19), so trying it out cannot touch the installed copy's.

From a clone of this repository, building the solution also builds the sample:

```
dotnet build
dotnet run --project src/Notch.App -- --plugin=samples/BreakReminder/bin/Debug/net10.0 --pin-open --tab=plugins
```

Useful flags to combine with it (see [Building and releasing](building.md) for all of them):

| Flag | Effect |
|---|---|
| `--pin-open` | Keep the notch expanded, to watch cards |
| `--tab=plugins` | Start on the Plugins tab |
| `--demo` | Fake media and activities, to see how yours competes for the pill |
| `--display=2` | Use another display, away from an installed copy |
| `--plugin-theme=<plugin id>/<theme id>` | Show a plugin's theme for this run, whatever is saved |

A debug build of Notch runs side by side with an installed copy; two release copies cannot. A debug build keeps its settings, plugins, plugin data and logs in folders of its own, `%AppData%\Notch-Debug` and `%LocalAppData%\Notch-Debug`, so the two never overwrite each other's settings. Its first run starts from a copy of the installed copy's settings, with the webhook and the coding agents' hooks off, since those reach outside Notch. `--shared-data` makes a debug run use the installed copy's folders instead.

To use a debugger, start Notch with `--plugin=` and attach to the `Notch` process, or set Notch.exe as the plugin project's start program with the flag as its argument. Breakpoints in plugin code work as long as the plugin's `.pdb` is in its folder.

A plugin run with `--plugin=` is loaded from a copy of its folder, so its build output is never locked, and Notch watches the folder: rebuild, and a moment after the build finishes Notch stops the plugin and starts the new build (from Notch 0.19; `plugins.log` says when). Each reload's old code stays in memory until Notch quits, which is fine for a development session. An installed plugin is still loaded from its own folder.

## Plugin checks

A plugin is .NET code running inside Notch as the user, so Notch cannot confine it. What it does is look at a plugin before starting it, and keep a record. These apply from Notch 0.11.

**Approval.** A plugin starts only if the user approved its files. Switching it on in Settings (or by a command or the palette) shows its name, author, what it says it uses (`permissions`) and anything risky Notch noticed inside it, and asks. Installing from the plugin list with "Install and switch on", or pressing Update on a plugin that was already approved, counts as approving the new files. Approval is of the exact files: change a byte, or replace the folder with a different version by hand, and the plugin is held back. The pill says so when Notch starts, and Settings shows it as "Changed since you approved it" with a **Review** button; approving there (or saving Settings with it still ticked, or `notchctl plugin <id> --enable true`) starts it straight away. Plugins that were switched on before 0.11 were approved once, automatically, when Notch was updated. A plugin run with `--plugin=<folder>` skips approval, because it is your own build, but not the scan.

**The scan.** Before it starts, Notch reads the plugin's assemblies without loading them. A plugin that imports any of these is refused, with the reason shown in Settings:

| Category | Examples |
|---|---|
| Keyboard and mouse capture | `SetWindowsHookEx`, `GetAsyncKeyState`, `GetKeyboardState`, raw input |
| Screen capture | `BitBlt`, `StretchBlt`, `PrintWindow`, `Graphics.CopyFromScreen`, Windows.Graphics.Capture |
| Faked input | `SendInput`, `keybd_event`, `mouse_event`, `SetCursorPos`, `SendKeys` |
| Reaching into other programs | `CreateRemoteThread`, `WriteProcessMemory`, `VirtualAllocEx`, `QueueUserAPC` |

Less clear-cut things (starting programs, loading code at run time, calling native libraries by name, native `.dll` files that cannot be read) do not stop the plugin but are listed when the user is asked. There is no legitimate reason for a plugin to read other programs' keystrokes or pictures; if yours needs something on this list, it cannot be a Notch plugin.

**Be clear about what this is.** The scan matches names. A plugin that builds the call at run time, or hides it in native code, is not caught. Nothing here stops an approved plugin from doing what the user can do. The protection is that unapproved, changed, withdrawn and obviously hostile plugins do not run, and that the user can see and end what is running.

**Withdrawal.** The plugin list (`registry.json` on the website) may contain a `revoked` array naming plugins that must not run:

```json
{ "revoked": [ { "id": "evil.plugin", "reason": "Logs keystrokes" },
               { "id": "acme.tool", "sha256": "<hash of one release's files>", "reason": "Version 1.2 is malicious" } ] }
```

Without `sha256` every version is withdrawn. Notch reads the list at start (and keeps the last copy for when it is offline), refuses a withdrawn plugin and stops one that is running. A list can only stop plugins, never start them.

**Stop all, safe mode, record.** **Stop all** in Settings, and "Stop all plugins" in the command palette, end every plugin and switch them all off. `Notch.exe --no-plugins` starts without running any. If Notch stops while plugins are starting, the next start is a safe-mode start too, with a notice. `%LocalAppData%\Notch\plugin-audit.log` records, one JSON object per line, when plugins were started, stopped, approved, refused or withdrawn.

## Installing and sharing

There are two ways to install a plugin:

- **From GitHub.** In Settings, under **Plugins**, type the repository (`owner/name`, or paste its link) into the box and press **Install**. Notch downloads the plugin from the repository's latest release, puts it in the plugins folder and ticks it in the list. Press **Save** to switch it on. See [Publishing on GitHub](#publishing-on-github) for what the repository has to offer.
- **By hand.** Copy the plugin's folder into `%AppData%\Notch\plugins\` (Settings has an **Open folder** button for it), then open Settings, tick the plugin and save.

Either way it starts as soon as the settings are saved.

To build the folder to share:

```
dotnet publish -c Release -o dist\yourname.hello
```

Zip the resulting folder. `.pdb` files are optional.

**Updates.** Settings checks each plugin's repository when it opens, and again when you press **Check for updates** next to the plugin list. A plugin installed from GitHub remembers where it came from; one copied in by hand is checked only if its manifest has a `repository`. When a newer release exists, an **Update and restart** button appears under the plugin: it downloads the release, replaces the plugin and restarts Notch so the new version runs (open terminal sessions are not closed without asking). Notch itself announces new releases with a notice in the pill and is updated from the same window with **Update Notch now**; it never installs an update on its own.

To update by hand, quit Notch, replace the folder's contents and start Notch again. To remove a plugin, switch it off, quit Notch and delete its folder; its data folder under `plugin-data` can be deleted too.

## Publishing on GitHub

A plugin is installable from GitHub when its repository's **latest release has exactly one `.zip` attached** and that zip is the plugin folder. Users then install it by typing `owner/name` into Settings.

The rules, precisely:

- Notch looks at the latest release only: not drafts, not pre-releases, not the source code.
- The release must have exactly one asset whose name ends in `.zip`. Other assets (notes, checksums) are fine. The "Source code (zip)" link GitHub adds to every release does not count and is not used.
- Inside the zip, `plugin.json` must be at the top level, or inside one top-level folder (so zipping either the folder or its contents works). Everything next to it is installed; nothing outside it is.
- The manifest must be valid and the assembly it names must be in the zip.
- The zip may be at most 64 MB, and unpack to at most 256 MB and 2000 files.
- The plugin is installed into a folder named after its `id`. If a plugin with the same `id` is already installed, it is replaced, so keep the `id` the same across releases and raise `version`.

Notch checks the download against the size and SHA-256 digest GitHub lists for it, and only downloads from `github.com`. That guards against a corrupted or swapped download; it says nothing about whether the plugin itself is trustworthy, which is why an installed plugin still has to be switched on by the user.

**By hand:** build with `dotnet publish -c Release -o dist\yourname.hello`, zip that folder, create a release on the repository's Releases page and attach the zip.

**Automatically:** add this workflow as `.github/workflows/release.yml` in the plugin's repository. Pushing a tag such as `v1.0.0` then builds the plugin and publishes a release with the zip attached. Adjust the two paths at the top.

```yaml
name: release

on:
  push:
    tags: ['v*']

permissions:
  contents: write

env:
  PROJECT: HelloNotch.csproj        # the plugin's project file
  ZIP_NAME: hello-notch.zip         # what the attached file is called

jobs:
  release:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      # The plugin compiles against Notch.Core.dll, which is not on NuGet. Take it from the
      # Notch source at the version the plugin targets, and point the project's reference at it.
      - uses: actions/checkout@v4
        with:
          repository: Brick-Bread/WNotch
          ref: v0.4.0
          path: notch
      - run: dotnet build notch/src/Notch.Core -c Release -o notch-core

      - run: dotnet publish $env:PROJECT -c Release -o dist -p:NotchCorePath=${{ github.workspace }}\notch-core\Notch.Core.dll
        shell: pwsh

      - name: Zip and release
        shell: pwsh
        env:
          GH_TOKEN: ${{ github.token }}
        run: |
          Remove-Item dist\*.pdb -ErrorAction SilentlyContinue
          Compress-Archive -Path dist\* -DestinationPath $env:ZIP_NAME
          gh release create $env:GITHUB_REF_NAME $env:ZIP_NAME --title $env:GITHUB_REF_NAME --generate-notes
```

For that build to find `Notch.Core.dll` both on your PC and in the workflow, let the reference in the project file take its path from a property:

```xml
<PropertyGroup>
  <NotchCorePath Condition="'$(NotchCorePath)' == ''">$(LocalAppData)\Programs\Notch\Notch.Core.dll</NotchCorePath>
</PropertyGroup>

<ItemGroup>
  <Reference Include="Notch.Core">
    <HintPath>$(NotchCorePath)</HintPath>
    <Private>false</Private>
  </Reference>
</ItemGroup>
```

Build against the oldest Notch release your plugin should work with (`ref:` above), and set `apiVersion` in the manifest to match; see [Compatibility](#compatibility).

To check a release before telling anyone about it, install it yourself from Settings. Every reason an install can fail is reported there in a sentence.

This repository does the same for its sample: each Notch release has the [Break reminder](../samples/BreakReminder) plugin attached as a zip, so entering `Brick-Bread/WNotch` in Settings installs it.

## Compatibility

The plugin API is `Notch.Core.Plugins` plus the types in `Notch.Core.Activities` that it uses (`Activity`, `ActivityTier`, `Glow`, `GlowColor`, `GlowPattern`, `GlowMotion`, `PillEntrance`, `PillEffect`) and, for widgets, `WidgetOption` and `WidgetOptionType` in `Notch.Core.Widgets`. Everything else in `Notch.Core.dll` is the app's own code: it is visible because it shares the assembly, but it can change in any release. Do not use it.

`PluginApi.Version` is the API version a build of Notch offers. It goes up when the API gains something. Notch runs plugins whose `apiVersion` is equal to or lower than its own and refuses those that ask for a newer one, telling the user to update Notch. Set `apiVersion` to the lowest version that has everything your plugin uses.

| API version | Changes |
|---|---|
| 1 | First version: activities, cards, settings, log. |
| 2 | `PluginCard.Color`. |
| 3 | `IPluginHost.Pages`: tabs with figures and a console. |
| 4 | Pages: `Back` and `Choices`. |
| 5 | Pages: `Actions` and `Blocks`. `IPluginHost.Shell` (notch state, `Notify`), `IPluginBus` (messages between plugins), options listed in the manifest with `IPluginSettings.Changed`, and `repository` in the manifest. |
| 6 | `IPluginHost.Themes`: themes that restyle the whole notch. |
| 7 | `IPluginHost.Glow` (draw the light around the pill, in segments if you like) and `IPluginHost.Audio` (loudness of the PC's sound by pitch). The `audio` permission. |
| 8 | `IPluginHost.Widgets`: widgets for the Home tab, drawn with blocks or with WPF. |
| 9 | `IPluginHost.Palette` (commands and live results in the command palette) and `IPluginHost.Hotkeys`. Pages: `View` (a page drawn with WPF), `Size`, `Accept`. Blocks: `PluginChoices`; `PluginTextField.Changed`, `ClearOnSubmit` and `Lines`. `Activity.OpensPage`, and `CountingFrom` on activities, cards and figures. `IPluginShell.IsCardVisible`. Notch's own `notch.timer` and `notch.media` messages on the bus. |
| 10 | `ActivityTier.Glance` and `Activity.Order`: figures from any number of plugins side by side in the pill. |
| 11 | `IPluginHost.Deadlines`: deadlines shown with the user's own, in the pill, with alerts and on the Deadlines widget. |
| 12 | Custom closed views: `Activity.PillView`, `PillWidth`, `PillEntrance` and `PillEffect`. `IPluginHost.Pill`: segments in the info strip. Glows: `Accent`, `Motion` (`GlowMotion`), `Keyframes`, `Period`, and the `Heartbeat` and `Custom` patterns. |
| 13 | `PluginPage.Glyph`: the page's icon in the dock. |

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| Installing from GitHub says the release has no .zip | The latest release has no asset ending in `.zip`. GitHub's automatic "Source code" archives are not assets. |
| Installing says the download is not a Notch plugin | `plugin.json` is nested more than one folder deep in the zip, or missing. |
| The plugin is not listed in Settings | Its folder is not directly inside `%AppData%\Notch\plugins\`, or has no `plugin.json`. Close and reopen Settings after copying it. |
| Listed but greyed out, "Cannot be used: …" | The manifest is invalid; the message says what is wrong. |
| "Failed to start: … has no public class that implements INotchPlugin" | The class is not `public`, is abstract, or `assembly` names the wrong `.dll`. |
| "Failed to start: Could not load file or assembly …" | A dependency is missing from the folder. Build with `EnableDynamicLoading` and copy the whole output folder. |
| "Failed to start: Method not found …" or "Could not load type …" | The plugin was built against a newer `Notch.Core.dll` than the installed Notch has. |
| Enabled, but nothing in the pill | A higher-tier or more recent activity is showing; the user may have a fullscreen app; check `plugins.log`. |
| No Plugins tab | No plugin currently has a card. |
| Notch closes unexpectedly | An unhandled exception on a plugin's own thread. See `%LocalAppData%\Notch\plugins.log` and Windows Event Viewer, and wrap callbacks in `try`/`catch`. |
