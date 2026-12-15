using System.Globalization;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace SaveVault.Infrastructure.Games.Manifests;

/// <summary>
/// Reads a manifest in the Ludusavi format (the downloaded one, or the user's custom-games.yaml). It streams the YAML
/// one game at a time, so the full manifest (tens of MB) never sits in memory as a tree, and it follows the lenient
/// schema: unknown keys are skipped and unknown values never fail the whole file (ADR 0003).
/// </summary>
public static class ManifestParser
{
    /// <exception cref="InvalidDataException">The text is not YAML or not a mapping of games.</exception>
    public static IReadOnlyList<ManifestGame> Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var games = new List<ManifestGame>();
        try
        {
            var parser = new Parser(reader);
            parser.Consume<StreamStart>();
            if (parser.TryConsume<StreamEnd>(out _))
            {
                return games;
            }

            parser.Consume<DocumentStart>();
            if (parser.Accept<Scalar>(out _))
            {
                // An empty or null document ("~"): no games.
                return games;
            }

            parser.Consume<MappingStart>();
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var title = parser.Consume<Scalar>().Value;
                var value = ReadNode(parser);
                if (value is Dictionary<string, object?> entry)
                {
                    games.Add(ToGame(title, entry));
                }
            }
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException($"The manifest is not valid YAML: {ex.Message}", ex);
        }

        return games;
    }

    /// <summary>A YAML node as a plain value: a string, a list or a string-keyed dictionary.</summary>
    private static object? ReadNode(IParser parser)
    {
        if (parser.TryConsume<Scalar>(out var scalar))
        {
            return scalar.Value;
        }

        if (parser.TryConsume<SequenceStart>(out _))
        {
            var list = new List<object?>();
            while (!parser.TryConsume<SequenceEnd>(out _))
            {
                list.Add(ReadNode(parser));
            }

            return list;
        }

        if (parser.TryConsume<MappingStart>(out _))
        {
            var map = new Dictionary<string, object?>(StringComparer.Ordinal);
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var key = ReadNode(parser) as string ?? "";
                map[key] = ReadNode(parser);
            }

            return map;
        }

        parser.Consume<ParsingEvent>();
        return null;
    }

    private static ManifestGame ToGame(string title, Dictionary<string, object?> entry)
    {
        var files = new List<ManifestPath>();
        if (Map(entry, "files") is { } fileMap)
        {
            foreach (var (pattern, rule) in fileMap)
            {
                if (pattern.Length == 0)
                {
                    continue;
                }

                var ruleMap = rule as Dictionary<string, object?>;
                files.Add(new ManifestPath(pattern, Kinds(ruleMap), Conditions(ruleMap)));
            }
        }

        var registry = new List<ManifestPath>();
        if (Map(entry, "registry") is { } registryMap)
        {
            foreach (var (key, rule) in registryMap)
            {
                var ruleMap = rule as Dictionary<string, object?>;
                if (key.Length > 0)
                {
                    registry.Add(new ManifestPath(key.Replace('\\', '/'), Kinds(ruleMap), Conditions(ruleMap)));
                }
            }
        }

        var ids = Map(entry, "id");
        return new ManifestGame(
            title,
            files,
            Map(entry, "installDir")?.Keys.Where(k => k.Length > 0).ToList() ?? [],
            [.. Ids(Map(entry, "steam")?.GetValueOrDefault("id"), ids?.GetValueOrDefault("steamExtra"))],
            [.. Ids(Map(entry, "gog")?.GetValueOrDefault("id"), ids?.GetValueOrDefault("gogExtra"))],
            ids?.GetValueOrDefault("lutris") as string,
            entry.GetValueOrDefault("alias") as string,
            registry);
    }

    private static Dictionary<string, object?>? Map(Dictionary<string, object?> map, string key) =>
        map.GetValueOrDefault(key) as Dictionary<string, object?>;

    private static List<SaveKind> Kinds(Dictionary<string, object?>? rule)
    {
        var kinds = new List<SaveKind>();
        foreach (var tag in (rule?.GetValueOrDefault("tags") as List<object?>) ?? [])
        {
            switch (tag as string)
            {
                case "save":
                    kinds.Add(SaveKind.Save);
                    break;
                case "config":
                    kinds.Add(SaveKind.Config);
                    break;
            }
        }

        return kinds;
    }

    private static List<ManifestCondition> Conditions(Dictionary<string, object?>? rule)
    {
        var conditions = new List<ManifestCondition>();
        foreach (var item in (rule?.GetValueOrDefault("when") as List<object?>) ?? [])
        {
            if (item is not Dictionary<string, object?> when)
            {
                continue;
            }

            var os = when.GetValueOrDefault("os") as string;
            var store = when.GetValueOrDefault("store") as string;
            var (platform, unknownOs) = ToPlatform(os);
            var (parsedStore, unknownStore) = ToStore(store);
            conditions.Add(new ManifestCondition(platform, parsedStore, unknownOs || unknownStore));
        }

        return conditions;
    }

    /// <summary>DOS games run on Windows (DOSBox); a macOS-only rule never applies on the systems SaveVault supports.</summary>
    private static (HostOs? Platform, bool Unknown) ToPlatform(string? os) => os switch
    {
        null => (null, false),
        "windows" or "dos" => (HostOs.Windows, false),
        "linux" => (HostOs.Linux, false),
        _ => (null, true),
    };

    private static (Store? Store, bool Unknown) ToStore(string? store) => store switch
    {
        null => (null, false),
        "steam" => (Store.Steam, false),
        "epic" => (Store.Epic, false),
        "gog" => (Store.Gog, false),
        "microsoft" => (Store.Microsoft, false),
        "uplay" => (Store.Ubisoft, false),
        "origin" or "ea" => (Store.Ea, false),
        _ => (null, true),
    };

    private static IEnumerable<long> Ids(object? main, object? extra)
    {
        if (main is string text && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            yield return id;
        }

        foreach (var item in (extra as List<object?>) ?? [])
        {
            if (item is string value
                && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var extraId))
            {
                yield return extraId;
            }
        }
    }
}
