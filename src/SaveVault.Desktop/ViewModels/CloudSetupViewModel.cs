using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Desktop.Services;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Storage;
using SaveVault.Storage.Crypto;
using SaveVault.Storage.Sync;

namespace SaveVault.Desktop.ViewModels;

public enum CloudStep
{
    Where,
    Secret,
    Recovery,
    Syncing,
    Done,
}

/// <summary>
/// Setting up the cloud copy: where it goes, the passphrase (or unlocking one that is there), the recovery key shown
/// once, and the first sync.
/// </summary>
public sealed partial class CloudSetupViewModel(ICloud cloud) : ObservableObject
{
    /// <summary>The wizard is finished or cancelled; the dialog closes.</summary>
    public event Action? Closed;

    public ObservableCollection<string> Remotes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWhere), nameof(IsSecret), nameof(IsRecovery), nameof(IsSyncing), nameof(IsDone),
        nameof(StepText))]
    public partial CloudStep Step { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseRclone))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial bool UseFolder { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial string Folder { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial string? Remote { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial string RemoteFolder { get; set; } = "SaveVault";

    /// <summary>The place already holds a SaveVault cloud vault: unlock it rather than create one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew), nameof(SecretTitle))]
    public partial bool Existing { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand))]
    [NotifyPropertyChangedFor(nameof(PassphraseHint))]
    public partial string Passphrase { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand))]
    [NotifyPropertyChangedFor(nameof(PassphraseHint))]
    public partial string Confirm { get; set; } = "";

    [ObservableProperty]
    public partial string RecoveryKey { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FinishCommand))]
    public partial bool SavedRecovery { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(ContinueCommand), nameof(FinishCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string Progress { get; set; } = "";

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    public bool UseRclone
    {
        get => !UseFolder;
        set => UseFolder = !value;
    }

    public bool IsWhere => Step == CloudStep.Where;

    public bool IsSecret => Step == CloudStep.Secret;

    public bool IsRecovery => Step == CloudStep.Recovery;

    public bool IsSyncing => Step == CloudStep.Syncing;

    public bool IsDone => Step == CloudStep.Done;

    public bool IsNew => !Existing;

    /// <summary>Adding another place to a cloud copy that exists: only where, then a first sync with it.</summary>
    public bool AddingPlace { get; init; }

    public bool IsFirstPlace => !AddingPlace;

    public string StepText => AddingPlace
        ? Step == CloudStep.Where ? "Another place · the same encrypted copy, the same passphrase" : ""
        : Step switch
        {
            CloudStep.Where => "Step 1 of 3 · Where",
            CloudStep.Secret => "Step 2 of 3 · Key",
            CloudStep.Recovery => "Step 3 of 3 · Recovery key",
            _ => "",
        };

    public string SecretTitle => Existing
        ? "A SaveVault cloud copy is already there. Unlock it with its passphrase or recovery key."
        : "Choose a passphrase. It encrypts everything before it leaves this computer; nobody else, SaveVault included, can read your saves.";

    public string? PassphraseHint => Existing || Passphrase.Length == 0
        ? null
        : Passphrase.Length < CloudKeys.MinimumPassphrase
            ? $"At least {CloudKeys.MinimumPassphrase} characters. A few unrelated words are strong and easy to type."
            : Confirm.Length > 0 && Confirm != Passphrase ? "The two passphrases differ." : null;

    public CloudKind Kind => UseFolder ? CloudKind.Folder : CloudKind.Rclone;

    public string Location => UseFolder
        ? Folder.Trim()
        : $"{Remote}{RemoteFolder.Trim().Trim('/')}";

    /// <summary>Lists the rclone remotes (rclone is downloaded first if needed).</summary>
    [RelayCommand]
    public async Task LoadRemotesAsync()
    {
        await Busy(async () =>
        {
            Progress = $"Getting rclone {RcloneTool.Version} ready…";
            var remotes = await cloud.ListRemotesAsync(CancellationToken.None);
            Remotes.Clear();
            foreach (var remote in remotes)
            {
                Remotes.Add(remote);
            }

            Remote ??= Remotes.FirstOrDefault();
            Progress = Remotes.Count == 0
                ? "No rclone remotes yet. Add one with `rclone config` (Google Drive, OneDrive, Dropbox, S3, WebDAV…), then refresh."
                : "";
        });
    }

    [RelayCommand(CanExecute = nameof(CanNext))]
    public async Task NextAsync()
    {
        await Busy(async () =>
        {
            if (AddingPlace)
            {
                var place = await cloud.AddAsync(Kind, Location, CancellationToken.None);
                await SyncAsync(place);
                return;
            }

            Existing = await cloud.HasVaultAsync(Kind, Location, CancellationToken.None);
            Step = CloudStep.Secret;
        });
    }

    private bool CanNext() => !IsBusy && (UseFolder ? Folder.Trim().Length > 0 : Remote is not null && RemoteFolder.Trim().Length > 0);

    [RelayCommand(CanExecute = nameof(CanContinue))]
    public async Task ContinueAsync()
    {
        await Busy(async () =>
        {
            if (Existing)
            {
                await cloud.ConnectAsync(Kind, Location, Passphrase, CancellationToken.None);
                Passphrase = "";
                await SyncAsync();
            }
            else
            {
                RecoveryKey = await cloud.CreateAsync(Kind, Location, Passphrase, CancellationToken.None);
                Passphrase = Confirm = "";
                Step = CloudStep.Recovery;
            }
        });
    }

    private bool CanContinue() => !IsBusy && (Existing
        ? Passphrase.Length > 0
        : Passphrase.Length >= CloudKeys.MinimumPassphrase && Passphrase == Confirm);

    [RelayCommand(CanExecute = nameof(CanFinish))]
    public Task FinishAsync() => Busy(() => SyncAsync());

    private bool CanFinish() => !IsBusy && SavedRecovery;

    [RelayCommand]
    public void Back()
    {
        Error = null;
        Step = CloudStep.Where;
    }

    [RelayCommand]
    public void Close()
    {
        RecoveryKey = "";
        Closed?.Invoke();
    }

    private async Task SyncAsync(CloudTarget? only = null)
    {
        Step = CloudStep.Syncing;
        var progress = new Progress<SyncProgress>(p => Progress = p.Phase switch
        {
            SyncPhase.Listing => "Looking at what is in the cloud…",
            SyncPhase.Downloading => $"Downloading {p.Done + 1} of {p.Total}…",
            SyncPhase.Uploading => $"Encrypting and uploading {p.Done + 1} of {p.Total}…",
            SyncPhase.Deleting => "Removing what was pruned…",
            _ => "Done.",
        });
        try
        {
            var result = only is null
                ? await cloud.SyncAsync(progress, CancellationToken.None)
                : await cloud.SyncAsync(only, progress, CancellationToken.None);
            Summary = $"{Format.Plural(result.Snapshots, "snapshot")} in sync with {(UseFolder ? Format.Home(Location) : Location)}: "
                      + $"{Format.Size(result.BytesUp)} uploaded, {Format.Size(result.BytesDown)} downloaded.";
            Step = CloudStep.Done;
        }
        catch (Exception ex) when (ex is VaultException or IOException or HttpRequestException)
        {
            Summary = $"{(AddingPlace ? "The place is added" : "The cloud is set up")}, but the first sync failed: {ex.Message} It is tried again after the next backup.";
            Step = CloudStep.Done;
        }
    }

    private async Task Busy(Func<Task> action)
    {
        IsBusy = true;
        Error = null;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is VaultException or IOException or HttpRequestException or InvalidDataException
                                       or ArgumentException or UnauthorizedAccessException)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
