using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Views;

public sealed partial class ArtPickerView : UserControl
{
    public ArtPickerView()
    {
        InitializeComponent();
        FileButton.Click += PickFileAsync;
    }

    private async void PickFileAsync(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage || DataContext is not ArtPickerViewModel model)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an image",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.ico"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            await model.UseFileAsync(path);
        }
    }
}
