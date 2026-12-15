using System.Globalization;
using System.Text;

namespace SaveVault.Infrastructure.Saves.Registry;

/// <summary>A registry value as Windows stores it: a name ("" for the default value), a type and raw bytes.</summary>
internal sealed record RegistryValue(string Name, int Type, byte[] Data)
{
    public const int None = 0;
    public const int String = 1;
    public const int ExpandString = 2;
    public const int Binary = 3;
    public const int DWord = 4;
    public const int MultiString = 7;
    public const int QWord = 11;
}

/// <summary>A key, by its full path with backslashes (<c>HKEY_CURRENT_USER\Software\Studio\Game</c>), and its values.</summary>
internal sealed record RegistryKeyData(string Path, IReadOnlyList<RegistryValue> Values);

/// <summary>
/// The regedit export format ("Windows Registry Editor Version 5.00"), written as UTF-8 without line wrapping, keys
/// and values in ordinal order so the same key always gives the same bytes. Strings that hold exactly one
/// null-terminated UTF-16 string are written as <c>"text"</c>, four-byte DWORDs as <c>dword:</c>, everything else as
/// <c>hex(type):</c> bytes, so any value survives the round trip unchanged.
/// </summary>
internal static class RegistryText
{
    public const string Header = "Windows Registry Editor Version 5.00";

    public static byte[] Write(IEnumerable<RegistryKeyData> keys)
    {
        var text = new StringBuilder(Header).Append("\r\n");
        foreach (var key in keys.OrderBy(k => k.Path, StringComparer.OrdinalIgnoreCase))
        {
            text.Append("\r\n[").Append(key.Path).Append("]\r\n");
            foreach (var value in key.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
            {
                text.Append(value.Name.Length == 0 ? "@" : Quote(value.Name)).Append('=').Append(Data(value))
                    .Append("\r\n");
            }
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    public static IReadOnlyList<RegistryKeyData> Read(byte[] bytes)
    {
        var lines = Encoding.UTF8.GetString(bytes).TrimStart('﻿').Split('\n');
        if (lines.Length == 0 || lines[0].TrimEnd('\r') != Header)
        {
            throw new InvalidDataException("The registry export does not start with the regedit header.");
        }

        var keys = new List<RegistryKeyData>();
        string? path = null;
        var values = new List<RegistryValue>();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            while (line.EndsWith('\\') && i + 1 < lines.Length)
            {
                // regedit wraps long hex lines with a trailing backslash.
                line = line[..^1] + lines[++i].TrimEnd('\r').TrimStart();
            }

            if (line.Length == 0 || line[0] == ';')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                if (path is not null)
                {
                    keys.Add(new RegistryKeyData(path, values));
                }

                path = line[1..^1];
                values = [];
                continue;
            }

            if (path is null)
            {
                throw new InvalidDataException($"Line {i + 1} of the registry export has a value outside a key.");
            }

            values.Add(ParseValue(line, i + 1));
        }

        if (path is not null)
        {
            keys.Add(new RegistryKeyData(path, values));
        }

        return keys;
    }

    private static RegistryValue ParseValue(string line, int number)
    {
        string name;
        int rest;
        if (line[0] == '@')
        {
            name = "";
            rest = 1;
        }
        else if (line[0] == '"')
        {
            (name, rest) = Unquote(line, 0, number);
        }
        else
        {
            throw new InvalidDataException($"Line {number} of the registry export is not a value.");
        }

        if (rest >= line.Length || line[rest] != '=')
        {
            throw new InvalidDataException($"Line {number} of the registry export has no '='.");
        }

        var data = line[(rest + 1)..];
        if (data.StartsWith('"'))
        {
            var (text, _) = Unquote(data, 0, number);
            return new RegistryValue(name, RegistryValue.String, Utf16(text));
        }

        if (data.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
        {
            var value = uint.Parse(data.AsSpan(6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new RegistryValue(name, RegistryValue.DWord, BitConverter.GetBytes(value));
        }

        var type = RegistryValue.Binary;
        string hex;
        if (data.StartsWith("hex:", StringComparison.OrdinalIgnoreCase))
        {
            hex = data[4..];
        }
        else if (data.StartsWith("hex(", StringComparison.OrdinalIgnoreCase) && data.IndexOf("):", StringComparison.Ordinal) is > 4 and var close)
        {
            type = int.Parse(data.AsSpan(4, close - 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            hex = data[(close + 2)..];
        }
        else
        {
            throw new InvalidDataException($"Line {number} of the registry export has an unknown value type.");
        }

        var bytes = hex.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(b => byte.Parse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        return new RegistryValue(name, type, bytes);
    }

    private static string Data(RegistryValue value)
    {
        if (value.Type == RegistryValue.String && AsSingleString(value.Data) is { } text)
        {
            return Quote(text);
        }

        if (value.Type == RegistryValue.DWord && value.Data.Length == 4)
        {
            return "dword:" + BitConverter.ToUInt32(value.Data).ToString("x8", CultureInfo.InvariantCulture);
        }

        var prefix = value.Type == RegistryValue.Binary
            ? "hex:"
            : "hex(" + value.Type.ToString("x", CultureInfo.InvariantCulture) + "):";
        return prefix + string.Join(',', value.Data.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
    }

    /// <summary>The text of a REG_SZ that holds exactly one null-terminated string, else null.</summary>
    private static string? AsSingleString(byte[] data)
    {
        if (data.Length < 2 || data.Length % 2 != 0 || data[^1] != 0 || data[^2] != 0)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(data, 0, data.Length - 2);
        return text.Contains('\0', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal)
                                                            || text.Contains('\r', StringComparison.Ordinal)
                                                            || !IsValidUtf16(text)
            ? null
            : text;
    }

    private static bool IsValidUtf16(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static byte[] Utf16(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static (string Text, int End) Unquote(string line, int start, int number)
    {
        var text = new StringBuilder();
        for (var i = start + 1; i < line.Length; i++)
        {
            switch (line[i])
            {
                case '\\' when i + 1 < line.Length:
                    text.Append(line[++i]);
                    break;
                case '"':
                    return (text.ToString(), i + 1);
                default:
                    text.Append(line[i]);
                    break;
            }
        }

        throw new InvalidDataException($"Line {number} of the registry export has an unclosed quote.");
    }
}
