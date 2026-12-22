using System.Buffers;
using System.IO;
using System.Text;
using Notch.Core.Agents;

namespace Notch.App.Agents;

/// <summary>One session of a desktop app, as its files say right now.</summary>
/// <param name="Key">Unique among all entries on the board.</param>
/// <param name="Viewed">When the app says the user last looked at it; null when the app does not keep that.</param>
internal sealed record AppSession(
    string Key,
    DesktopApp App,
    string? Title,
    string? Folder,
    TurnReading Turn,
    DateTime? Viewed,
    bool AwaitingPerson);

/// <summary>
/// Reads the sessions the Claude and ChatGPT desktop apps keep on disk: the Claude app's session
/// files with Claude Code's transcripts, and Codex's thread transcripts. Files that have not
/// changed since the last read are not read again, so reading every few seconds stays cheap.
/// </summary>
internal sealed class AppSessionReader
{
    /// <summary>How recently a Claude app session must have done something to be listed.</summary>
    private static readonly TimeSpan ClaudeRecent = TimeSpan.FromHours(6);

    /// <summary>How recently a ChatGPT thread must have done something to be listed. The app runs one server for all, so its threads cannot be counted.</summary>
    private static readonly TimeSpan ChatGptRecent = TimeSpan.FromHours(1);

    private const int MaxChatGptSessions = 5;

    /// <summary>How much of the end of a transcript is read; enough for the last few lines, however long a tool's output.</summary>
    private const int TailBytes = 256 * 1024;

    /// <summary>How long the list of folders the Claude app keeps sessions in is trusted; the packaged app is rarely installed or removed.</summary>
    private static readonly TimeSpan ClaudeFoldersEvery = TimeSpan.FromMinutes(5);

    /// <summary>How long a transcript that could not be found is not looked for again; it is written when the session starts.</summary>
    private static readonly TimeSpan TranscriptMissRetry = TimeSpan.FromSeconds(30);

    /// <summary>How often every Codex date folder is gone through, rather than just the last few days'.</summary>
    private static readonly TimeSpan CodexFullScanEvery = TimeSpan.FromMinutes(1);

    private readonly Dictionary<string, (DateTime Written, ClaudeAppSession? Session)> _claudeFiles = [];
    private readonly Dictionary<string, (DateTime Written, long Length, TurnReading Turn)> _turns = [];
    private readonly Dictionary<string, string> _transcriptPaths = [];
    private readonly Dictionary<string, DateTime> _transcriptMisses = [];
    private readonly Dictionary<string, (CodexThreadMeta Meta, DateTime Seen)> _codexMeta = [];

    /// <summary>Transcripts whose turn was read in this pass; the rest are let go of afterwards.</summary>
    private readonly HashSet<string> _turnsUsed = [];
    private readonly HashSet<string> _transcriptIdsUsed = [];

    private (DateTime Due, string[] Folders) _claudeFolders = (DateTime.MinValue, []);

    /// <summary>Codex threads, outside the last few days' folders, that the last full pass found written lately.</summary>
    private HashSet<string> _codexOlderLive = [];
    private DateTime _codexFullScanDue = DateTime.MinValue;
    private (DateTime Written, Dictionary<string, string> Titles) _codexTitles = (DateTime.MinValue, []);

