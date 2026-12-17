using Avalonia.Controls;
using Avalonia.Interactivity;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Views;

/// <summary>A game's history as a version tree: the game page, the version tree page and the phone timeline show it.</summary>
public sealed partial class TimelineCard : UserControl
{
    public TimelineCard() => InitializeComponent();

    private void OnProfileActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control button && DataContext is GameViewModel game)
        {
            Open(button, game.ProfileActions());
        }
    }

    private void OnSnapshotActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SnapshotViewModel row } button && DataContext is GameViewModel game)
        {
            game.SelectedSnapshot = row;
            Open(button, game.SnapshotActions(row));
        }
    }

    /// <summary>Shows a Quick Actions menu under its button.</summary>
    internal static void Open(Control anchor, IReadOnlyList<MenuAction> actions)
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var action in actions)
        {
            flyout.Items.Add(Item(action));
        }

        flyout.ShowAt(anchor);
    }

    private static MenuItem Item(MenuAction action)
    {
        var item = new MenuItem
        {
            Header = action.Header,
            Command = action.Command,
            CommandParameter = action.Parameter,
            IsEnabled = action.IsEnabled && (action.Command is not null || action.Items.Count > 0),
        };
        if (action.IsChecked)
        {
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = true;
        }

        foreach (var child in action.Items)
        {
            item.Items.Add(Item(child));
        }

        return item;
    }
}
