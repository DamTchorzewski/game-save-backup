using Avalonia.Headless.XUnit;

using SaveVault.Desktop.ViewModels;
using SaveVault.Infrastructure.Settings;
using SaveVault.Infrastructure.Watcher;

namespace SaveVault.Desktop.Tests;

public sealed class GuardTests
{
    [AvaloniaFact]
    public async Task The_guard_page_lists_the_damaged_save_and_marking_it_good_clears_it()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);

        await model.ShowGuardCommand.ExecuteAsync(null);
        var guard = model.Guard!;
        Assert.True(model.IsGuard);
        Assert.Equal(1, guard.Flagged);
        var row = Assert.Single(guard.Events);
        Assert.Equal("Moss and Marrow", row.Title);
        Assert.Contains(row.Findings, f => f.StartsWith("world.sav is filled with zero bytes", StringComparison.Ordinal));

        guard.OpenCommand.Execute(row);
        Assert.True(model.IsLibrary);
        await Ui.Until(() => model.Library!.Selected?.Title == "Moss and Marrow" && model.Library.Selected.SnapshotCount == 2);
        var game = model.Library!.Selected!;
        Assert.True(game.Snapshots[0].IsSuspicious);
        Assert.Equal("Suspicious", game.Snapshots[0].Badge);
        Assert.Equal("1 snapshot flagged", game.GuardTitle);

        await model.ShowGuardCommand.ExecuteAsync(null);
        await guard.AcceptCommand.ExecuteAsync(guard.Events[0]);
        Assert.Equal(0, guard.Flagged);
        Assert.True(guard.Events[0].IsAccepted);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Restoring_a_flagged_snapshot_warns_in_the_dialog()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        model.Library!.Reveal(Application.Saves.GameKey.Of("Moss and Marrow"));
        await Ui.Until(() => model.Library.Selected?.SnapshotCount == 2);

        box.Dialogs.Answer = false;
        await model.Library.Selected!.RestoreSnapshotCommand.ExecuteAsync(model.Library.Selected.Snapshots[0]);

        var preview = Assert.Single(box.Dialogs.Restores);
        Assert.True(preview.IsSuspicious);
        Assert.Contains("filled with zero bytes", preview.GuardWarning, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_save_the_watcher_flags_raises_an_alert_and_refreshes_the_library()
    {
        using var box = new Sandbox();
        box.Watcher.IsRunning = true;
        box.Watcher.Status = new WatcherStatus { Activity = [Activity(ActivityKind.BackedUp, -60)] };
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        var alerts = new List<string>();
        model.Alert += (title, _) => alerts.Add(title);
        await model.TickAsync();
        Assert.True(model.WatcherOn);
        Assert.Equal("Watcher on", model.WatcherPill);
        Assert.Empty(alerts); // what happened before the app opened is not announced

        box.Watcher.Status = new WatcherStatus
        {
            Activity = [Activity(ActivityKind.Suspicious, 0), Activity(ActivityKind.BackedUp, -60)],
        };
        await model.TickAsync();

        Assert.Equal(["Tidebreaker: the save looks damaged"], alerts);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Automatic_backup_and_guard_settings_are_saved_for_the_watcher()
    {
        using var box = new Sandbox();
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        var settings = model.Settings;

        settings.Schedule = settings.ScheduleChoices.Single(c => c.Value == 12);
        settings.WhilePlaying = settings.WhilePlayingChoices.Single(c => c.Value == 30);
        settings.BackupAfterExit = false;
        settings.GuardSizeDrop = settings.SizeDropChoices.Single(c => c.Value == 70);

        var saved = new SettingsFile(box.Paths.Settings).Load();
        Assert.Equal((12, 30, false, 70), (saved.ScheduleHours, saved.BackupWhilePlayingMinutes, saved.BackupAfterExit,
            saved.GuardSizeDropPercent));
        Assert.Equal(TimeSpan.FromHours(12), saved.ToWatcherOptions().Schedule);
        Assert.Equal(0.7, saved.ToGuardOptions().SizeDropShare, 3);

        settings.StartWatcherCommand.Execute(null);
        Assert.True(box.Watcher.IsRunning);
        window.Close();
    }

    private static WatcherActivity Activity(ActivityKind kind, int minutes) =>
        new(Sandbox.Now.AddMinutes(minutes), kind, "Tidebreaker", "Kept but flagged.", "abc");
}
