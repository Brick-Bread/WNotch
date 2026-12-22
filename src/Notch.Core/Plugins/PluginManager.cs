using System.Text.Json;
using System.Reflection;
using Notch.Core.Activities;
using Notch.Core.Plugins.Checks;

namespace Notch.Core.Plugins;

public enum PluginStatus
{
    /// <summary>Installed but not switched on; none of its code has run.</summary>
    Disabled,

    Running,

    /// <summary>Switched on, but loading or starting it threw. See <see cref="PluginInfo.Error"/>.</summary>
    Failed,

    /// <summary>Its folder does not hold a usable plugin. See <see cref="PluginInfo.Error"/>.</summary>
    Invalid,
}

/// <summary>A plugin as listed in settings.</summary>
/// <param name="Id">Null when the manifest could not be read.</param>
/// <param name="Name">The manifest's name, or the folder name when there is no usable manifest.</param>
/// <param name="AlwaysEnabled">Loaded with <c>--plugin=</c> or built into Notch, so it runs regardless of the user's settings.</param>
/// <param name="BuiltIn">Shipped in Notch's own folder (<see cref="PluginManager.BuiltInDirectory"/>) rather than installed by the user.</param>
public sealed record PluginInfo(
    string? Id,
    string Name,
    string? Version,
    string? Author,
    string? Description,
    string Directory,
    PluginStatus Status,
    string? Error,
    bool AlwaysEnabled,
    string? Repository = null,
    string? InstalledTag = null,
    IReadOnlyList<PluginSettingField>? Settings = null,
    IReadOnlyList<string>? Permissions = null,
    bool BuiltIn = false);

/// <summary>
/// Finds plugins on disk and starts and stops them. A plugin is a folder holding a
/// <c>plugin.json</c> and an assembly; see docs/plugins.md. Nothing in a plugin runs until the
/// user has enabled it.
/// </summary>
public sealed class PluginManager : IDisposable
{
    private const string LogSource = "notch";

    private readonly Lock _gate = new();

    /// <summary>Set under <see cref="_gate"/> while <see cref="SetEnabled"/> goes through the plugins; see <see cref="Refusal"/>.</summary>
    private bool _inEnabledPass;
    private IReadOnlyList<Checks.Revocation>? _passRevocations;
    private readonly List<Slot> _slots = [];
    private readonly HashSet<string> _pinnedDirectories = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _dataDirectory;
    private readonly ActivityManager _activities;
    private readonly PluginCardBoard _cards;
    private readonly PluginLog _log;
    private readonly Func<PluginManifest, string, Func<INotchPlugin>> _loader;
    private readonly PluginChecks? _checks;
    private readonly Dictionary<string, BuildWatch> _buildWatches = new(StringComparer.OrdinalIgnoreCase);
    private int _buildCopies;
    private bool _disposed;

    /// <summary>How long a development build's folder must stay unchanged before it is reloaded: a build writes many files.</summary>
    private static readonly TimeSpan BuildSettleTime = TimeSpan.FromSeconds(1.5);

    /// <param name="pluginsDirectory">Each subfolder with a <c>plugin.json</c> is a plugin. Need not exist.</param>
    /// <param name="dataDirectory">Parent of the per-plugin data folders.</param>
    /// <param name="loader">Turns a manifest and its folder into a plugin factory; tests replace the assembly loader.</param>
    public PluginManager(
        string pluginsDirectory,
        string dataDirectory,
        ActivityManager activities,
        PluginCardBoard cards,
        PluginLog log,
        Func<PluginManifest, string, Func<INotchPlugin>>? loader = null,
        PluginChecks? checks = null)
    {
        PluginsDirectory = pluginsDirectory;
        _dataDirectory = dataDirectory;
        _activities = activities;
        _cards = cards;
        _log = log;
        _checks = checks;
        _loader = loader ?? PluginLoader.Load;
        Palette.ProviderFailed = (pluginId, e) => _log.Write(pluginId, "error", "The palette search failed.", e);
        Hotkeys.Refused = (pluginId, message) => _log.Write(pluginId, "warn", message);
    }