    private static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string ClaudeConfig => Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } custom
        ? custom
        : Path.Combine(UserProfile, ".claude");

    private static string CodexHome => Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } custom
        ? custom
        : Path.Combine(UserProfile, ".codex");

    /// <summary>The sessions of the apps that are running.</summary>
    public IReadOnlyList<AppSession> Read(IReadOnlyList<RunningApp> apps, DateTime now)
    {
        var result = new List<AppSession>();
        _turnsUsed.Clear();
        _transcriptIdsUsed.Clear();
        foreach (RunningApp app in apps)
        {
            try
            {
                result.AddRange(app.App == DesktopApp.Claude ? ReadClaude(app, now) : ReadChatGpt(now));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Tried again at the next scan.
            }
        }

        // What no session of a running app needs now is let go of, so the caches do not grow over days of use.
        Forget(_turns, _turnsUsed);
        Forget(_transcriptPaths, _transcriptIdsUsed);
        Forget(_transcriptMisses, _transcriptIdsUsed);
        return result;
    }

    private IEnumerable<AppSession> ReadClaude(RunningApp app, DateTime now)
    {
        // The app runs one Claude Code program for every session it has open, so that many of the
        // latest sessions are the open ones.
        if (app.Workers == 0)
        {
            return [];
        }

        var sessions = new List<(ClaudeAppSession Session, string? Transcript, DateTime Last)>();
        var seen = new HashSet<string>();
        foreach (string root in ClaudeSessionFolders(now))
        {
            foreach (FileInfo file in new DirectoryInfo(root).EnumerateFiles("local_*.json", SearchOption.AllDirectories))
            {
                seen.Add(file.FullName);
                if (now - file.LastWriteTimeUtc > ClaudeRecent)
                {
                    continue;
                }

                if (!_claudeFiles.TryGetValue(file.FullName, out var cached) || cached.Written != file.LastWriteTimeUtc)
                {
                    _claudeFiles[file.FullName] = cached = (file.LastWriteTimeUtc, AppSessions.ReadClaudeSession(ReadAll(file.FullName)));
                }

                if (cached.Session is not { Archived: false } session)
                {
                    continue;
                }

                _transcriptIdsUsed.Add(session.TranscriptId);
                string? transcript = FindTranscript(session.TranscriptId, now);
                DateTime last = Latest(session.LastActivity, transcript is null ? null : File.GetLastWriteTimeUtc(transcript));
                if (now - last <= ClaudeRecent)
                {
                    sessions.Add((session, transcript, last));
                }
            }
        }

        Forget(_claudeFiles, seen);
        // The packaged app's folder can be the roaming one seen through a second path.
        return sessions
            .OrderByDescending(s => s.Last)
            .DistinctBy(s => s.Session.Id)
            .Take(app.Workers)
            .Select(s => new AppSession(
                "app-claude-" + s.Session.Id,
                DesktopApp.Claude,
                s.Session.Title,
                s.Session.Folder,
                s.Transcript is null ? new TurnReading(TurnState.Unknown, s.Session.LastActivity) : Turn(s.Transcript, AppSessions.ReadClaudeTurn),
                s.Session.LastFocused,
                s.Session.AwaitingPerson))
            .ToArray();
    }

    private IEnumerable<AppSession> ReadChatGpt(DateTime now)
    {
        string sessions = Path.Combine(CodexHome, "sessions");
        if (!Directory.Exists(sessions))
        {
            return [];
        }

        Dictionary<string, string> titles = CodexTitles();
        var found = new List<(CodexThreadMeta Meta, string Path, DateTime Written)>();
        foreach (FileInfo file in CodexThreadFiles(sessions, now))
        {
            if (now - file.LastWriteTimeUtc > ChatGptRecent)
            {
                continue;
            }

            CodexThreadMeta? meta;
            if (_codexMeta.TryGetValue(file.FullName, out var known))
            {
                meta = known.Meta;
                _codexMeta[file.FullName] = (meta, now);
            }
            else
            {
                // A thread whose first line is not written yet is looked at again next time.
                meta = AppSessions.ReadCodexMeta(ReadFirstLine(file.FullName));
                if (meta is not null)
                {
                    _codexMeta[file.FullName] = (meta, now);
                }
            }

            // Threads of the Codex command line are found as running programs already.
            if (meta is { FromApp: true, Subagent: false })
            {
                found.Add((meta, file.FullName, file.LastWriteTimeUtc));
            }
        }

        return found
            .OrderByDescending(f => f.Written)
            .Take(MaxChatGptSessions)
            .Select(f => new AppSession(
                "app-chatgpt-" + f.Meta.Id,
                DesktopApp.ChatGpt,
                titles.GetValueOrDefault(f.Meta.Id),
                f.Meta.Folder,
                Turn(f.Path, AppSessions.ReadCodexTurn),
                null,
                false))
            .ToArray();
    }

    /// <summary>
    /// The Codex threads worth a look. They are filed by the day they started (YYYY\MM\DD), so a recent one is
    /// nearly always in the last few days' folders, and only those are gone through at every scan. A thread
    /// carried on long after it started sits in an older folder; a pass through all of them every minute finds
    /// those, and keeps them in view until they go quiet.
    /// </summary>
    private IEnumerable<FileInfo> CodexThreadFiles(string sessions, DateTime now)
    {
        var root = new DirectoryInfo(sessions);
        if (now >= _codexFullScanDue)
        {
            _codexFullScanDue = now + CodexFullScanEvery;
            FileInfo[] all = [.. root.EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories)];
            var recentFolders = new HashSet<string>(RecentCodexFolders(root).Select(d => d.FullName), StringComparer.OrdinalIgnoreCase);
            _codexOlderLive = new HashSet<string>(
                all.Where(f => now - f.LastWriteTimeUtc <= ChatGptRecent && !recentFolders.Contains(f.DirectoryName ?? "")).Select(f => f.FullName),
                StringComparer.OrdinalIgnoreCase);

            // Threads not seen lately are let go of; their first line is read again should they come back.
            foreach ((string path, (CodexThreadMeta _, DateTime seen)) in _codexMeta)
            {
                if (now - seen > ChatGptRecent)
                {
                    _codexMeta.Remove(path);
                }
            }

            return all;
        }

        var files = new List<FileInfo>();
        foreach (DirectoryInfo day in RecentCodexFolders(root))
        {
            files.AddRange(day.EnumerateFiles("rollout-*.jsonl"));
        }

        foreach (string path in _codexOlderLive)
        {
            var file = new FileInfo(path);
            if (file.Exists)
            {
                files.Add(file);
            }
        }

        return files;
    }

    /// <summary>The last few days' folders, newest first, as UsageService looks through them.</summary>
    private static IEnumerable<DirectoryInfo> RecentCodexFolders(DirectoryInfo root) => root
        .EnumerateDirectories().OrderByDescending(d => d.Name).Take(2)
        .SelectMany(year => year.EnumerateDirectories().OrderByDescending(d => d.Name).Take(2))
        .SelectMany(month => month.EnumerateDirectories().OrderByDescending(d => d.Name).Take(3))
        .OrderByDescending(d => d.FullName, StringComparer.OrdinalIgnoreCase)
        .Take(3);

    /// <summary>
    /// The folders the Claude app keeps its session files in, looked up again every few minutes: looking through
    /// every installed package for the packaged app is not something to do every few seconds.
    /// </summary>
    private IEnumerable<string> ClaudeSessionFolders(DateTime now)
    {
        if (now >= _claudeFolders.Due)
        {
            _claudeFolders = (now + ClaudeFoldersEvery, [.. FindClaudeSessionFolders()]);
        }

        // One that went away since is passed over, as it would not have been listed.
        return _claudeFolders.Folders.Where(Directory.Exists);
    }

    /// <summary>Where the Claude app keeps its session files: its roaming folder, or the packaged app's copy of it.</summary>
    private static IEnumerable<string> FindClaudeSessionFolders()
    {
        string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude-code-sessions");
        if (Directory.Exists(roaming))
        {
            yield return roaming;
        }

        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (!Directory.Exists(packages))
        {
            yield break;
        }

        foreach (string package in Directory.EnumerateDirectories(packages, "Claude_*"))
        {
            string packaged = Path.Combine(package, "LocalCache", "Roaming", "Claude", "claude-code-sessions");
            if (Directory.Exists(packaged))
            {
                yield return packaged;
            }
        }
    }

    /// <summary>The transcript Claude Code writes for a session: projects\&lt;folder&gt;\&lt;id&gt;.jsonl.</summary>
    private string? FindTranscript(string id, DateTime now)
    {
        if (_transcriptPaths.TryGetValue(id, out string? known) && File.Exists(known))
        {
            return known;
        }

        // Looking through every project folder for one that is not there is the costly case; not every scan.
        if (_transcriptMisses.TryGetValue(id, out DateTime retry) && now < retry)
        {
            return null;
        }

        string projects = Path.Combine(ClaudeConfig, "projects");
        if (!Directory.Exists(projects))
        {
            return null;
        }

        foreach (string folder in Directory.EnumerateDirectories(projects))
        {
            string path = Path.Combine(folder, id + ".jsonl");
            if (File.Exists(path))
            {
                _transcriptPaths[id] = path;
                _transcriptMisses.Remove(id);
                return path;
            }
        }

        _transcriptMisses[id] = now + TranscriptMissRetry;
        return null;
    }

    private TurnReading Turn(string path, Func<IReadOnlyList<string>, TurnReading> read)
    {
        _turnsUsed.Add(path);
        var file = new FileInfo(path);
        if (_turns.TryGetValue(path, out var cached) && cached.Written == file.LastWriteTimeUtc && cached.Length == file.Length)
        {
            return cached.Turn;
        }

        TurnReading turn = read(ReadTail(path));
        _turns[path] = (file.LastWriteTimeUtc, file.Length, turn);
        return turn;
    }

    private Dictionary<string, string> CodexTitles()
    {
        string path = Path.Combine(CodexHome, "session_index.jsonl");
        if (!File.Exists(path))
        {
            return [];
        }

        DateTime written = File.GetLastWriteTimeUtc(path);
        if (_codexTitles.Written != written)
        {
            _codexTitles = (written, AppSessions.ReadCodexTitles(ReadAll(path).Split('\n')));
        }

        return _codexTitles.Titles;
    }

    /// <summary>The last lines of a file another program is still writing; the first, cut in half, is left out when the file is longer than what is read.</summary>
    private static IReadOnlyList<string> ReadTail(string path)
    {
        using FileStream stream = Open(path);
        long start = Math.Max(0, stream.Length - TailBytes);
        stream.Seek(start, SeekOrigin.Begin);
        int length = (int)(stream.Length - start);

        // Borrowed rather than made: a quarter of a megabyte each time a transcript changes adds up.
        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            stream.ReadExactly(buffer, 0, length);
            string[] lines = Encoding.UTF8.GetString(buffer, 0, length).Split('\n');
            return start > 0 ? lines[1..] : lines;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string ReadFirstLine(string path)
    {
        using var reader = new StreamReader(Open(path), Encoding.UTF8);
        return reader.ReadLine() ?? "";
    }

    private static string ReadAll(string path)
    {
        using var reader = new StreamReader(Open(path), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static DateTime Latest(DateTime? a, DateTime? b) =>
        new[] { a ?? DateTime.MinValue, b ?? DateTime.MinValue }.Max();

    private static void Forget<T>(Dictionary<string, T> cache, HashSet<string> keep)
    {
        foreach (string gone in cache.Keys.Where(k => !keep.Contains(k)).ToArray())
        {
            cache.Remove(gone);
        }
    }
}
