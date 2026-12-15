using System.Globalization;

namespace SaveVault.Desktop.Services;

/// <summary>Numbers and times as the UI shows them (English, invariant digits).</summary>
public static class Format
{
    /// <summary>A path with the home folder shown as "~": shorter, and no user name on screen or in screenshots.</summary>
    public static string Home(string path, string? home = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length == 0)
        {
            return path;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var form in new[] { home, home.Replace('\\', '/') })
        {
            if (path.StartsWith(form, comparison)
                && (path.Length == form.Length || path[form.Length] is '/' or '\\'))
            {
                return "~" + path[form.Length..];
            }
        }

        return path;
    }

    /// <summary>A share as "81%".</summary>
    public static string Percent(double share) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(share * 100):0}%");

    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (Math.Abs(value) >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes} B")
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {units[unit]}");
    }

    /// <summary>"just now", "5 minutes ago", "yesterday", "3 days ago", then the date.</summary>
    public static string Relative(DateTimeOffset time, DateTimeOffset now)
    {
        var age = now - time;
        if (age < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        if (age < TimeSpan.FromHours(1))
        {
            return Plural((int)age.TotalMinutes, "minute") + " ago";
        }

        if (age < TimeSpan.FromDays(1))
        {
            return Plural((int)age.TotalHours, "hour") + " ago";
        }

        if (age < TimeSpan.FromDays(2))
        {
            return "yesterday";
        }

        return age < TimeSpan.FromDays(30)
            ? Plural((int)age.TotalDays, "day") + " ago"
            : Date(time);
    }

    public static string Date(DateTimeOffset time) =>
        time.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    public static string Plural(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? "" : "s")}");
}