    /// <summary>
    /// Where <c>--plugin=</c> builds are copied before they are loaded, so the build's own folder is never locked and
    /// rebuilding it works while Notch runs. Each load gets a fresh copy.
    /// </summary>
    public string BuildCopiesDirectory { get; init; } = Path.Combine(Path.GetTempPath(), "Notch", "plugin-builds", Environment.ProcessId.ToString());

    /// <summary>When true, a <c>--plugin=</c> build is started again, from a fresh copy, whenever its folder changes.</summary>
    public bool ReloadBuilds { get; init; } = true;

    /// <summary>When true, no plugin is started: the way back into Notch after a plugin broke it.</summary>
    public bool SafeMode { get; set; }

    /// <summary>Raised when the list of plugins or a plugin's status changed, on whichever thread caused it.</summary>
    public event EventHandler? Changed;

    public string PluginsDirectory { get; }

    /// <summary>
    /// Plugins that ship with Notch, such as the New Age theme: each subfolder with a <c>plugin.json</c>. They run
    /// without being enabled or approved, since they come with Notch itself. Null for none.
    /// </summary>
    public string? BuiltInDirectory { get; init; }

    /// <summary>The pages plugins show as tabs, and their consoles.</summary>
    public PluginPageBoard Pages { get; } = new();

    /// <summary>Where plugins' deadlines go; the app hands in the board the pill and the Deadlines widget read.</summary>
    public Deadlines.DeadlineBoard Deadlines { get; init; } = new();

    /// <summary>The widgets plugins offer for Home, and what each one on Home shows.</summary>
    public PluginWidgetBoard Widgets { get; } = new();

    /// <summary>The hotkeys plugins hold.</summary>
    public PluginHotkeyBoard Hotkeys { get; } = new();

    /// <summary>What plugins add to the command palette.</summary>
    public PluginPaletteBoard Palette { get; } = new();

    /// <summary>The themes plugins offer.</summary>
    public PluginThemeBoard Themes { get; } = new();

    /// <summary>The frames plugins draw the glow with.</summary>
    public PluginGlowBoard Glow { get; } = new();

    /// <summary>Plugins' segments in the pill's info strip. API version 12.</summary>
    public PluginPillBoard Pill { get; } = new();

    /// <summary>The loudness of the sound output, for plugins that read it. The app supplies the analysis.</summary>
    public PluginAudioHub Audio { get; } = new();

    /// <summary>The shell writes the notch's state here for plugins to read.</summary>
    public PluginShellState ShellState { get; } = new();

    /// <summary>Messages between plugins.</summary>
    public PluginBus Bus { get; } = new();

    public IReadOnlyList<PluginInfo> Plugins
    {
        get
        {
            lock (_gate)
            {
                return [.. _slots.OrderBy(s => s.Directory, StringComparer.OrdinalIgnoreCase).Select(s => s.ToInfo())];
            }
        }
    }

    /// <summary>True once the plugin's assembly is in the process, which lasts until Notch exits, running or not.</summary>
    public bool IsLoaded(string pluginId)
    {
        lock (_gate)
        {
            return _slots.Any(s => s.Manifest?.Id == pluginId && s.Factory is not null);
        }
    }

    /// <summary>The id a plugin's activity gets in the <see cref="ActivityManager"/>.</summary>
    public static string ActivityIdFor(string pluginId, string activityId) => $"plugin.{pluginId}.{activityId}";

    /// <summary>The data folder's name for a <c>--plugin=</c> build that has an installed plugin's id.</summary>
    public static string DevelopmentDataId(string pluginId) => pluginId + ".dev";

    /// <summary>How a page is named from outside its plugin: "plugin-id/page-id". Plugin ids have no slash.</summary>
    public static string PageKeyFor(string pluginId, string pageId) => $"{pluginId}/{pageId}";

