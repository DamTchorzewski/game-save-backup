using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

using SaveVault.Application.Watcher;
using SaveVault.Domain.Games;

namespace SaveVault.Application.Tests;

public sealed class WatcherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 18, 0, 0, TimeSpan.Zero);

    private static DetectedGame Game(string title, string installDir, bool saves = true) => new(title,
        new InstalledGame(title, Store.Steam, "Steam", null, installDir),
        saves ? [new SaveLocation("/saves/" + title, SaveKind.Save, true)] : []);

    private static readonly DetectedGame Lantern = Game("Hollow Lantern", "C:/Games/Steam/steamapps/common/Hollow Lantern");
    private static readonly DetectedGame Deck = Game("Starfall Tactics", "/home/deck/.local/share/Steam/steamapps/common/Starfall");
    private static readonly DetectedGame Sequel = Game("Starfall Tactics II", "/home/deck/.local/share/Steam/steamapps/common/Starfall II");

    // ---- matching ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_windows_process_runs_the_game_whose_folder_holds_its_executable()
    {
        var matcher = new GameMatcher([Lantern, Deck]);
        var running = matcher.Match([
            new RunningProcess(1, "explorer", @"C:\Windows\explorer.exe", null),
            new RunningProcess(2, "Lantern", @"c:\games\steam\steamapps\common\hollow lantern\bin\Lantern.exe", null),
        ]);
        Assert.Equal([Lantern], running);
    }

    [Fact]
    public void A_proton_game_is_found_by_its_command_line()
    {
        var matcher = new GameMatcher([Lantern, Deck, Sequel]);
        var running = matcher.Match([
            new RunningProcess(7, "wine64-preloader", "/home/deck/.local/share/Steam/steamapps/common/Proton 9.0/files/bin/wine64-preloader",
                @"Z:\home\deck\.local\share\Steam\steamapps\common\Starfall II\Starfall2.exe -dx12"),
        ]);
        Assert.Equal([Sequel], running);
    }

    [Fact]
    public void Games_without_saves_or_install_folder_and_very_short_folders_are_not_watched()
    {
        var matcher = new GameMatcher([Game("No Saves", "C:/Games/NoSaves", saves: false), Game("Root", "C:/"),
            new DetectedGame("Uninstalled", null, [new SaveLocation("/s", SaveKind.Save, true)])]);
        Assert.Equal(0, matcher.Count);
    }

    [Fact]
    public void A_game_with_many_processes_is_running_once()
    {
        var matcher = new GameMatcher([Lantern]);
        var exe = @"C:\Games\Steam\steamapps\common\Hollow Lantern\Lantern.exe";
        Assert.Single(matcher.Match([new RunningProcess(1, "a", exe, null), new RunningProcess(2, "b", exe, null)]));
    }

    // ---- sessions and backups ------------------------------------------------------------------------------------

    private static PlayTracker Tracker(WatcherOptions? options = null) =>
        new([Lantern, Deck], options ?? WatcherOptions.Default, null, T0);

    [Fact]
    public void A_closed_game_is_backed_up_once_after_the_settle_delay()
    {
        var tracker = Tracker();
        Assert.IsType<GameStarted>(Assert.Single(tracker.Update([Lantern], T0)));
        Assert.Empty(tracker.Update([Lantern], T0.AddMinutes(30)));

        var stopped = Assert.IsType<GameStopped>(Assert.Single(tracker.Update([], T0.AddMinutes(45))));
        Assert.Equal(TimeSpan.FromMinutes(45), stopped.PlayedFor);
        Assert.Empty(tracker.Update([], T0.AddMinutes(45).AddSeconds(10)));

        var due = Assert.IsType<BackupDue>(Assert.Single(tracker.Update([], T0.AddMinutes(45).AddSeconds(20))));
        Assert.Equal((Lantern, BackupTrigger.AfterExit), (due.Game, due.Trigger));
        Assert.Empty(tracker.Update([], T0.AddMinutes(50)));
    }

    [Fact]
    public void A_game_started_again_before_the_backup_is_backed_up_after_its_next_exit()
    {
        var tracker = Tracker();
        tracker.Update([Lantern], T0);
        tracker.Update([], T0.AddMinutes(1));
        Assert.IsType<GameStarted>(Assert.Single(tracker.Update([Lantern], T0.AddMinutes(1).AddSeconds(5))));
        Assert.Empty(tracker.Update([Lantern], T0.AddMinutes(2)));
        tracker.Update([], T0.AddMinutes(3));
        Assert.Contains(tracker.Update([], T0.AddMinutes(4)), e => e is BackupDue { Trigger: BackupTrigger.AfterExit });
    }

    [Fact]
    public void Nothing_is_backed_up_during_play_unless_asked()
    {
        var quiet = Tracker();
        quiet.Update([Lantern], T0);
        Assert.Empty(quiet.Update([Lantern], T0.AddHours(5)));

        var periodic = Tracker(new WatcherOptions { WhilePlaying = TimeSpan.FromMinutes(30) });
        periodic.Update([Lantern], T0);
        Assert.Empty(periodic.Update([Lantern], T0.AddMinutes(29)));
        Assert.Contains(periodic.Update([Lantern], T0.AddMinutes(30)), e => e is BackupDue { Trigger: BackupTrigger.WhilePlaying });
        Assert.Empty(periodic.Update([Lantern], T0.AddMinutes(40)));
    }

    [Fact]
    public void The_schedule_backs_up_every_game_that_is_not_running()
    {
        var tracker = Tracker(new WatcherOptions { Schedule = TimeSpan.FromHours(6) });
        tracker.Update([Lantern], T0);
        Assert.Empty(tracker.Update([Lantern], T0.AddHours(5)));

        var due = tracker.Update([Lantern], T0.AddHours(6)).OfType<BackupDue>().ToList();
        Assert.Equal([Deck], due.Select(d => d.Game));
        Assert.Equal(T0.AddHours(6), tracker.LastScheduled);
    }

    [Fact]
    public void After_exit_backups_can_be_switched_off()
    {
        var tracker = Tracker(new WatcherOptions { AfterExit = false });
        tracker.Update([Lantern], T0);
        tracker.Update([], T0.AddMinutes(1));
        Assert.Empty(tracker.Update([], T0.AddHours(1)));
    }

    /// <summary>Any sequence of polls: every after-exit backup follows a stop of that game, and at most one per stop.</summary>
    [Property(MaxTest = 300)]
    public bool After_exit_backups_never_outnumber_stops(bool[] lanternRunning, bool[] deckRunning)
    {
        var tracker = Tracker();
        var stops = 0;
        var backups = 0;
        var polls = Math.Max(lanternRunning.Length, deckRunning.Length) + 10;
        for (var i = 0; i < polls; i++)
        {
            List<DetectedGame> running = [];
            if (i < lanternRunning.Length && lanternRunning[i])
            {
                running.Add(Lantern);
            }

            if (i < deckRunning.Length && deckRunning[i])
            {
                running.Add(Deck);
            }

            var events = tracker.Update(running, T0.AddSeconds(i * 5));
            stops += events.Count(e => e is GameStopped);
            backups += events.Count(e => e is BackupDue { Trigger: BackupTrigger.AfterExit });
            if (events.OfType<BackupDue>().Any(b => running.Contains(b.Game)))
            {
                return false;
            }
        }

        return backups <= stops;
    }
}
