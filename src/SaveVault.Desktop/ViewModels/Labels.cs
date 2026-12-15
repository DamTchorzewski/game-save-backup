using Avalonia.Data.Converters;

namespace SaveVault.Desktop.ViewModels;

/// <summary>Small value converters the views share.</summary>
public static class Labels
{
    /// <summary>The words of a library filter.</summary>
    public static IValueConverter Filter { get; } = new FuncValueConverter<LibraryFilter, string>(f => f switch
    {
        LibraryFilter.Installed => "Installed",
        LibraryFilter.BackedUp => "Backed up",
        _ => "All",
    });

    /// <summary>Full opacity when true, faded when false.</summary>
    public static IValueConverter Dim { get; } = new FuncValueConverter<bool, double>(on => on ? 1 : 0.35);
}
