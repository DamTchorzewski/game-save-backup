using System.Runtime.Versioning;
using System.Text;

using Microsoft.Win32;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Saves.Registry;

/// <summary>
/// The registry of this machine for keys without a Wine prefix (Windows only), and the prefix's <c>user.reg</c> or
/// <c>system.reg</c> for keys with one (docs/registry-saves.md).
/// </summary>
public sealed class PlatformRegistryStore : IRegistryStore
{
    private readonly WindowsRegistryStore _windows = new();
    private readonly WineRegistryStore _wine = new();

    public bool Exists(RegistryLocation location) => Pick(location)?.Exists(location) ?? false;

    public byte[]? Export(RegistryLocation location) => Pick(location)?.Export(location);

    public void Import(RegistryLocation location, byte[] data) =>
        (Pick(location) ?? throw new PlatformNotSupportedException(
            $"{location.Key} is in the Windows registry, which this system does not have.")).Import(location, data);

    private IRegistryStore? Pick(RegistryLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (location.WinePrefix is not null)
        {
            return _wine;
        }

        return OperatingSystem.IsWindows() ? _windows : null;
    }

    /// <summary>The hive and the path below it: <c>HKEY_CURRENT_USER/Software/X</c> → (CurrentUser, <c>Software\X</c>).</summary>
    internal static (bool CurrentUser, string SubKey) Split(string key)
    {
        var parts = key.Replace('/', '\\').Trim('\\').Split('\\', 2);
        var currentUser = parts[0].ToUpperInvariant() switch
        {
            "HKEY_CURRENT_USER" or "HKCU" => true,
            "HKEY_LOCAL_MACHINE" or "HKLM" => false,
            _ => throw new InvalidDataException($"{key} is not under HKEY_CURRENT_USER or HKEY_LOCAL_MACHINE."),
        };
        return (currentUser, parts.Length > 1 ? parts[1] : "");
    }
}