    /// <summary>Splits <see cref="PageKeyFor"/>'s result; false when it is not one.</summary>
    public static bool TryParsePageKey(string? key, out string pluginId, out string pageId)
    {
        int slash = key?.IndexOf('/') ?? -1;
        pluginId = slash > 0 ? key![..slash] : "";
        pageId = slash > 0 ? key![(slash + 1)..] : "";
        return pluginId.Length > 0 && pageId.Length > 0;
    }

    /// <summary>
    /// Reads the manifests of plugins that have not been loaded, so new and replaced ones show
    /// up; plugins that have run are left alone. This only lists them: <see cref="SetEnabled"/>
    /// starts them.
    /// </summary>
    /// <param name="pinnedDirectories">Plugin folders outside <see cref="PluginsDirectory"/> that run without being enabled (<c>--plugin=</c>).</param>
    public void Discover(IEnumerable<string>? pinnedDirectories = null)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            // Forget every folder no code was loaded from: it may have been fixed, replaced by
            // a newer version, or deleted since it was last read.
            _slots.RemoveAll(s => s.Factory is null && s.Status is PluginStatus.Invalid or PluginStatus.Disabled);

            _pinnedDirectories.UnionWith((pinnedDirectories ?? []).Select(Path.GetFullPath));
            foreach (string directory in _pinnedDirectories)
            {
                Add(directory, pinned: true);
                WatchBuild(directory);
            }

            // Before the installed ones, so an installed plugin cannot take a built-in one's id.
            foreach (string directory in BuiltInDirectory is null ? [] : Subdirectories(BuiltInDirectory))
            {
                Add(directory, pinned: false, builtIn: true);
            }

