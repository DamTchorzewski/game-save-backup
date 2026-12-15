using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Views;

public sealed partial class FirstRunView : UserControl
{
    public FirstRunView() => InitializeComponent();

    private async void OnChangeFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not FirstRunViewModel model || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose where SaveVault keeps backups",
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            model.VaultFolder = Path.Combine(path, "SaveVault");
        }
    }
}
