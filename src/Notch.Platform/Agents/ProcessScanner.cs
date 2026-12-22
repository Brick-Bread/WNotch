using System.Management;
using System.Runtime.InteropServices;
using Notch.Core.Agents;

namespace Notch.Platform.Agents;

/// <summary>
/// Lists the running programs. Names and parents come from a cheap snapshot of the whole process
/// table; the command line, path and start time are asked of Windows only for programs that could
/// be an agent (or one of the desktop apps whose sessions are read), and remembered, so a scan every few seconds costs next to nothing.
/// </summary>
public sealed class ProcessScanner
{
    private readonly Dictionary<int, Detail> _details = [];

    // Kept between scans, which run every few seconds over a few hundred programs, so a scan that finds what the
    // last one did allocates little: the table and lookups are reused, and so are names and snapshots that did not change.
    private readonly List<(int Pid, int Parent, string Name)> _table = [];
    private readonly Dictionary<int, (int Pid, int Parent, string Name)> _live = [];
    private readonly List<int> _needed = [];
    private Dictionary<int, string> _names = [];
    private Dictionary<int, string> _nextNames = [];
    private Dictionary<int, ProcessSnapshot> _snapshots = [];
    private Dictionary<int, ProcessSnapshot> _nextSnapshots = [];

    /// <summary>The running programs, or an empty list when Windows would not say.</summary>
    public IReadOnlyList<ProcessSnapshot> Scan()
    {
        List<(int Pid, int Parent, string Name)> table = ReadTable();
        if (table.Count == 0)
        {
            return [];
        }

        // Forget programs that have gone, and ones whose id was reused by something else.
        Dictionary<int, (int Pid, int Parent, string Name)> live = _live;
        live.Clear();
        foreach ((int Pid, int Parent, string Name) process in table)
        {
            live[process.Pid] = process;
        }

        foreach ((int pid, Detail detail) in _details)
        {
            // Removing while going through the dictionary is allowed; it is what keeps this from copying the keys.
            if (!live.TryGetValue(pid, out var current) || current.Parent != detail.Parent || !current.Name.Equals(detail.Name, StringComparison.OrdinalIgnoreCase))
            {
                _details.Remove(pid);
            }
        }

        _needed.Clear();
        foreach ((int pid, int _, string name) in table)
        {
            if (!_details.ContainsKey(pid) && (AgentCatalog.IsAgentProgram(name) || AgentCatalog.IsRuntime(name) || AppSessions.IsAppProgram(name) || OpenChamber.IsProgram(name)))
            {
                _needed.Add(pid);
            }
        }

        if (_needed.Count > 0)
        {
            Fetch([.. _needed], live);
        }

        // Snapshots are records nobody changes, so one that would come out the same is handed out again.
        var result = new ProcessSnapshot[table.Count];
        _nextSnapshots.Clear();
        for (int i = 0; i < table.Count; i++)
        {
            (int pid, int parent, string name) = table[i];
            _details.TryGetValue(pid, out Detail? detail);
            if (!_snapshots.TryGetValue(pid, out ProcessSnapshot? snapshot)
                || snapshot.ParentPid != parent
                || !ReferenceEquals(snapshot.Name, name)
                || snapshot.CommandLine != detail?.CommandLine
                || snapshot.ExecutablePath != detail?.Path
                || snapshot.StartedAt != detail?.StartedAt
                || snapshot.WorkingDirectory != detail?.WorkingDirectory)
            {
                snapshot = new ProcessSnapshot(pid, parent, name, detail?.CommandLine, detail?.Path, detail?.StartedAt, detail?.WorkingDirectory);
            }

            result[i] = snapshot;
            _nextSnapshots[pid] = snapshot;
        }

        (_snapshots, _nextSnapshots) = (_nextSnapshots, _snapshots);
        return result;
    }

    private void Fetch(int[] pids, Dictionary<int, (int Pid, int Parent, string Name)> live)
    {
        // Remembered as "nothing known" even when the question fails, so it is not asked every scan.
        foreach (int pid in pids)
        {
            (int _, int parent, string name) = live[pid];
            _details[pid] = new Detail(parent, name, null, null, null, null);
        }

        foreach (int[] batch in pids.Chunk(60))
        {
            try
            {
                string filter = string.Join(" OR ", batch.Select(pid => $"ProcessId={pid}"));
                using var searcher = new ManagementObjectSearcher(
                    $"SELECT ProcessId, CommandLine, ExecutablePath, CreationDate FROM Win32_Process WHERE {filter}");
                foreach (ManagementBaseObject item in searcher.Get())
                {
                    using (item)
                    {
                        int pid = Convert.ToInt32(item["ProcessId"]);
                        if (!_details.TryGetValue(pid, out Detail? old))
                        {
                            continue;
                        }

                        DateTime? started = item["CreationDate"] is string text && text.Length > 0
                            ? ManagementDateTimeConverter.ToDateTime(text).ToUniversalTime()
                            : null;
                        _details[pid] = old with
                        {
                            CommandLine = item["CommandLine"] as string,
                            Path = item["ExecutablePath"] as string,
                            StartedAt = started,
                            WorkingDirectory = ProcessDirectory.TryRead(pid),
                        };
                    }
                }
            }
            catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                // Without details a runtime cannot be told apart, so only programs named for an agent are found.
            }
        }
    }

    private unsafe List<(int Pid, int Parent, string Name)> ReadTable()
    {
        List<(int Pid, int Parent, string Name)> result = _table;
        result.Clear();
        nint snapshot = ProcessNative.CreateToolhelp32Snapshot(ProcessNative.TH32CS_SNAPPROCESS, 0);
        if (snapshot is 0 or -1)
        {
            return result;
        }

        try
        {
            var entry = new ProcessNative.PROCESSENTRY32W { dwSize = (uint)sizeof(ProcessNative.PROCESSENTRY32W) };
            _nextNames.Clear();
            for (bool ok = ProcessNative.Process32First(snapshot, ref entry); ok; ok = ProcessNative.Process32Next(snapshot, ref entry))
            {
                // The same program under the same id keeps the name string it had at the last scan.
                int pid = (int)entry.th32ProcessID;
                ReadOnlySpan<char> exe = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)entry.szExeFile);
                if (!_names.TryGetValue(pid, out string? name) || !exe.SequenceEqual(name))
                {
                    name = new string(exe);
                }

                _nextNames[pid] = name;
                result.Add((pid, (int)entry.th32ParentProcessID, name));
            }

            (_names, _nextNames) = (_nextNames, _names);
        }
        finally
        {
            ProcessNative.CloseHandle(snapshot);
        }

        return result;
    }

    private sealed record Detail(int Parent, string Name, string? CommandLine, string? Path, DateTime? StartedAt, string? WorkingDirectory);
}
