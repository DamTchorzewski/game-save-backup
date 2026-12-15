using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Application.Saves;
using SaveVault.Desktop.Services;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Infrastructure.Watcher;
using SaveVault.Storage;

namespace SaveVault.Desktop.ViewModels;

/// <summary>The Corruption Guard: flagged snapshots with what was found, and what the watcher did lately.</summary>
public sealed partial class GuardViewModel(ISaveStore store, IWatcherControl? watcher, TimeProvider time)
    : ObservableObject
{
    /// <summary>Opens a game's page by its key; set by the window.</summary>
    public Action<string>? OpenGame { get; set; }

    public ObservableCollection<GuardEventViewModel> Events { get; } = [];

    public ObservableCollection<ActivityViewModel> Activity { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Headline), nameof(HasFlags), nameof(IsClear))]
    public partial int Flagged { get; set; }

    [ObservableProperty]
    public partial string? Status { get; set; }

    public bool HasFlags => Flagged > 0;

    public bool IsClear => Flagged == 0;

    public bool HasActivity => Activity.Count > 0;

    public string Headline => Flagged == 0
        ? "No damaged saves found"
        : $"{Format.Plural(Flagged, "snapshot")} look{(Flagged == 1 ? "s" : "")} damaged";

    [RelayCommand]
    public async Task LoadAsync()
    {
        var events = await store.GuardEventsAsync(CancellationToken.None);
        Events.Clear();
        foreach (var e in events)
        {
            Events.Add(new GuardEventViewModel(e, time, AcceptCommand, OpenCommand));
        }

        Flagged = events.Count(e => e.Snapshot.Guard == GuardVerdict.Suspicious);
        Activity.Clear();
        watcher?.Refresh();
        foreach (var a in watcher?.Status?.Activity.Take(12) ?? [])
        {
            Activity.Add(new ActivityViewModel(a, time));
        }

        OnPropertyChanged(nameof(HasActivity));
    }

    /// <summary>The user looked at the save and it is fine: it becomes a good point to go back to.</summary>
    [RelayCommand]
    public async Task AcceptAsync(GuardEventViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        try
        {
            await store.AcceptAsync(row.Event.Snapshot.Id, CancellationToken.None);
            Status = $"Marked the snapshot of {row.Title} as good.";
            await LoadAsync();
        }
        catch (VaultException ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    public void Open(GuardEventViewModel? row)
    {
        if (row is not null)
        {
            OpenGame?.Invoke(row.Event.GameKey);
        }
    }
}

/// <summary>A flagged snapshot.</summary>
public sealed class GuardEventViewModel(GuardEvent e, TimeProvider time, System.Windows.Input.ICommand accept,
    System.Windows.Input.ICommand open)
{
    public GuardEvent Event { get; } = e;

    public string Title => Event.Title;

    public string When => $"{Format.Date(Event.Snapshot.Time)} · {Format.Relative(Event.Snapshot.Time, time.GetUtcNow())}";

    public string Details => $"{Format.Plural(Event.Snapshot.Files, "file")} · {Format.Size(Event.Snapshot.Size)} · {Event.Snapshot.ShortId}";

    public bool IsAccepted => Event.Snapshot.Guard == GuardVerdict.Accepted;

    public bool IsSuspicious => !IsAccepted;

    public IReadOnlyList<string> Findings { get; } =
        [.. e.Snapshot.GuardFindings.Select(f => f.File is null ? Capital(f.Message) : $"{ShortName(f.File)} {f.Message}")];

    public System.Windows.Input.ICommand Accept { get; } = accept;

    public System.Windows.Input.ICommand Open { get; } = open;

    private static string ShortName(string key) => key[(key.IndexOf('/', StringComparison.Ordinal) + 1)..];

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>A line of the watcher's activity.</summary>
public sealed class ActivityViewModel(WatcherActivity a, TimeProvider time)
{
    public WatcherActivity Activity { get; } = a;

    public string Title => Activity.Title;

    public string Message => Activity.Message;

    public string Ago => Format.Relative(Activity.Time, time.GetUtcNow());

    public bool IsProblem => Activity.Kind is ActivityKind.Suspicious or ActivityKind.Failed;

    public bool IsBackup => Activity.Kind == ActivityKind.BackedUp;
}
