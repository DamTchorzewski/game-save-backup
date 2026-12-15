using SaveVault.Domain.Games;

namespace SaveVault.Application.Watcher;

/// <summary>A process as the watcher sees it: its executable and command line, when the OS tells them.</summary>
public sealed record RunningProcess(int Id, string Name, string? Path, string? CommandLine);

/// <summary>The processes running now. Implementations cache what they can, so a poll costs little.</summary>
public interface IProcessList
{
    IReadOnlyList<RunningProcess> Current();
}

/// <summary>
/// Tells which games run: a process runs a game when its executable, or a path in its command line, lies inside the
/// game's install folder. The command line matters on Linux, where Proton and Wine run a Windows game as
/// <c>wine64-preloader … Z:\home\…\common\Game\game.exe</c>.
/// </summary>
public sealed class GameMatcher
{
    private readonly List<(string Folder, DetectedGame Game)> _folders;

    public GameMatcher(IEnumerable<DetectedGame> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        _folders =
        [
            .. games
                .Where(g => g is { HasSaves: true, Installation: not null })
                .Select(g => (Folder: Normalize(g.Installation!.InstallDir).TrimEnd('/') + "/", Game: g))
                .Where(e => e.Folder.Trim('/').Length >= 4)
                .OrderByDescending(e => e.Folder.Length),
        ];
    }

    public int Count => _folders.Count;

    /// <summary>The games that run among <paramref name="processes"/>, each once.</summary>
    public IReadOnlyList<DetectedGame> Match(IEnumerable<RunningProcess> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);
        var found = new List<DetectedGame>();
        foreach (var process in processes)
        {
            var path = process.Path is null ? null : Normalize(process.Path);
            var command = process.CommandLine is null ? null : Normalize(process.CommandLine);
            foreach (var (folder, game) in _folders)
            {
                if ((path is not null && path.StartsWith(folder, StringComparison.Ordinal))
                    || (command is not null && command.Contains(folder, StringComparison.Ordinal)))
                {
                    if (!found.Contains(game))
                    {
                        found.Add(game);
                    }

                    break;
                }
            }
        }

        return found;
    }

    private static string Normalize(string path) => path.Replace('\\', '/').ToLowerInvariant();
}