            foreach (string directory in Subdirectories(PluginsDirectory))
            {
                Add(directory, pinned: false);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Starts the listed plugins that are not running and stops running ones that are not listed.</summary>
    public void SetEnabled(IEnumerable<string> pluginIds)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            HashSet<string> enabled = [.. pluginIds];
            _inEnabledPass = true;
            try
            {
                foreach (Slot slot in _slots)
                {
                    if (slot.Manifest is null)
                    {
                        continue;
                    }

                    bool wanted = slot.Pinned || slot.BuiltIn || enabled.Contains(slot.Manifest.Id);
                    if (SafeMode && wanted && slot.Status == PluginStatus.Disabled)
                    {
                        slot.Error = "Safe mode: plugins are switched off until Notch is started normally.";
                        continue;
                    }

                    switch (slot.Status)
                    {
                        case PluginStatus.Disabled when wanted:
                            slot.Error = null;
                            Start(slot, slot.Manifest);
                            break;

                        case PluginStatus.Running when !wanted:
                            Stop(slot);
                            break;

                        // Switching a failed plugin off and on again is how the user retries it.
                        case PluginStatus.Failed when !wanted:
                            slot.Status = PluginStatus.Disabled;
                            slot.Error = null;
                            break;
                    }
                }
            }
            finally
            {
                _inEnabledPass = false;
                _passRevocations = null;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The current value of each of a plugin's declared options, as JSON, for the Settings window.
    /// Secret options are never returned. Values that are not set are missing from the result.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> SettingValues(string pluginId)
    {
        PluginSettingsStore store = StoreOf(pluginId, out PluginManifest? manifest);
        Dictionary<string, JsonElement> values = [];
        foreach (PluginSettingField field in manifest?.Settings ?? [])
        {
            if (field.Type != PluginSettingType.Secret && store.Raw(field.Key) is { } value)
            {
                values[field.Key] = value;
            }
        }

        return values;
    }

    /// <summary>
    /// Saves options the user changed in the Settings window. A running plugin is told (when it
    /// listens for <see cref="IPluginSettings.Changed"/>) or restarted so it starts from the new values.
    /// </summary>
    /// <param name="values">Key to new value, as JSON. Keys the manifest does not list are ignored.</param>
    public void ApplySettings(string pluginId, IReadOnlyDictionary<string, JsonElement> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        PluginSettingsStore store = StoreOf(pluginId, out PluginManifest? manifest);
        string[] known = [.. (manifest?.Settings ?? []).Select(f => f.Key)];
        bool restart = false;
        foreach ((string key, JsonElement value) in values.Where(v => known.Contains(v.Key)))
        {
            store.SetFromUser(key, value);
            restart |= !store.HandlesChanges;
        }

        if (restart)
        {
            Restart(pluginId);
        }
    }

    /// <summary>Tells plugins something from Notch itself over their bus; see <see cref="NotchEvents"/>.</summary>
    public void PublishFromNotch(string topic, string? payload) =>
        Bus.Publish(NotchEvents.Sender, topic, payload, (owner, e) => _log.Write(owner, "error", $"A subscriber of '{topic}' failed.", e));

    /// <summary>
    /// Tries again to start a plugin that is switched on but failed or was held back, e.g. right after the user
    /// approved its changed files. Does nothing for one that is running or switched off.
    /// </summary>
    public void Retry(string pluginId)
    {
        lock (_gate)
        {
            if (_disposed || SafeMode || _slots.FirstOrDefault(s => s.Manifest?.Id == pluginId && s.Status == PluginStatus.Failed) is not { } slot)
            {
                return;
            }

            slot.Status = PluginStatus.Disabled;
            slot.Error = null;
            Start(slot, slot.Manifest!);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The plugins that are switched on but held back because their files changed since the user approved them.</summary>
    public IReadOnlyList<PluginInfo> HeldBack()
    {
        List<PluginInfo> held = [];
        foreach (PluginInfo plugin in Plugins.Where(p => p is { Status: PluginStatus.Failed, Id: not null, AlwaysEnabled: false }))
        {
            if (Review(plugin.Id!) is { Approved: false, FilesChanged: true })
            {
                held.Add(plugin);
            }
        }

        return held;
    }

    /// <summary>Stops a running plugin and starts a fresh instance of it. Does nothing for one that is not running.</summary>
    public void Restart(string pluginId)
    {
        lock (_gate)
        {
            if (_disposed || _slots.FirstOrDefault(s => s.Manifest?.Id == pluginId && s.Status == PluginStatus.Running) is not { } slot)
            {
                return;
            }

            Stop(slot);
            Start(slot, slot.Manifest!);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The store a running plugin is using, so two copies of the file do not disagree; a new one for a plugin that is not running.</summary>
    private PluginSettingsStore StoreOf(string pluginId, out PluginManifest? manifest)
    {
        lock (_gate)
        {
            Slot? slot = _slots.FirstOrDefault(s => s.Manifest?.Id == pluginId);
            manifest = slot?.Manifest;
            return slot?.Host?.SettingsStore ?? new PluginSettingsStore(Path.Combine(_dataDirectory, slot?.DataId ?? pluginId, "settings.json"));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (Slot slot in _slots.Where(s => s.Status == PluginStatus.Running))
            {
                Stop(slot);
            }

            foreach (BuildWatch watch in _buildWatches.Values)
            {
                watch.Dispose();
            }

            _buildWatches.Clear();
        }

        // Copies of the builds this run loaded; the assemblies in them stay locked until Notch exits, so this only
        // clears what it can. The next run clears the rest.
        DeleteOldBuildCopies(includeOwn: true);
    }

    /// <summary>
    /// Starts a <c>--plugin=</c> build again from a fresh copy of its folder, after it was rebuilt: stops it, reads its
    /// manifest again and starts the new code. Does nothing for a folder that is not a development build.
    /// </summary>
    public void ReloadBuild(string directory)
    {
        string? id;
        lock (_gate)
        {
            if (_disposed || _slots.FirstOrDefault(s => s.Pinned && string.Equals(s.Directory, Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase)) is not { } slot)
            {
                return;
            }

            if (slot.Status == PluginStatus.Running)
            {
                Stop(slot);
            }

            // A new copy in a new load context: the old code cannot be unloaded, but it is no longer called.
            slot.Factory = null;
            slot.Status = PluginStatus.Disabled;
            slot.Error = null;
            try
            {
                PluginManifest manifest = PluginManifest.Parse(File.ReadAllText(Path.Combine(slot.Directory, PluginManifest.FileName)));
                slot.DataId = slot.DataId == slot.Manifest?.Id || slot.DataId is null ? manifest.Id : slot.DataId;
                slot.Manifest = manifest;
                if (!SafeMode)
                {
                    Start(slot, manifest);
                }
            }
            catch (Exception e) when (e is PluginLoadException or IOException or UnauthorizedAccessException)
            {
                slot.Status = PluginStatus.Failed;
                slot.Error = e.Message;
            }

            id = slot.Manifest?.Id;
            _log.Write(LogSource, slot.Status == PluginStatus.Running ? "info" : "warn", $"Reloaded the build in {slot.Directory}: {slot.Status}{(slot.Error is { } error ? ". " + error : "")}");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The folder a plugin's code is loaded from: its own, or for a development build a fresh copy of it.</summary>
    private string LoadDirectory(Slot slot)
    {
        if (!slot.Pinned)
        {
            return slot.Directory;
        }

        string copy = Path.Combine(BuildCopiesDirectory, $"{slot.Manifest?.Id}-{Interlocked.Increment(ref _buildCopies)}");
        try
        {
            CopyFolder(slot.Directory, copy);
            return copy;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Loading from the build itself still works; only rebuilding it while Notch runs does not.
            _log.Write(LogSource, "warn", $"Could not copy the build in {slot.Directory} ({e.Message}); loading it from there, which locks it.");
            return slot.Directory;
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    /// <summary>
    /// Removes copies of development builds that no running Notch is using any more. Each run copies into a folder
    /// named after its process, and a folder of a process that is still running is left alone.
    /// </summary>
    private void DeleteOldBuildCopies(bool includeOwn = false)
    {
        string? root = Path.GetDirectoryName(BuildCopiesDirectory);
        if (root is null || !Directory.Exists(root))
        {
            return;
        }

        foreach (string folder in Directory.GetDirectories(root))
        {
            bool own = string.Equals(folder, BuildCopiesDirectory, StringComparison.OrdinalIgnoreCase);
            if (own ? !includeOwn : !int.TryParse(Path.GetFileName(folder), out int process) || IsRunning(process))
            {
                continue;
            }

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still loaded by a running copy of Notch.
            }
        }
    }

    private static bool IsRunning(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Watches a development build's folder and reloads it once a rebuild has settled.</summary>
    private void WatchBuild(string directory)
    {
        if (!ReloadBuilds || _buildWatches.ContainsKey(directory) || !Directory.Exists(directory))
        {
            return;
        }

        if (_buildWatches.Count == 0)
        {
            DeleteOldBuildCopies();
        }

        _buildWatches[directory] = new BuildWatch(directory, BuildSettleTime, () => ReloadBuild(directory));
    }

    private sealed class BuildWatch : IDisposable
    {
        private readonly FileSystemWatcher _watcher;
        private readonly Timer _settle;
        private readonly TimeSpan _wait;

        public BuildWatch(string directory, TimeSpan wait, Action changed)
        {
            _wait = wait;
            _settle = new Timer(_ =>
            {
                try
                {
                    changed();
                }
                catch (Exception)
                {
                    // Plugin code ran in there; nothing it does may end the app.
                }
            });
            _watcher = new FileSystemWatcher(directory) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            _watcher.Changed += (_, _) => Restart();
            _watcher.Created += (_, _) => Restart();
            _watcher.Deleted += (_, _) => Restart();
            _watcher.Renamed += (_, _) => Restart();
            _watcher.EnableRaisingEvents = true;
        }

        public void Dispose()
        {
            _watcher.Dispose();
            _settle.Dispose();
        }

        private void Restart() => _settle.Change(_wait, Timeout.InfiniteTimeSpan);
    }

    private static IEnumerable<string> Subdirectories(string directory)
    {
        try
        {
            // Names starting with a dot are PluginInstaller's work folders.
            return Directory.Exists(directory)
                ? [.. Directory.GetDirectories(directory)
                    .Where(d => !Path.GetFileName(d).StartsWith('.'))
                    .Order(StringComparer.OrdinalIgnoreCase)]
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void Add(string directory, bool pinned, bool builtIn = false)
    {
        if (_slots.Any(s => string.Equals(s.Directory, directory, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var slot = new Slot(directory, pinned, builtIn);
        try
        {
            string manifestPath = Path.Combine(directory, PluginManifest.FileName);
            if (!File.Exists(manifestPath))
            {
                // Any other folder in a plugins directory is simply not a plugin.
                if (!pinned)
                {
                    return;
                }

                throw new PluginLoadException($"There is no {PluginManifest.FileName} in this folder.");
            }

            PluginManifest manifest = PluginManifest.Parse(File.ReadAllText(manifestPath));
            if (_slots.FirstOrDefault(s => s.Manifest?.Id == manifest.Id) is { } other)
            {
                // A --plugin= build of an installed plugin runs in its place, but must not touch the real copy's
                // options and data: it gets a folder of its own.
                if (other.Pinned && !pinned && other.DataId == manifest.Id)
                {
                    other.DataId = DevelopmentDataId(manifest.Id);
                    _log.Write(LogSource, "warn", $"The build in {other.Directory} has the id of the installed {manifest.Id}; it keeps its options and files in plugin-data\\{other.DataId} so the installed copy's are left alone.");
                }

                throw new PluginLoadException($"Its id '{manifest.Id}' is already used by the plugin in {other.Directory}.");
            }

            slot.Manifest = manifest;
            slot.DataId = manifest.Id;
        }
        catch (Exception e) when (e is PluginLoadException or IOException or UnauthorizedAccessException)
        {
            slot.Status = PluginStatus.Invalid;
            slot.Error = e.Message;
            _log.Write(LogSource, "error", $"Ignoring the plugin in {directory}: {e.Message}");
        }

        _slots.Add(slot);
    }

    private void Start(Slot slot, PluginManifest manifest)
    {
        try
        {
            if (Refusal(slot, manifest) is { } refusal)
            {
                slot.Status = PluginStatus.Failed;
                slot.Error = refusal;
                _log.Write(LogSource, "warn", $"{manifest.Id} was not started. {refusal}");
                return;
            }

            slot.Factory ??= _loader(manifest, LoadDirectory(slot));
            slot.Host = new PluginHost(
                manifest, slot.Directory, Path.Combine(_dataDirectory, slot.DataId ?? manifest.Id), _activities, _cards, Pages, Themes, Glow, Audio, ShellState, Bus, _log, Widgets, Palette, Hotkeys, Deadlines, Pill);
            slot.Instance = slot.Factory();
            slot.Instance.Start(slot.Host);

            slot.Status = PluginStatus.Running;
            slot.Error = null;
            _log.Write(LogSource, "info", $"Started {manifest.Id} {manifest.Version}".TrimEnd());
        }
        catch (Exception e)
        {
            // Plugin code can throw anything, and none of it may take the app down.
            // Reflection wraps what the plugin's constructor threw; the cause is what the user needs.
            Exception cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;

            slot.Host?.Close();
            slot.Host = null;
            slot.Instance = null;
            slot.Status = PluginStatus.Failed;
            slot.Error = cause.Message;
            _log.Write(LogSource, "error", $"{manifest.Id} failed to start.", cause);
        }
    }

    /// <summary>Why a plugin must not be started now, or null when it may be.</summary>
    private string? Refusal(Slot slot, PluginManifest manifest)
    {
        if (_checks is null)
        {
            return null;
        }

        string hash = PluginTrustStore.TreeHash(slot.Directory);

        // Reading the list parses the whole cached plugin registry, so one SetEnabled reads it once for all the plugins it starts.
        if (_checks.Revocations is { } revocations
            && PluginRevocations.Find(_inEnabledPass ? (_passRevocations ??= revocations()) : revocations(), manifest.Id, hash) is { } revoked)
        {
            _checks.Audit.Record(manifest.Id, PluginAuditKinds.Revoked, revoked.Reason);
            return "Withdrawn by the plugin list" + (revoked.Reason.Length > 0 ? ": " + revoked.Reason : ".");
        }

        ScanReport scan = PluginScanner.Scan(slot.Directory);
        if (scan.Blocked)
        {
            _checks.Audit.Record(manifest.Id, PluginAuditKinds.Blocked, string.Join("; ", scan.Findings.Where(f => f.Severity == ScanSeverity.Block).Select(f => f.Detail)));
            return scan.BlockReason;
        }

        // A plugin run with --plugin= is the developer's own build, which changes all the time; a built-in one came
        // with Notch, which the user already chose to run.
        if (!slot.Pinned && !slot.BuiltIn && _checks.Trust is { } trust && !trust.IsApproved(manifest.Id, hash))
        {
            _checks.Audit.Record(manifest.Id, PluginAuditKinds.Quarantined, trust.HasRecord(manifest.Id) ? "files changed" : "not approved");
            return trust.HasRecord(manifest.Id)
                ? "Its files changed since you approved it. Switch it off and on again to review it."
                : "Not approved yet. Switch it on in Settings to review and approve it.";
        }

        _checks.Audit.Record(manifest.Id, PluginAuditKinds.Started, scan.Findings.Count == 0 ? "no findings" : $"{scan.Findings.Count} findings");
        return null;
    }

    /// <summary>What the user is shown before switching a plugin on. Null when there is no plugin with this id.</summary>
    public PluginReview? Review(string pluginId)
    {
        Slot? slot;
        lock (_gate)
        {
            slot = _slots.FirstOrDefault(s => s.Manifest?.Id == pluginId);
        }

        if (slot?.Manifest is not { } manifest)
        {
            return null;
        }

        string hash = PluginTrustStore.TreeHash(slot.Directory);
        bool approved = _checks?.Trust?.IsApproved(pluginId, hash) ?? true;
        return new PluginReview(
            slot.ToInfo(),
            manifest.Permissions,
            PluginScanner.Scan(slot.Directory),
            approved,
            !approved && (_checks?.Trust?.HasRecord(pluginId) ?? false),
            _checks?.Revocations is { } revocations ? PluginRevocations.Find(revocations(), pluginId, hash) : null);
    }

    /// <summary>Records that the user approved the plugin's files as they are now. False when there is no such plugin.</summary>
    public bool Approve(string pluginId, string detail = "approved by the user")
    {
        Slot? slot;
        lock (_gate)
        {
            slot = _slots.FirstOrDefault(s => s.Manifest?.Id == pluginId);
        }

        if (slot?.Manifest is null || _checks?.Trust is not { } trust)
        {
            return false;
        }

        trust.Approve(pluginId, PluginTrustStore.TreeHash(slot.Directory));
        _checks.Audit.Record(pluginId, PluginAuditKinds.Approved, detail);
        return true;
    }

    /// <summary>
    /// Records that the user approved the files in <paramref name="directory"/> for a plugin, e.g. an
    /// update that waits for a restart. Moving the folder does not change what is approved: the
    /// record is of the files' names and contents.
    /// </summary>
    public bool ApproveFiles(string pluginId, string directory, string detail)
    {
        if (_checks?.Trust is not { } trust || !Directory.Exists(directory))
        {
            return false;
        }

        trust.Approve(pluginId, PluginTrustStore.TreeHash(directory));
        _checks.Audit.Record(pluginId, PluginAuditKinds.Approved, detail);
        return true;
    }

    /// <summary>
    /// Stops running plugins that the registry has withdrawn since they started. Call after the
    /// registry was loaded. Returns the ids of the plugins that were stopped.
    /// </summary>
    public IReadOnlyList<string> EnforceRevocations()
    {
        if (_checks?.Revocations is not { } revocations)
        {
            return [];
        }

        IReadOnlyList<Revocation> list = revocations();
        List<string> stopped = [];
        lock (_gate)
        {
            foreach (Slot slot in _slots.Where(s => s.Status == PluginStatus.Running && s.Manifest is not null).ToList())
            {
                if (PluginRevocations.Find(list, slot.Manifest!.Id, PluginTrustStore.TreeHash(slot.Directory)) is not { } revoked)
                {
                    continue;
                }

                stopped.Add(slot.Manifest.Id);
                _checks.Audit.Record(slot.Manifest.Id, PluginAuditKinds.Revoked, revoked.Reason);
                Stop(slot);
                slot.Status = PluginStatus.Failed;
                slot.Error = "Withdrawn by the plugin list" + (revoked.Reason.Length > 0 ? ": " + revoked.Reason : ".");
            }
        }

        if (stopped.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return stopped;
    }

    /// <summary>
    /// Approves plugins that were switched on before approval existed, so updating Notch does not
    /// switch them off. Plugins that already have a record are left alone.
    /// </summary>
    public void ApproveExisting(IEnumerable<string> pluginIds)
    {
        foreach (string id in pluginIds)
        {
            if (_checks?.Trust is { } trust && !trust.HasRecord(id))
            {
                Approve(id, "carried over from an earlier version of Notch");
            }
        }
    }

    /// <summary>
    /// The kill switch: stops every running plugin and leaves them switched off. A plugin runs
    /// inside Notch, so one that ignores <see cref="INotchPlugin.Stop"/> cannot be interrupted;
    /// everything it was showing is removed regardless, and it is left switched off.
    /// Returns the ids of the plugins that were running.
    /// </summary>
    public IReadOnlyList<string> KillAll(string reason)
    {
        List<string> stopped = [];
        lock (_gate)
        {
            foreach (Slot slot in _slots.Where(s => s.Status == PluginStatus.Running && s.Manifest is not null))
            {
                stopped.Add(slot.Manifest!.Id);
                _checks?.Audit.Record(slot.Manifest.Id, PluginAuditKinds.Killed, reason);
                Stop(slot);
            }
        }

        _log.Write(LogSource, "warn", $"All plugins were stopped: {reason}");
        Changed?.Invoke(this, EventArgs.Empty);
        return stopped;
    }

    private void Stop(Slot slot)
    {
        string id = slot.Manifest!.Id;
        try
        {
            slot.Instance?.Stop();
            _log.Write(LogSource, "info", $"Stopped {id}");
        }
        catch (Exception e)
        {
            _log.Write(LogSource, "error", $"{id} failed while stopping.", e);
        }

        slot.Host?.Close();
        slot.Host = null;
        slot.Instance = null;
        slot.Status = PluginStatus.Disabled;
    }

    private sealed class Slot(string directory, bool pinned, bool builtIn)
    {
        public string Directory { get; } = directory;

        public bool Pinned { get; } = pinned;

        public bool BuiltIn { get; } = builtIn;

        public PluginManifest? Manifest { get; set; }

        /// <summary>The name of its folder under plugin-data: its id, unless it is a development build of an installed plugin.</summary>
        public string? DataId { get; set; }

        public PluginStatus Status { get; set; } = PluginStatus.Disabled;

        public string? Error { get; set; }

        /// <summary>Kept after the first load: an assembly cannot be loaded twice, but the plugin can be restarted.</summary>
        public Func<INotchPlugin>? Factory { get; set; }

        public INotchPlugin? Instance { get; set; }

        public PluginHost? Host { get; set; }

        public PluginInfo ToInfo() => new(
            Manifest?.Id,
            Manifest?.Name ?? Path.GetFileName(Directory.TrimEnd('\\', '/')),
            Manifest?.Version,
            Manifest?.Author,
            Manifest?.Description,
            Directory,
            Status,
            Error,
            Pinned || BuiltIn,
            BuiltIn ? null : PluginOrigin.SourceOf(Directory, Manifest)?.ToString(),
            BuiltIn ? null : PluginOrigin.Read(Directory)?.Tag,
            Manifest?.Settings,
            Manifest?.Permissions,
            BuiltIn);
    }
}
