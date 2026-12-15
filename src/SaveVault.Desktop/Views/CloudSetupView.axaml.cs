using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Views;

public sealed partial class CloudSetupView : UserControl
{
    public CloudSetupView()
    {
        InitializeComponent();
        BrowseButton.Click += BrowseAsync;
        CopyButton.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard && DataContext is CloudSetupViewModel model)
            {
                await clipboard.SetTextAsync(model.RecoveryKey);
            }
        };
    }

    private async void BrowseAsync(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage || DataContext is not CloudSetupViewModel model)
        {
            return;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Where should the encrypted copy go?",
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            model.Folder = Path.Combine(path, "SaveVault");
        }
    }
}
