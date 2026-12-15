using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using SaveVault.Application.Watcher;

namespace SaveVault.Infrastructure.Watcher;

public static class ProcessLists
{
    public static IProcessList ForCurrentOs() => OperatingSystem.IsWindows()
        ? new WindowsProcessList()
        : new ProcFsProcessList("/proc");
}

/// <summary>
/// Windows: the process table from the OS, and each new process's executable path once (by id and name), through
/// <c>QueryFullProcessImageName</c> with the least access right. No WMI, no handles kept open.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsProcessList : IProcessList
{
    private const uint QueryLimitedInformation = 0x1000;
    private readonly Dictionary<(int, string), string?> _paths = [];

    public IReadOnlyList<RunningProcess> Current()
    {
        var processes = Process.GetProcesses();
        var result = new List<RunningProcess>(processes.Length);
        var seen = new HashSet<(int, string)>();
        foreach (var process in processes)
        {
            using (process)
            {
                var key = (process.Id, process.ProcessName);
                seen.Add(key);
                if (!_paths.TryGetValue(key, out var path))
                {
                    path = ImagePath(process.Id);
                    _paths[key] = path;
                }

                result.Add(new RunningProcess(process.Id, process.ProcessName, path, null));
            }
        }

        foreach (var gone in _paths.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _paths.Remove(gone);
        }

        return result;
    }

    private static string? ImagePath(int id)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, (uint)id);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            unsafe
            {
                const int Capacity = 1024;
                var buffer = stackalloc char[Capacity];
                var size = (uint)Capacity;
                return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(IntPtr process, uint flags, char* name, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}

/// <summary>
/// Linux: <c>/proc</c>. Each poll lists the process folders and reads <c>comm</c>; a new process's <c>exe</c> link and
/// <c>cmdline</c> are read once. procfs lives in memory, so a poll touches no disk.
/// </summary>
public sealed class ProcFsProcessList(string root) : IProcessList
{
    private readonly Dictionary<(int, string), (string? Path, string? CommandLine)> _known = [];

    public IReadOnlyList<RunningProcess> Current()
    {
        var result = new List<RunningProcess>();
        var seen = new HashSet<(int, string)>();
        IEnumerable<string> folders;
        try
        {
            folders = Directory.EnumerateDirectories(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return result;
        }

        foreach (var folder in folders)
        {
            if (!int.TryParse(System.IO.Path.GetFileName(folder), out var id))
            {
                continue;
            }

            var name = ReadText(System.IO.Path.Combine(folder, "comm"))?.Trim();
            if (name is null)
            {
                continue; // gone since the listing
            }

            var key = (id, name);
            seen.Add(key);
            if (!_known.TryGetValue(key, out var details))
            {
                details = (ReadLink(System.IO.Path.Combine(folder, "exe")),
                    ReadText(System.IO.Path.Combine(folder, "cmdline"))?.Replace('\0', ' ').Trim());
                _known[key] = details;
            }

            result.Add(new RunningProcess(id, name, details.Path, details.CommandLine));
        }

        foreach (var gone in _known.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _known.Remove(gone);
        }

        return result;
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ReadLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
