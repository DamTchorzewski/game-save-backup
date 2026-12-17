using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Application.Saves;
using SaveVault.Desktop.Services;
using SaveVault.Domain.Games;
using SaveVault.Storage;

namespace SaveVault.Desktop.ViewModels;

/// <summary>The vault as a whole: what it holds, what deduplication saves, integrity checks and cleanup.</summary>
public sealed partial class StorageViewModel(ISaveStore store, IDialogs dialogs) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LogicalText), nameof(StoredText), nameof(SavedText), nameof(SavedDelta), nameof(SavedShare),
        nameof(PackText), nameof(CountsText), nameof(Location), nameof(SnapshotsText))]
    public partial VaultSummary? Summary { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(CleanupCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Result { get; set; }

    [ObservableProperty]
    public partial bool ResultIsProblem { get; set; }

    public string Location => Format.Home(Summary?.Location ?? "");

    public string LogicalText => Format.Size(Summary?.Footprint.Logical ?? 0);

    public string StoredText => Format.Size(Summary?.Footprint.Stored ?? 0);

    public string PackText => Format.Size(Summary?.PackBytes ?? 0);

    public double SavedShare => Summary?.Footprint.Saved ?? 0;

    public string SavedText => Format.Percent(SavedShare);

    /// <summary>"−89% Storage Saved", as the concept writes it.</summary>
    public string SavedDelta => $"−{SavedText} Storage Saved";

    public string SnapshotsText => (Summary?.Snapshots ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string CountsText => Summary is null
        ? ""
        : $"{Format.Plural(Summary.Games, "game")} with a history in the vault";

    [RelayCommand]
    public async Task LoadAsync() => Summary = await store.SummaryAsync(CancellationToken.None);

    /// <summary>Checks the vault; with "full" every stored byte is read back and hashed.</summary>
    [RelayCommand(CanExecute = nameof(CanWork))]
    public async Task CheckAsync(bool full)
    {
        await Work(async () =>
        {
            var report = await store.CheckAsync(full, CancellationToken.None);
            ResultIsProblem = !report.Healthy;
            return report.Healthy
                ? $"Healthy: {Format.Plural(report.Snapshots, "snapshot")} and {Format.Plural(report.Chunks, "chunk")} verified"
                  + (full ? ", every byte read back." : ".")
                : $"{Format.Plural(report.Errors.Count, "problem")} found: {string.Join("; ", report.Errors.Take(3))}";
        });
    }

    [RelayCommand(CanExecute = nameof(CanWork))]
    public async Task CleanupAsync()
    {
        if (!await dialogs.ConfirmAsync("Clean up the vault?",
                "Data that no snapshot uses any more is removed. Your snapshots stay as they are.", "Clean up"))
        {
            return;
        }

        await Work(async () =>
        {
            var result = await store.CleanupAsync(CancellationToken.None);
            ResultIsProblem = false;
            return result.BytesFreed == 0
                ? "Nothing to clean up."
                : $"Freed {Format.Size(result.BytesFreed)}.";
        });
    }

    private bool CanWork() => !IsBusy && Summary is { Exists: true };

    partial void OnSummaryChanged(VaultSummary? value)
    {
        CheckCommand.NotifyCanExecuteChanged();
        CleanupCommand.NotifyCanExecuteChanged();
    }

    private async Task Work(Func<Task<string>> action)
    {
        IsBusy = true;
        try
        {
            Result = await action();
            await LoadAsync();
        }
        catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException)
        {
            Result = ex.Message;
            ResultIsProblem = true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
