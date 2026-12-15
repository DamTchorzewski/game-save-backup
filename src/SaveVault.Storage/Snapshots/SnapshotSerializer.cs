using System.Text.Json;
using System.Text.Json.Serialization;

using SaveVault.Storage.Format;

namespace SaveVault.Storage.Snapshots;

/// <summary>A snapshot file: the magic, then one Zstandard frame of UTF-8 JSON (docs/storage-format.md).</summary>
internal static class SnapshotSerializer
{
    public static byte[] Encode(Snapshot snapshot)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(snapshot, StorageJsonContext.Default.Snapshot);
        var compressed = Zstd.Compress(json);
        var file = new byte[Magic.Length + compressed.Length];
        Magic.Snapshot.CopyTo(file);
        compressed.CopyTo(file, Magic.Length);
        return file;
    }

    public static Snapshot Decode(ReadOnlySpan<byte> file, string name)
    {
        Magic.Expect(file, Magic.Snapshot, $"Snapshot {name}");
        var json = Zstd.Decompress(file[Magic.Length..]);
        Snapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize(json, StorageJsonContext.Default.Snapshot);
        }
        catch (JsonException ex)
        {
            throw new CorruptDataException($"Snapshot {name} is not valid.", ex);
        }

        if (snapshot is null || snapshot.Roots is null)
        {
            throw new CorruptDataException($"Snapshot {name} is empty.");
        }

        if (snapshot.Version != 1)
        {
            throw new VaultException($"Snapshot {name} has format version {snapshot.Version}; this SaveVault reads 1.");
        }

        return snapshot;
    }
}

internal sealed class ContentIdJsonConverter : JsonConverter<ContentId>
{
    public override ContentId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ContentId.TryParse(reader.GetString(), out var id) ? id : throw new JsonException("Invalid content id.");

    public override void Write(Utf8JsonWriter writer, ContentId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(ContentIdJsonConverter)])]
[JsonSerializable(typeof(Snapshot))]
[JsonSerializable(typeof(VaultConfig))]
[JsonSerializable(typeof(Transactions.RestoreJournal))]
internal sealed partial class StorageJsonContext : JsonSerializerContext;
