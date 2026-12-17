using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Desktop.Services;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Storage;

namespace SaveVault.Desktop.ViewModels;

/// <summary>One game: its save locations, its snapshot timeline, backup and restore.</summary>
public sealed partial class GameViewModel : ObservableObject
{
    private readonly ISaveStore _store;
    private readonly IDialogs _dialogs;
    private readonly TimeProvider _time;

    public GameViewModel(DetectedGame game, GameSnapshot? latest, ISaveStore store, IDialogs dialogs,
        TimeProvider time)
    {
        Game = game;
        _store = store;
        _dialogs = dialogs;
        _time = time;
        Latest = latest;
        Locations = [.. game.Locations.Select(l => Format.Home(l.Path) + (l.Kind == SaveKind.Config ? "  (settings)" : ""))];
    }

    public DetectedGame Game { get; }

    public ICloud? Cloud { get; init; }

    // ---- art -----------------------------------------------------------------------------------------------------

    /// <summary>Where the game's art comes from; null: the generated covers only.</summary>
    public IGameArt? Art { get; init; }

    [ObservableProperty]
    public partial Avalonia.Media.Imaging.Bitmap? Cover { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeroImage))]
    public partial Avalonia.Media.Imaging.Bitmap? Hero { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogo))]
    public partial Avalonia.Media.Imaging.Bitmap? Logo { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Avatar))]
    public partial Avalonia.Media.Imaging.Bitmap? Icon { get; set; }

    /// <summary>The hero's background: the wide art, else the cover.</summary>
    public Avalonia.Media.Imaging.Bitmap? HeroImage => Hero ?? Cover;

    /// <summary>The small picture in lists: the cover, else the icon; null shows the generated one.</summary>
    public Avalonia.Media.Imaging.Bitmap? Avatar => Cover ?? Icon;

    public bool HasLogo => Logo is not null;

    partial void OnCoverChanged(Avalonia.Media.Imaging.Bitmap? value)
    {
        OnPropertyChanged(nameof(Avatar));
        OnPropertyChanged(nameof(HeroImage));
    }

    /// <summary>Loads (or reloads) the game's art; a failure leaves the generated cover.</summary>
    public async Task LoadArtAsync()
    {
        if (Art is null)
        {
            return;
        }

        try
        {
            var art = await Art.GetAsync(Game, CancellationToken.None);
            Cover = Load(art.Cover);
            Hero = Load(art.Hero);
            Logo = Load(art.Logo);
            Icon = Load(art.Icon);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or HttpRequestException)
        {
            // No art is not an error: the generated cover stays.
        }
    }

    private static Avalonia.Media.Imaging.Bitmap? Load(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        // Read into memory so the cache file is not held open.
        using var stream = new MemoryStream(File.ReadAllBytes(path));
        return new Avalonia.Media.Imaging.Bitmap(stream);
    }

    /// <summary>"Change art": pick a cover, hero or logo from SteamGridDB or a file, or go back to the automatic one.</summary>
    [RelayCommand]
    public async Task ChangeArtAsync()
    {
        if (Art is null)
        {
            return;
        }

        var picker = new ArtPickerViewModel(Game, Art);
        await _dialogs.ShowArtPickerAsync(picker);
        if (picker.Changed)
        {
            await LoadArtAsync();
        }
    }

    // ---- the cloud card ------------------------------------------------------------------------------------------

    /// <summary>Every snapshot of the game, all profiles, newest first.</summary>
    private IReadOnlyList<GameSnapshot> _all = [];

    /// <summary>Where the game is in every place of the cloud copy, for the cloud card.</summary>
    public ObservableCollection<PlaceRow> Places { get; } = [];

    public bool HasPlaces => Places.Count > 0;

    /// <summary>Every snapshot of the game is in every place.</summary>
    public bool CloudSynced => Places.Count > 0 && Places.All(p => p.State.Cell == SyncCell.Synced);

    public bool CloudFailed => Places.Any(p => p.State.Cell == SyncCell.Failed);

    public string CloudTitle => Places.Count == 0 ? "Cloud Copy"
        : CloudFailed ? "Cloud Sync Failed"
        : "Cloud Destinations";

    public string CloudText => Cloud?.Target is null
        ? "This computer only. Turn on encrypted cloud sync in Settings."
        : CloudFailed ? Places.Select(p => Cloud.StatusOf(p.Target)?.Error).FirstOrDefault(e => e is not null) ?? ""
        : CloudSynced ? Places.Count == 1
            ? $"Encrypted in {Services.Places.Name(Places[0].Target)}, synced {Format.Relative(Cloud.StatusOf(Places[0].Target)!.LastSuccess!.Value, _time.GetUtcNow())}."
            : $"End-to-end encrypted in {Format.Plural(Places.Count, "place")}; every snapshot is in each."
        : Latest is null ? "Synced after the first backup." : "The newest snapshots sync after the next backup or with Sync now.";

    /// <summary>Reads the places and how far each has this game's snapshots.</summary>
    public void RefreshCloud()
    {
        Places.Clear();
        // Before the history is read (a game not opened yet) the newest snapshot stands for the game.
        IReadOnlyList<GameSnapshot> snapshots = _all.Count > 0 ? _all : Latest is null ? [] : [Latest];
        foreach (var target in Cloud?.Targets ?? [])
        {
            Places.Add(new PlaceRow(target, SyncCellState.Of([.. snapshots], Cloud!.StatusOf(target))));
        }

        OnPropertyChanged(nameof(HasPlaces));
        OnPropertyChanged(nameof(CloudSynced));
        OnPropertyChanged(nameof(CloudFailed));
        OnPropertyChanged(nameof(CloudTitle));
        OnPropertyChanged(nameof(CloudText));
    }

    public string Key => GameKey.Of(Game);

    public string Title => Game.Title;

    public string Source => Game.Installation?.Launcher ?? (Game.HasSaves ? "Not installed" : "Custom");

    /// <summary>The first letter, for the placeholder tile.</summary>
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "?";

    public bool HasSaves => Game.HasSaves;

    public IReadOnlyList<string> Locations { get; }

    public ObservableCollection<SnapshotViewModel> Snapshots { get; } = [];

    public ObservableCollection<ChangeViewModel> Changes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastBackup), nameof(LastBackupShort), nameof(SizeText), nameof(FileCountText),
        nameof(IsBackedUp))]
    public partial GameSnapshot? Latest { get; set; }

    public bool IsBackedUp => Latest is not null;

    /// <summary>The game open on the game page: its phone card says "Active Session".</summary>
    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    /// <summary>The newest snapshot is backed up and the guard trusts it: the card's green dot.</summary>
    public bool IsTrusted => Latest is { IsTrusted: true };

    /// <summary>The newest snapshot looks damaged: the card's red dot.</summary>
    public bool IsFlagged => Latest is { IsTrusted: false };

    public string StateText => Latest is null ? "Not backed up yet" : IsFlagged ? "The newest snapshot looks damaged" : "Backed up";

    partial void OnLatestChanged(GameSnapshot? value)
    {
        OnPropertyChanged(nameof(IsTrusted));
        OnPropertyChanged(nameof(IsFlagged));
        OnPropertyChanged(nameof(StateText));
        RefreshCloud();
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(ForkCommand))]
    public partial SnapshotViewModel? SelectedSnapshot { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackupCommand), nameof(RestoreCommand), nameof(ForkCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>The last thing that happened, shown under the actions.</summary>
    [ObservableProperty]
    public partial string? Status { get; set; }

    [ObservableProperty]
    public partial bool StatusIsError { get; set; }

    [ObservableProperty]
    public partial string ChangesSummary { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StoredText), nameof(SavedText), nameof(SavedShare), nameof(LogicalText),
        nameof(SavedDelta), nameof(FootprintText),
        nameof(IsDeduplicated), nameof(SavedPercent))]
    public partial StorageFootprint Footprint { get; set; } = StorageFootprint.Empty;

    /// <summary>"Proton" or "Wine" when the game runs in a prefix; empty otherwise.</summary>
    public string Runtime => Game.Installation?.WinePrefix is null
        ? ""
        : Game.Installation.Launcher == "Steam" || Game.Installation.WinePrefix.EndsWith("/pfx", StringComparison.Ordinal)
            ? "Proton"
            : "Wine";

    public bool HasRuntime => Runtime.Length > 0;

    public int SnapshotCount => Snapshots.Count;

    /// <summary>"6 snapshots", all profiles; "Not backed up" before the first.</summary>
    public string SnapshotCountText => _all.Count == 0 ? "Not backed up" : Format.Plural(_all.Count, "snapshot");

    public bool HasSnapshots => Snapshots.Count > 0;

    // ---- the Corruption Guard card -------------------------------------------------------------------------------

    public int Flagged => Snapshots.Count(s => s.IsSuspicious);

    public bool HasFlags => Flagged > 0;

    /// <summary>The share of the game's snapshots the guard trusts, 0 to 1.</summary>
    public double Integrity => Snapshots.Count == 0 ? 0 : (double)(Snapshots.Count - Flagged) / Snapshots.Count;

    public string IntegrityText => Flagged == 0 ? "Valid" : $"{Format.Percent(Integrity)} trusted";

    /// <summary>The newest snapshot was checked and is trusted.</summary>
    public bool GuardChecked => !HasFlags && Latest?.Guard is GuardVerdict.Good or GuardVerdict.Accepted;

    public string GuardTitle => HasFlags
        ? $"{Format.Plural(Flagged, "snapshot")} flagged"
        : GuardChecked ? "Last snapshot looks good" : "Corruption Guard";

    public string GuardText => HasFlags
        ? "Kept, but never counted as the last good one. Look at it in Corruption Guard."
        : GuardChecked
            ? "Every backup is compared with the last good one before it counts."
            : "Checks start with the next backup.";

    /// <summary>How many snapshots the guard has looked at and how many it flagged, under the honeycomb.</summary>
    public string GuardCountText => $"{Format.Plural(Snapshots.Count, "snapshot")} checked · {Flagged} flagged";

    public bool IsDeduplicated => Snapshots.Count > 1 && Footprint.Stored > 0;

    public string StoredText => Footprint.Logical == 0 ? "—" : Format.Size(Footprint.Stored);

    public string LogicalText => Format.Size(Footprint.Logical);

    public double SavedShare => Footprint.Saved;

    public string SavedText => Footprint.Logical == 0
        ? "nothing stored yet"
        : Format.Percent(Footprint.Saved) + " saved";

    public string SavedPercent => Format.Percent(Footprint.Saved);

    /// <summary>"−89%": what deduplication saves, as the concept writes it.</summary>
    public string SavedDelta => Footprint.Logical == 0 ? "0%" : "−" + Format.Percent(Footprint.Saved);

    /// <summary>"1.6 MB / 13.6 MB": on disk against every version in full.</summary>
    public string FootprintText => Footprint.Logical == 0 ? "—" : $"{StoredText} / {LogicalText}";

    /// <summary>The page title, as in the concept: "Hollow Lantern - Active Session".</summary>
    public string SessionTitle => $"{Title} - Active Session";

    /// <summary>"Steam / Proton": where the game comes from and what runs it.</summary>
    public string SourceText => HasRuntime ? $"{Source} / {Runtime}" : Source;

    public string LastBackupShort => Latest is null ? "Never" : Format.Relative(Latest.Time, _time.GetUtcNow());

    public string FileCountText => Latest is null ? "—" : Latest.Files.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string LastBackup => Latest is null
        ? "Never backed up"
        : "Backed up " + Format.Relative(Latest.Time, _time.GetUtcNow());

    public string SizeText => Latest is null ? "" : Format.Size(Latest.Size);

    [RelayCommand]
    public async Task LoadHistoryAsync()
    {
        var selected = SelectedSnapshot?.Snapshot.Id;
        var all = await _store.ListAsync(Key, CancellationToken.None);
        var profiles = await _store.ProfilesAsync(Key, CancellationToken.None);
        ActiveProfile = profiles.FirstOrDefault(p => p.IsActive)?.Name ?? GameProfile.Default;
        var shown = ShownProfile is { } name && profiles.Any(p => p.Name == name) ? name : null;
        ShownProfile = shown;

        // Everything read from the store comes first: the page never shows a history without its numbers.
        RetentionText = Format.Retention(await _store.RetentionAsync(Key, TargetProfile, CancellationToken.None));
        Footprint = await _store.FootprintAsync(Key, CancellationToken.None);
        Profiles.Clear();
        Profiles.Add(new ProfileChip(null, all.Count, false, shown is null, ShowProfileCommand));
        foreach (var profile in profiles)
        {
            Profiles.Add(new ProfileChip(profile.Name, profile.Snapshots, profile.IsActive, shown == profile.Name,
                ShowProfileCommand));
        }

        HasManyProfiles = profiles.Count > 1;
        var history = shown is null ? all : [.. all.Where(s => s.Profile == shown)];
        var tree = VersionTree.Layout(history, ActiveProfile);
        Lanes = tree.Count == 0 ? 1 : tree.Max(e => e.Depth) + 1;
        var head = tree.FirstOrDefault(e => e.Node == TreeNode.Main)?.Snapshot?.Id;
        var statuses = (Cloud?.Targets ?? []).Select(t => Cloud!.StatusOf(t)).ToList();
        var rows = new Dictionary<string, SnapshotViewModel>(StringComparer.Ordinal);
        Snapshots.Clear();
        for (var i = 0; i < history.Count; i++)
        {
            var snapshot = history[i];
            var row = new SnapshotViewModel(snapshot, _time, isLatest: snapshot.Id == head, isLast: i == history.Count - 1,
                RestoreSnapshotCommand)
            {
                ShowProfile = HasManyProfiles,
                IsOtherProfile = snapshot.Profile != ActiveProfile,
                Fork = ForkSnapshotCommand,
                Number = all.Count - IndexOf(all, snapshot.Id),
                IsSynced = statuses.Count > 0 && statuses.All(s => SyncCellState.Holds(snapshot, s)),
                ForkText = snapshot.ForkProfile is { } from && snapshot.ForkOf is { } of
                    ? $"Forked from {from} · {Format.Date(all.FirstOrDefault(s => s.Id == of)?.Time ?? snapshot.Time)}"
                    : null,
            };
            rows[snapshot.Id] = row;
            Snapshots.Add(row);
        }

        Timeline.Clear();
        foreach (var entry in tree)
        {
            if (entry.Snapshot is { } snapshot)
            {
                var row = rows[snapshot.Id];
                row.Entry = entry;
                Timeline.Add(row);
            }
            else
            {
                Timeline.Add(new ForkHeading(entry, entry.Source is { } source && rows.TryGetValue(source.Id, out var from)
                    ? $"from #{from.Number} · {Format.Date(source.Time)}"
                    : "its first snapshot was forgotten"));
            }
        }

        Latest = all.Count > 0 ? all[0] : null;
        OnPropertyChanged(nameof(CanSwitchToShown));
        OnPropertyChanged(nameof(SwitchText));
        OnPropertyChanged(nameof(TargetProfile));
        OnPropertyChanged(nameof(CanDeleteShown));
        OnPropertyChanged(nameof(SnapshotCount));
        OnPropertyChanged(nameof(HasSnapshots));
        OnPropertyChanged(nameof(Flagged));
        OnPropertyChanged(nameof(HasFlags));
        OnPropertyChanged(nameof(GuardTitle));
        OnPropertyChanged(nameof(GuardText));
        OnPropertyChanged(nameof(GuardChecked));
        OnPropertyChanged(nameof(GuardCountText));
        OnPropertyChanged(nameof(Integrity));
        OnPropertyChanged(nameof(IntegrityText));
        _all = all;
        OnPropertyChanged(nameof(SnapshotCountText));
        RefreshCloud();
        OnPropertyChanged(nameof(IsDeduplicated));
        SelectedSnapshot = Snapshots.FirstOrDefault(s => s.Snapshot.Id == selected) ?? Snapshots.FirstOrDefault();
    }

    private static int IndexOf(IReadOnlyList<GameSnapshot> snapshots, string id)
    {
        for (var i = 0; i < snapshots.Count; i++)
        {
            if (snapshots[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The timeline as a tree: the snapshots of the line on disk, and each fork as a heading with its snapshots
    /// indented under it (<see cref="SnapshotViewModel"/> and <see cref="ForkHeading"/>).
    /// </summary>
    public ObservableCollection<object> Timeline { get; } = [];

    /// <summary>The timeline entry selected; a snapshot selects it, a heading does nothing.</summary>
    public object? SelectedEntry
    {
        get => SelectedSnapshot;
        set
        {
            if (value is SnapshotViewModel row)
            {
                SelectedSnapshot = row;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>How deep the version tree is: 1 for one line, 2 with forks of it, and so on.</summary>
    [ObservableProperty]
    public partial int Lanes { get; set; } = 1;

    // ---- profiles --------------------------------------------------------------------------------------------------

    /// <summary>"Fork…": a new profile that starts at the selected snapshot.</summary>
    [RelayCommand(CanExecute = nameof(CanRestore))]
    public Task ForkAsync() => SelectedSnapshot is null ? Task.CompletedTask : ForkSnapshotAsync(SelectedSnapshot);

    /// <summary>
    /// Starts a new profile at a snapshot of the tree. Nothing on disk changes; switching to the new profile puts its
    /// files back.
    /// </summary>
    [RelayCommand]
    public async Task ForkSnapshotAsync(SnapshotViewModel? row)
    {
        if (row is null || IsBusy)
        {
            return;
        }

        var name = await _dialogs.AskTextAsync("Fork from this snapshot",
            $"A new profile starts with the files of {row.When} ({row.Profile}). The save on disk stays as it is; switch to the new profile when you want to play it.",
            "Alternate route", "Fork");
        if (name is null)
        {
            return;
        }

        await Run(async () =>
        {
            var fork = await _store.ForkProfileAsync(Key, row.Snapshot.Id, name, CancellationToken.None);
            ShownProfile = null;
            await LoadHistoryAsync();
            return $"Started {fork.Profile} from the snapshot of {row.When}. Switch to it to play from there.";
        });
    }

    public ObservableCollection<ProfileChip> Profiles { get; } = [];

    /// <summary>The profile the save on disk belongs to; backups go to it.</summary>
    [ObservableProperty]
    public partial string ActiveProfile { get; set; } = GameProfile.Default;

    /// <summary>The timeline shows this profile only; null: every profile.</summary>
    [ObservableProperty]
    public partial string? ShownProfile { get; set; }

    [ObservableProperty]
    public partial bool HasManyProfiles { get; set; }

    public bool CanSwitchToShown => ShownProfile is not null && ShownProfile != ActiveProfile;

    public string SwitchText => $"Switch to {ShownProfile}";

    /// <summary>The profile that Rename and Keep act on: the one shown, else the one on disk.</summary>
    public string TargetProfile => ShownProfile ?? ActiveProfile;

    /// <summary>A shown profile that is not on disk can be deleted.</summary>
    public bool CanDeleteShown => ShownProfile is not null && ShownProfile != ActiveProfile;

    /// <summary>What the target profile keeps: "Keeps every snapshot", "Keeps the newest 20".</summary>
    [ObservableProperty]
    public partial string RetentionText { get; set; } = "";

    [RelayCommand]
    public async Task RenameProfileAsync(string? profile)
    {
        var from = profile ?? TargetProfile;
        var name = await _dialogs.AskTextAsync($"Rename {from}",
            $"Every snapshot of {from} moves to the new name; the cloud copy follows at the next sync.", from, "Rename");
        if (name is null || name.Trim() == from)
        {
            return;
        }

        await Run(async () =>
        {
            await _store.RenameProfileAsync(Key, from, name, CancellationToken.None);
            ShownProfile = ShownProfile is null ? null : name.Trim();
            await LoadHistoryAsync();
            return $"Renamed {from} to {name.Trim()}.";
        });
    }

    [RelayCommand]
    public async Task DeleteProfileAsync(string? profile)
    {
        if ((profile ?? ShownProfile) is not { } target || target == ActiveProfile)
        {
            return;
        }

        if (!await _dialogs.ConfirmAsync($"Delete the profile {target}?",
                $"Every snapshot of {target} is forgotten, here and in the cloud copy at the next sync; Storage → Clean up frees the space. The save on disk ({ActiveProfile}) is not touched. This cannot be undone.",
                "Delete"))
        {
            return;
        }

        await Run(async () =>
        {
            var count = await _store.DeleteProfileAsync(Key, target, CancellationToken.None);
            ShownProfile = null;
            await LoadHistoryAsync();
            return $"Deleted {target} and {Format.Plural(count, "snapshot")}.";
        });
    }

    [RelayCommand]
    public async Task RetentionAsync(string? name)
    {
        var profile = name ?? TargetProfile;
        var answer = await _dialogs.AskTextAsync($"Snapshots {profile} keeps",
            $"{Format.Retention(await _store.RetentionAsync(Key, profile, CancellationToken.None))}. Type how many of the newest to keep (20), how many days (90d), or both (20, 90d). Empty or 0 keeps every snapshot. The newest good snapshot is always kept; Storage → Clean up frees the space.",
            "20, 90d", "Save");
        if (answer is null)
        {
            return;
        }

        if (Format.ParseRetention(answer) is not { } policy)
        {
            Status = $"\"{answer}\" is not a number of snapshots or days.";
            StatusIsError = true;
            return;
        }

        await Run(async () =>
        {
            var forgotten = await _store.SetRetentionAsync(Key, profile, policy, CancellationToken.None);
            await LoadHistoryAsync();
            return $"{profile}: {Format.Retention(policy).ToLowerInvariant()}" +
                   (forgotten > 0 ? $"; {Format.Plural(forgotten, "older snapshot")} forgotten." : ".");
        });
    }

    /// <summary>The timeline's Quick Actions: profiles made, switched, renamed, kept, shown and deleted.</summary>
    public IReadOnlyList<MenuAction> ProfileActions()
    {
        var names = Profiles.Where(p => p.Name is not null).Select(p => p.Name!).ToList();
        List<MenuAction> actions =
        [
            new("New profile from the save on disk…", NewProfileCommand) { IsEnabled = HasSnapshots },
            new("Fork the selected snapshot…", ForkCommand) { IsEnabled = SelectedSnapshot is { CanFork: true } },
        ];
        if (names.Count > 1)
        {
            actions.Add(new MenuAction("Switch to")
            {
                Items = [.. names.Where(n => n != ActiveProfile).Select(n => new MenuAction(n, SwitchProfileCommand, n))],
            });
            actions.Add(new MenuAction("Show")
            {
                Items = [.. Profiles.Select(p => new MenuAction(p.Name is null ? "Every profile" : p.Name, ShowProfileCommand, p)
                {
                    IsChecked = p.IsShown,
                })],
            });
            actions.Add(new MenuAction("Rename") { Items = [.. names.Select(n => new MenuAction($"{n}…", RenameProfileCommand, n))] });
            actions.Add(new MenuAction("Snapshots to keep")
            {
                Items = [.. names.Select(n => new MenuAction($"{n}…", RetentionCommand, n))],
            });
            actions.Add(new MenuAction("Delete")
            {
                Items = [.. names.Where(n => n != ActiveProfile).Select(n => new MenuAction($"{n}…", DeleteProfileCommand, n))],
            });
        }
        else
        {
            actions.Add(new MenuAction($"Rename {ActiveProfile}…", RenameProfileCommand) { IsEnabled = HasSnapshots });
            actions.Add(new MenuAction("Snapshots to keep…", RetentionCommand) { IsEnabled = HasSnapshots });
        }

        return actions;
    }

    /// <summary>A row's Quick Actions.</summary>
    public IReadOnlyList<MenuAction> SnapshotActions(SnapshotViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return
        [
            new("Restore this snapshot…", RestoreSnapshotCommand, row),
            new("Fork from here…", ForkSnapshotCommand, row) { IsEnabled = row.CanFork },
        ];
    }

    [RelayCommand]
    public async Task ShowProfileAsync(ProfileChip? chip)
    {
        ShownProfile = chip?.Name;
        await LoadHistoryAsync();
    }

    [RelayCommand]
    public async Task NewProfileAsync()
    {
        var name = await _dialogs.AskTextAsync("New profile",
            $"The new profile starts as a copy of the save on disk now, and the next backups of {Title} go to it. {ActiveProfile} keeps its own history; switch back at any time.",
            "Before the boss", "Create");
        if (name is null)
        {
            return;
        }

        await Run(async () =>
        {
            var copy = await _store.CreateProfileAsync(Game, name, CancellationToken.None);
            ShownProfile = null;
            await LoadHistoryAsync();
            return $"Created the profile {copy.Profile}; the save on disk belongs to it now.";
        });
    }

    [RelayCommand]
    public async Task SwitchProfileAsync(string? profile)
    {
        if ((profile ?? ShownProfile) is not { } target || target == ActiveProfile)
        {
            return;
        }

        if (!await _dialogs.ConfirmAsync($"Switch {Title} to {target}?",
                $"The save on disk is kept in {ActiveProfile} first, then {target}'s newest good snapshot is put in its place. Close the game before switching.",
                "Switch"))
        {
            return;
        }

        var from = ActiveProfile;
        await Run(async () =>
        {
            await _store.SwitchProfileAsync(Game, target, CancellationToken.None);
            await LoadHistoryAsync();
            return $"Switched to {target}. The save you had is kept in {from}.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanBackup))]
    public async Task BackupAsync()
    {
        await Run(async () =>
        {
            var result = await _store.BackupAsync(Game, SnapshotReason.Manual, CancellationToken.None);
            await LoadHistoryAsync();
            return result.Unchanged
                ? "Nothing changed since the last backup."
                : $"Backed up {Format.Plural(result.Snapshot.Files, "file")}; {Format.Size(result.NewBytesStored)} of new data stored.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    public Task RestoreAsync() => SelectedSnapshot is null ? Task.CompletedTask : RestoreSnapshotAsync(SelectedSnapshot);

    /// <summary>Restores one snapshot of the timeline after the user saw what will change.</summary>
    [RelayCommand]
    public async Task RestoreSnapshotAsync(SnapshotViewModel? row)
    {
        var snapshot = row?.Snapshot;
        if (snapshot is null || IsBusy)
        {
            return;
        }

        // What restoring changes, compared with the newest backup (the closest record of the files on disk).
        IReadOnlyList<FileDifference> changes = [];
        if (Latest is not null && Latest.Id != snapshot.Id)
        {
            changes = await _store.DiffAsync(Latest.Id, snapshot.Id, CancellationToken.None);
        }

        var preview = new RestorePreview(Title, snapshot, Latest, [.. changes.Select(c => new ChangeViewModel(c))]);
        if (!await _dialogs.ConfirmRestoreAsync(preview))
        {
            return;
        }

        await Run(async () =>
        {
            var result = await _store.RestoreAsync(Game, snapshot.Id, CancellationToken.None);
            await LoadHistoryAsync();
            var safety = result.SafetySnapshot is null
                ? ""
                : $" Your previous files are kept in the snapshot of {Format.Date(result.SafetySnapshot.Time)}.";
            return $"Restored {Format.Plural(result.Written, "file")} from {Format.Date(snapshot.Time)}.{safety}";
        });
    }

    private bool CanBackup() => HasSaves && !IsBusy;

    private bool CanRestore() => SelectedSnapshot is not null && !IsBusy;

    partial void OnSelectedSnapshotChanged(SnapshotViewModel? value)
    {
        OnPropertyChanged(nameof(SelectedEntry));
        _ = LoadChangesAsync(value);
    }

    private async Task LoadChangesAsync(SnapshotViewModel? snapshot)
    {
        Changes.Clear();
        ChangesSummary = "";
        if (snapshot is null)
        {
            return;
        }

        var index = Snapshots.IndexOf(snapshot);
        var older = index >= 0 && index + 1 < Snapshots.Count ? Snapshots[index + 1].Snapshot.Id : null;
        try
        {
            var differences = await _store.DiffAsync(older, snapshot.Snapshot.Id, CancellationToken.None);
            if (SelectedSnapshot != snapshot)
            {
                return;
            }

            foreach (var difference in differences)
            {
                Changes.Add(new ChangeViewModel(difference));
            }

            ChangesSummary = differences.Count == 0
                ? "Same files as the snapshot before."
                : older is null
                    ? $"First backup: {Format.Plural(differences.Count, "file")}."
                    : $"{Format.Plural(differences.Count, "change")} since the snapshot before.";
        }
        catch (VaultException ex)
        {
            ChangesSummary = ex.Message;
        }
    }

    /// <summary>Runs an action that changes files: one at a time, errors shown instead of thrown.</summary>
    private async Task Run(Func<Task<string>> action)
    {
        IsBusy = true;
        try
        {
            Status = await action();
            StatusIsError = false;
        }
        catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
            StatusIsError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>A point on the timeline.</summary>
public sealed class SnapshotViewModel(GameSnapshot snapshot, TimeProvider time, bool isLatest = false,
    bool isLast = false, System.Windows.Input.ICommand? restore = null)
{
    public GameSnapshot Snapshot { get; } = snapshot;

    /// <summary>The game has more than one profile: each row names its own.</summary>
    public bool ShowProfile { get; init; }

    /// <summary>Not the profile on disk now: restoring it switches profiles.</summary>
    public bool IsOtherProfile { get; init; }

    public string Profile => Snapshot.Profile;

    public string When => Format.Date(Snapshot.Time);

    public string Ago => Format.Relative(Snapshot.Time, time.GetUtcNow());

    public string SizeText => Format.Size(Snapshot.Size);

    public string FilesText => Format.Plural(Snapshot.Files, "file");

    public string ShortId => Snapshot.ShortId;

    public string Details => $"{FilesText} · {SizeText} · {ShortId}";

    /// <summary>The newest snapshot: the highlighted node.</summary>
    public bool IsLatest { get; } = isLatest;

    /// <summary>The oldest snapshot: the line of the graph ends at its node.</summary>
    public bool IsLast { get; } = isLast;

    public bool IsSafety => Snapshot.Reason == SnapshotReason.Safety;

    public bool IsAutomatic => Snapshot.Reason == SnapshotReason.Automatic;

    public string Label => Snapshot.Reason switch
    {
        SnapshotReason.Safety => "Before restore",
        SnapshotReason.Automatic => "Automatic snapshot",
        _ => "Snapshot",
    };

    public bool IsSuspicious => Snapshot.Guard == GuardVerdict.Suspicious;

    public bool IsAccepted => Snapshot.Guard == GuardVerdict.Accepted;

    public string Badge => IsSuspicious ? "Suspicious" : IsLatest ? "Latest" : IsSafety ? "Safety" : IsAutomatic ? "Auto" : "";

    /// <summary>The latest badge is lime unless the snapshot is flagged.</summary>
    public bool IsLatestBadge => IsLatest && !IsSuspicious;

    public bool HasBadge => Badge.Length > 0;

    public System.Windows.Input.ICommand? Restore { get; } = restore;

    /// <summary>The snapshot's place in the game's history, oldest first: #1, #2…</summary>
    public int Number { get; init; }

    /// <summary>"Snapshot #12", "Auto #11", "Safety #10".</summary>
    public string Title => $"{Kind} #{Number}";

    private string Kind => Snapshot.Reason switch
    {
        SnapshotReason.Automatic => "Auto",
        SnapshotReason.Safety => "Safety",
        _ => "Snapshot",
    };

    /// <summary>
    /// The first tag the user gave, shown after the title: "Snapshot #12 • Before the boss". The tag the app adds for
    /// the reason ("automatic", "safety") is already in the title.
    /// </summary>
    public string? Name => Snapshot.Tags.FirstOrDefault(t => t is not ("automatic" or "safety" or "manual"));

    public bool HasName => Name is not null;

    /// <summary>The title with the tag: "Snapshot #12 • Before the boss".</summary>
    public string Heading => Name is { } name ? $"{Title} • {name}" : Title;

    /// <summary>Every place of the cloud copy holds this snapshot.</summary>
    public bool IsSynced { get; init; }

    /// <summary>The chip of the row: the guard's verdict, the newest of the line on disk, the cloud, or the kind.</summary>
    public string Chip => IsSuspicious ? "Suspicious" : IsLatest ? "Active State" : IsSynced ? "Synced"
        : IsSafety ? "Safety" : "";

    public bool HasChip => Chip.Length > 0;

    public bool IsSyncedChip => !IsSuspicious && !IsLatest && IsSynced;

    /// <summary>Where the snapshot is in the tree; set once the timeline is laid out.</summary>
    public TreeEntry? Entry { get; set; }

    public bool IsMain => Entry is null or { Node: TreeNode.Main };

    public bool IsChild => !IsMain;

    /// <summary>A card of the main line that belongs to another profile than the one on disk names it.</summary>
    public bool ShowProfileChip => ShowProfile && IsOtherProfile;

    /// <summary>Starts a new profile at this snapshot.</summary>
    public System.Windows.Input.ICommand? Fork { get; init; }

    /// <summary>Where this row sits in the version tree.</summary>

    /// <summary>On a forked profile's first snapshot: "Forked from Main · 14 Dec 2026, 21:30".</summary>
    public string? ForkText { get; init; }

    public bool HasForkText => ForkText is not null;

    /// <summary>A flagged snapshot cannot start a fork until it is marked as good.</summary>
    public bool CanFork => !IsSuspicious;
}

/// <summary>What the restore dialog shows before anything is written.</summary>
/// <summary>An entry of a Quick Actions menu: a command, or a submenu of <see cref="Items"/>.</summary>
public sealed record MenuAction(string Header, System.Windows.Input.ICommand? Command = null, object? Parameter = null)
{
    public IReadOnlyList<MenuAction> Items { get; init; } = [];

    public bool IsEnabled { get; init; } = true;

    public bool IsChecked { get; init; }
}

/// <summary>The heading of a fork in the timeline: "Hardcore run (Alternate Fork)", from which snapshot.</summary>
public sealed class ForkHeading(TreeEntry entry, string from)
{
    public TreeEntry Entry { get; } = entry;

    public string Profile => Entry.Branch ?? "";

    public string Title => $"{Profile} (Alternate Fork)";

    /// <summary>"from #4 · 12 Dec 2026, 06:06".</summary>
    public string From { get; } = from;
}

public sealed record RestorePreview(string Game, GameSnapshot Snapshot, GameSnapshot? Latest,
    IReadOnlyList<ChangeViewModel> Changes)
{
    public string When => Format.Date(Snapshot.Time);

    public string Details => $"{Format.Plural(Snapshot.Files, "file")} · {Format.Size(Snapshot.Size)} · {Snapshot.ShortId}";

    public string ChangesTitle => Latest is null || Latest.Id == Snapshot.Id
        ? "This is your newest backup."
        : Changes.Count == 0
            ? "Same files as your newest backup."
            : $"{Format.Plural(Changes.Count, "file")} differ from your newest backup:";

    public IReadOnlyList<ChangeViewModel> ShownChanges => [.. Changes.Take(8)];

    public string MoreChanges => Changes.Count > 8 ? $"and {Changes.Count - 8} more" : "";

    public bool HasMoreChanges => Changes.Count > 8;

    public bool IsSuspicious => Snapshot.Guard == GuardVerdict.Suspicious;

    public string GuardWarning => IsSuspicious
        ? "The Corruption Guard flagged this snapshot: "
          + string.Join("; ", Snapshot.GuardFindings.Take(2).Select(f => (f.File is null ? "" : f.File[(f.File.IndexOf('/', StringComparison.Ordinal) + 1)..] + " ") + f.Message))
          + ". Restore it only if you know it is fine."
        : "";
}

/// <summary>A changed file in the diff panel.</summary>
public sealed class ChangeViewModel(FileDifference difference)
{
    public FileDifference Difference { get; } = difference;

    public string Path => Difference.Path;

    public string Symbol => Difference.Change switch
    {
        ChangeType.Added => "+",
        ChangeType.Removed => "−",
        _ => "~",
    };

    public bool IsAdded => Difference.Change == ChangeType.Added;

    public bool IsRemoved => Difference.Change == ChangeType.Removed;

    public bool IsModified => Difference.Change == ChangeType.Modified;

    /// <summary>The file name, with its folder shown apart in smaller type.</summary>
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    public string Folder => Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : "";

    public string SizeText => Difference.Change switch
    {
        ChangeType.Added => Format.Size(Difference.NewSize),
        ChangeType.Removed => Format.Size(Difference.OldSize),
        _ => $"{Format.Size(Difference.OldSize)} → {Format.Size(Difference.NewSize)}",
    };
}

/// <summary>A profile chip above the timeline; Name null is "All".</summary>
public sealed class ProfileChip(string? name, int snapshots, bool isActive, bool isShown,
    System.Windows.Input.ICommand show)
{
    public string? Name { get; } = name;

    public string Label => Name ?? "All";

    public string Count => snapshots.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The save on disk belongs to this profile.</summary>
    public bool IsActive { get; } = isActive;

    public bool IsShown { get; } = isShown;

    public string Tip => Name is null
        ? "Every profile's snapshots"
        : IsActive ? $"The save on disk is {Name}'s" : $"Show {Name}'s snapshots";

    public System.Windows.Input.ICommand Show { get; } = show;
}

/// <summary>A place of the cloud copy and where one game (or the whole vault) is in it.</summary>
public sealed class PlaceRow(Infrastructure.Cloud.CloudTarget target, SyncCellState state)
{
    public Infrastructure.Cloud.CloudTarget Target { get; } = target;

    public SyncCellState State { get; } = state;

    public string Name => Services.Places.Name(Target);

    public string Kind => Services.Places.Kind(Target);

    /// <summary>A cloud drive through rclone, not a folder or a NAS share.</summary>
    public bool IsRemote => Target.Kind == Infrastructure.Cloud.CloudKind.Rclone;

    public string StateText => State.Text;

    public bool IsSynced => State.Cell == SyncCell.Synced;

    public bool IsFailed => State.Cell == SyncCell.Failed;

    public bool IsWaiting => State.Cell is SyncCell.Waiting or SyncCell.Never;
}
