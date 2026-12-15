using Avalonia.Controls;

using FluentAvalonia.UI.Controls;

using SaveVault.Desktop.ViewModels;
using SaveVault.Desktop.Views;

namespace SaveVault.Desktop.Services;

/// <summary>Questions to the user. A port so the view models are tested without windows.</summary>
public interface IDialogs
{
    /// <summary>Shows what a restore will change and that a safety snapshot is taken; true when confirmed.</summary>
    Task<bool> ConfirmRestoreAsync(RestorePreview preview);

    /// <summary>Asks before something that changes the vault; true when confirmed.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirm);

    /// <summary>Shows the cloud setup until it is finished or cancelled.</summary>
    Task ShowCloudSetupAsync(CloudSetupViewModel model);
}

/// <summary>Fluent content dialogs over the main window. The safe answer (Cancel) is the default button.</summary>
public sealed class ContentDialogs : IDialogs
{
    public async Task<bool> ConfirmRestoreAsync(RestorePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var dialog = new FAContentDialog
        {
            Title = $"Restore {preview.Game}?",
            Content = new RestoreDialog { DataContext = preview },
            PrimaryButtonText = "Restore",
            CloseButtonText = "Cancel",
            DefaultButton = FAContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == FAContentDialogResult.Primary;
    }

    public async Task ShowCloudSetupAsync(CloudSetupViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var dialog = new FAContentDialog { Title = "Cloud sync", Content = new CloudSetupView { DataContext = model } };
        model.Closed += dialog.Hide;
        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            model.Closed -= dialog.Hide;
        }
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirm)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 460 },
            PrimaryButtonText = confirm,
            CloseButtonText = "Cancel",
            DefaultButton = FAContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == FAContentDialogResult.Primary;
    }
}