/// <summary>This machine's registry, read and written through the Win32 API.</summary>
internal sealed class WindowsRegistryStore : IRegistryStore
{
    public bool Exists(RegistryLocation location)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var key = Open(location, writable: false);
        return key is not null;
    }

    public byte[]? Export(RegistryLocation location)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Open(location, writable: false);
        if (key is null)
        {
            return null;
        }

        var keys = new List<RegistryKeyData>();
        Collect(key, Full(location), keys);
        return RegistryText.Write(keys);
    }

    public void Import(RegistryLocation location, byte[] data)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The Windows registry exists only on Windows.");
        }

        var keys = RegistryText.Read(data);
        var top = Full(location);
        if (keys.Any(k => !IsSameOrBelow(k.Path, top)))
        {
            throw new InvalidDataException($"The registry export holds keys outside {top}; nothing was changed.");
        }

        var (currentUser, subKey) = PlatformRegistryStore.Split(location.Key);
        var hive = currentUser ? Microsoft.Win32.Registry.CurrentUser : Microsoft.Win32.Registry.LocalMachine;
        hive.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
        foreach (var entry in keys)
        {
            var relative = entry.Path.Length == top.Length ? "" : entry.Path[(top.Length + 1)..];
            using var key = hive.CreateSubKey(relative.Length == 0 ? subKey : subKey + "\\" + relative, writable: true);
            foreach (var value in entry.Values)
            {
                Set(key, value);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static RegistryKey? Open(RegistryLocation location, bool writable)
    {
        var (currentUser, subKey) = PlatformRegistryStore.Split(location.Key);
        try
        {
            return (currentUser ? Microsoft.Win32.Registry.CurrentUser : Microsoft.Win32.Registry.LocalMachine)
                .OpenSubKey(subKey, writable);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static string Full(RegistryLocation location)
    {
        var (currentUser, subKey) = PlatformRegistryStore.Split(location.Key);
        return (currentUser ? "HKEY_CURRENT_USER" : "HKEY_LOCAL_MACHINE") + (subKey.Length == 0 ? "" : "\\" + subKey);
    }

    private static bool IsSameOrBelow(string path, string top) =>
        string.Equals(path, top, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(top + "\\", StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    private static void Collect(RegistryKey key, string path, List<RegistryKeyData> keys)
    {
        var values = new List<RegistryValue>();
        foreach (var name in key.GetValueNames())
        {
            var kind = key.GetValueKind(name);
            var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            values.Add(new RegistryValue(name, (int)kind switch { -1 => RegistryValue.None, var k => k }, Bytes(kind, raw)));
        }

        keys.Add(new RegistryKeyData(path, values));
        foreach (var name in key.GetSubKeyNames())
        {
            using var child = key.OpenSubKey(name);
            if (child is not null)
            {
                Collect(child, path + "\\" + name, keys);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] Bytes(RegistryValueKind kind, object? raw) => (kind, raw) switch
    {
        (RegistryValueKind.String or RegistryValueKind.ExpandString, string text) => RegistryText.Utf16(text),
        (RegistryValueKind.MultiString, string[] lines) =>
            Encoding.Unicode.GetBytes(string.Concat(lines.Select(l => l + "\0")) + "\0"),
        (RegistryValueKind.DWord, int number) => BitConverter.GetBytes(number),
        (RegistryValueKind.QWord, long number) => BitConverter.GetBytes(number),
        (_, byte[] bytes) => bytes,
        _ => [],
    };

    [SupportedOSPlatform("windows")]
    private static void Set(RegistryKey key, RegistryValue value)
    {
        switch (value.Type)
        {
            case RegistryValue.String:
                key.SetValue(value.Name, Text(value.Data), RegistryValueKind.String);
                break;
            case RegistryValue.ExpandString:
                key.SetValue(value.Name, Text(value.Data), RegistryValueKind.ExpandString);
                break;
            case RegistryValue.MultiString:
                key.SetValue(value.Name, Text(value.Data).Split('\0', StringSplitOptions.RemoveEmptyEntries),
                    RegistryValueKind.MultiString);
                break;
            case RegistryValue.DWord when value.Data.Length == 4:
                key.SetValue(value.Name, BitConverter.ToInt32(value.Data), RegistryValueKind.DWord);
                break;
            case RegistryValue.QWord when value.Data.Length == 8:
                key.SetValue(value.Name, BitConverter.ToInt64(value.Data), RegistryValueKind.QWord);
                break;
            case RegistryValue.Binary:
                key.SetValue(value.Name, value.Data, RegistryValueKind.Binary);
                break;
            case RegistryValue.None:
                key.SetValue(value.Name, value.Data, RegistryValueKind.None);
                break;
            default:
                throw new InvalidDataException(
                    $"The value {value.Name} has registry type {value.Type}, which SaveVault cannot write back.");
        }
    }

    /// <summary>A UTF-16 string value without its terminating null characters.</summary>
    private static string Text(byte[] data) =>
        Encoding.Unicode.GetString(data, 0, data.Length - (data.Length % 2)).TrimEnd('\0');
}

/// <summary>
/// The registry of a Wine or Proton prefix: the text files <c>user.reg</c> (HKEY_CURRENT_USER) and <c>system.reg</c>
/// (HKEY_LOCAL_MACHINE). An export is the key's sections copied as they are, so nothing is lost in translation; an
/// import replaces those sections. Wine rewrites these files when it exits, so a restore is done with the game closed.
/// </summary>
internal sealed class WineRegistryStore : IRegistryStore
{
    public const string Header = "SaveVault Wine registry export 1";

    public bool Exists(RegistryLocation location) => Sections(location, out _).Count > 0;

    public byte[]? Export(RegistryLocation location)
    {
        var sections = Sections(location, out _);
        if (sections.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder(Header).Append('\n');
        foreach (var section in sections.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase))
        {
            text.Append('\n').Append(section.Text.TrimEnd('\n')).Append('\n');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    public void Import(RegistryLocation location, byte[] data)
    {
        var text = Encoding.UTF8.GetString(data).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!text.StartsWith(Header + "\n", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The export is not a Wine registry export; nothing was changed.");
        }

        var incoming = Parse(text[(Header.Length + 1)..]);
        var top = SubKey(location);
        if (incoming.Any(s => !IsSameOrBelow(s.Key, top)))
        {
            throw new InvalidDataException($"The registry export holds keys outside {location.Key}; nothing was changed.");
        }

        var file = File(location);
        var current = System.IO.File.Exists(file)
            ? System.IO.File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal)
            : "WINE REGISTRY Version 2\n";
        var (preamble, sections) = Split(current);
        var kept = sections.Where(s => !IsSameOrBelow(s.Key, top)).ToList();
        var result = new StringBuilder(preamble.TrimEnd('\n')).Append('\n');
        foreach (var section in kept.Concat(incoming))
        {
            result.Append('\n').Append(section.Text.TrimEnd('\n')).Append('\n');
        }

        var temp = file + ".savevault-tmp";
        System.IO.File.WriteAllText(temp, result.ToString(), new UTF8Encoding(false));
        System.IO.File.Move(temp, file, overwrite: true);
    }

    private static List<Section> Sections(RegistryLocation location, out string file)
    {
        file = File(location);
        if (!System.IO.File.Exists(file))
        {
            return [];
        }

        var top = SubKey(location);
        var (_, sections) = Split(System.IO.File.ReadAllText(file, Encoding.UTF8)
            .Replace("\r\n", "\n", StringComparison.Ordinal));
        return [.. sections.Where(s => IsSameOrBelow(s.Key, top))];
    }

    private static string File(RegistryLocation location)
    {
        var (currentUser, _) = PlatformRegistryStore.Split(location.Key);
        return Path.Combine(location.WinePrefix!, currentUser ? "user.reg" : "system.reg");
    }

    private static string SubKey(RegistryLocation location) => PlatformRegistryStore.Split(location.Key).SubKey;

    private static bool IsSameOrBelow(string key, string top) =>
        top.Length == 0
        || string.Equals(key, top, StringComparison.OrdinalIgnoreCase)
        || key.StartsWith(top + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The lines before the first section, and the sections.</summary>
    private static (string Preamble, List<Section> Sections) Split(string text)
    {
        int start;
        if (text.StartsWith('['))
        {
            start = 0;
        }
        else
        {
            var newline = text.IndexOf("\n[", StringComparison.Ordinal);
            if (newline < 0)
            {
                return (text, []);
            }

            start = newline + 1;
        }

        return (text[..start], Parse(text[start..]));
    }

    private static List<Section> Parse(string text)
    {
        var sections = new List<Section>();
        var builder = new StringBuilder();
        string? key = null;
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith('[') && line.IndexOf(']', StringComparison.Ordinal) is > 0 and var close)
            {
                if (key is not null)
                {
                    sections.Add(new Section(key, builder.ToString()));
                }

                key = line[1..close].Replace("\\\\", "\\", StringComparison.Ordinal);
                builder.Clear();
            }

            if (key is not null && (line.Length > 0 || builder.Length > 0))
            {
                builder.Append(line).Append('\n');
            }
        }

        if (key is not null)
        {
            sections.Add(new Section(key, builder.ToString()));
        }

        return sections;
    }

    private sealed record Section(string Key, string Text);
}
