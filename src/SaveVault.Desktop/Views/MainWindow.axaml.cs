using Avalonia.Controls;
using Avalonia.Interactivity;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel model)
            {
                model.SearchRequested += () => SearchBox.Focus();
                await model.StartAsync();
            }
        };
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        LibraryButton.Focus();
    }
}
