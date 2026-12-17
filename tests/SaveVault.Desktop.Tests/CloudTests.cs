using Avalonia.Headless.XUnit;

using SaveVault.Desktop.ViewModels;
using SaveVault.Infrastructure.Settings;

namespace SaveVault.Desktop.Tests;

public sealed class CloudTests
{
    private const string Passphrase = "moss marrow lantern";

    [AvaloniaFact]
    public async Task Setting_up_a_folder_cloud_shows_the_recovery_key_once_and_syncs()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var cloud = Path.Combine(box.Root, "nas", "SaveVault");
        string? recovery = null;
        box.Dialogs.CloudSetup = async setup =>
        {
            Assert.Equal(CloudStep.Where, setup.Step);
            Assert.False(setup.NextCommand.CanExecute(null));
            setup.Folder = cloud;
            await setup.NextCommand.ExecuteAsync(null);
            Assert.Equal(CloudStep.Secret, setup.Step);
            Assert.False(setup.Existing);

            setup.Passphrase = "short";
            Assert.NotNull(setup.PassphraseHint);
            setup.Passphrase = Passphrase;
            setup.Confirm = Passphrase + "x";
            Assert.False(setup.ContinueCommand.CanExecute(null));
            setup.Confirm = Passphrase;
            await setup.ContinueCommand.ExecuteAsync(null);

            Assert.Equal(CloudStep.Recovery, setup.Step);
            recovery = setup.RecoveryKey;
            Assert.Equal(64, recovery.Length);
            Assert.False(setup.FinishCommand.CanExecute(null));
            setup.SavedRecovery = true;
            await setup.FinishCommand.ExecuteAsync(null);

            Assert.Equal(CloudStep.Done, setup.Step);
            Assert.Contains("9 snapshots in sync", setup.Summary, StringComparison.Ordinal);
            setup.CloseCommand.Execute(null);
            Assert.Empty(setup.RecoveryKey);
        };
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        var settings = model.Settings;
        Assert.True(settings.CloudOff);

        await settings.SetUpCloudCommand.ExecuteAsync(null);

        Assert.NotNull(recovery);
        Assert.True(settings.CloudOn);
        Assert.Contains("end-to-end encrypted", settings.CloudText, StringComparison.Ordinal);
        Assert.StartsWith("Synced just now", Assert.Single(settings.CloudPlaces).Text, StringComparison.Ordinal);
        Assert.NotNull(new SettingsFile(box.Paths.Settings).Load().Cloud);
        Assert.True(File.Exists(Path.Combine(cloud, "keys.json")));
        model.Library!.Reveal(Application.Saves.GameKey.Of("Hollow Lantern"));
        await Ui.Until(() => model.Library.Selected?.HasSnapshots == true);
        Assert.Equal("Cloud Destinations", model.Library.Selected!.CloudTitle);
        Assert.True(model.Library.Selected.CloudSynced);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Another_computer_unlocks_the_cloud_and_gets_every_snapshot()
    {
        using var first = new Sandbox();
        await Demo.FillAsync(first);
        var cloud = Path.Combine(first.Root, "nas", "SaveVault");
        await first.Cloud.CreateAsync(Infrastructure.Cloud.CloudKind.Folder, cloud, Passphrase, CancellationToken.None);
        await first.Cloud.SyncAsync(null, CancellationToken.None);

        using var second = new Sandbox();
        second.FinishFirstRun();
        second.Dialogs.CloudSetup = async setup =>
        {
            setup.Folder = cloud;
            await setup.NextCommand.ExecuteAsync(null);
            Assert.True(setup.Existing);
            setup.Passphrase = "not the passphrase";
            await setup.ContinueCommand.ExecuteAsync(null);
            Assert.Equal(CloudStep.Secret, setup.Step);
            Assert.Contains("does not unlock", setup.Error, StringComparison.Ordinal);

            setup.Passphrase = Passphrase;
            await setup.ContinueCommand.ExecuteAsync(null);
            Assert.Equal(CloudStep.Done, setup.Step);
            Assert.StartsWith("9 snapshots in sync", setup.Summary, StringComparison.Ordinal);
            setup.CloseCommand.Execute(null);
        };
        var (window, model) = Demo.Open(second);
        await Ui.Until(() => model.Library!.HasScanned);

        await model.Settings.SetUpCloudCommand.ExecuteAsync(null);

        var store = second.OpenStore(second.Paths.DefaultVault);
        Assert.Equal(3, (await store.SummaryAsync(CancellationToken.None)).Games);
        window.Close();
    }
}
