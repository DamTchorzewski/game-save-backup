using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using NSec.Cryptography;

namespace SaveVault.Storage.Crypto;

/// <summary>How a key is derived from the passphrase. Stored so that later versions can raise the cost.</summary>
public sealed record KdfParameters
{
    public string Algorithm { get; init; } = "argon2id";

    /// <summary>Memory in KiB. 64 MiB costs about a second on a Steam Deck, and the same per guess to an attacker.</summary>
    public int MemoryKiB { get; init; } = 64 * 1024;

    public int Iterations { get; init; } = 3;

    public required byte[] Salt { get; init; }
}

/// <summary>The vault key, encrypted with a key that one secret unlocks.</summary>
public sealed record WrappedKey(byte[] Nonce, byte[] Cipher, byte[] Tag);

/// <summary>
/// <c>keys.json</c>, the one cloud file that is not encrypted. It holds the random vault key twice: wrapped with a key
/// derived from the passphrase (Argon2id) and wrapped with the recovery key. Neither secret is in it.
/// </summary>
public sealed record KeyFile
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>Names this cloud vault; also names the sync state kept next to the local vault.</summary>
    public required Guid Id { get; init; }

    public required DateTimeOffset Created { get; init; }

    public required KdfParameters Kdf { get; init; }

    public required WrappedKey Passphrase { get; init; }

    public required WrappedKey Recovery { get; init; }

    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, CryptoJsonContext.Default.KeyFile);

    public static KeyFile Decode(ReadOnlySpan<byte> bytes)
    {
        KeyFile? file;
        try
        {
            file = JsonSerializer.Deserialize(bytes, CryptoJsonContext.Default.KeyFile);
        }
        catch (JsonException ex)
        {
            throw new CorruptDataException("The cloud's keys.json is not valid.", ex);
        }

        return file is { Version: CurrentVersion }
            ? file
            : throw new CorruptDataException("The cloud's keys.json is missing or from a newer SaveVault.");
    }
}

/// <summary>A new cloud vault's keys: the file to upload, the vault key, and the recovery key to show once.</summary>
public sealed record NewKeys(KeyFile File, byte[] VaultKey, string RecoveryKey);

/// <summary>Creating and unlocking the keys of a cloud vault (docs/cloud-sync.md).</summary>
public static class CloudKeys
{
    private const int SaltSize = 16;
    private static readonly byte[] PassphraseLabel = "savevault/passphrase"u8.ToArray();
    private static readonly byte[] RecoveryLabel = "savevault/recovery"u8.ToArray();

    /// <summary>Recovery keys use Crockford's base32: no I, L, O or U to misread.</summary>
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public const int MinimumPassphrase = 10;

    public static NewKeys Create(string passphrase, TimeProvider? time = null, KdfParameters? kdf = null)
    {
        CheckPassphrase(passphrase);
        kdf ??= new KdfParameters { Salt = RandomNumberGenerator.GetBytes(SaltSize) };
        var vaultKey = RandomNumberGenerator.GetBytes(FileCipher.KeySize);
        var recovery = RandomNumberGenerator.GetBytes(FileCipher.KeySize);
        var file = new KeyFile
        {
            Id = Guid.NewGuid(),
            Created = (time ?? TimeProvider.System).GetUtcNow(),
            Kdf = kdf,
            Passphrase = Wrap(Derive(passphrase, kdf), vaultKey, PassphraseLabel),
            Recovery = Wrap(recovery, vaultKey, RecoveryLabel),
        };
        return new NewKeys(file, vaultKey, FormatRecovery(recovery));
    }

    /// <returns>The vault key, or null when the passphrase is wrong.</returns>
    public static byte[]? Unlock(KeyFile file, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Unwrap(Derive(passphrase, file.Kdf), file.Passphrase, PassphraseLabel);
    }

    /// <returns>The vault key, or null when the recovery key is wrong.</returns>
    public static byte[]? UnlockWithRecovery(KeyFile file, string recoveryKey)
    {
        ArgumentNullException.ThrowIfNull(file);
        var recovery = ParseRecovery(recoveryKey);
        return recovery is null ? null : Unwrap(recovery, file.Recovery, RecoveryLabel);
    }

    /// <summary>A new passphrase for the same vault key: nothing else in the cloud changes.</summary>
    public static KeyFile ChangePassphrase(KeyFile file, byte[] vaultKey, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(file);
        CheckPassphrase(passphrase);
        var kdf = file.Kdf with { Salt = RandomNumberGenerator.GetBytes(SaltSize) };
        return file with { Kdf = kdf, Passphrase = Wrap(Derive(passphrase, kdf), vaultKey, PassphraseLabel) };
    }

    private static void CheckPassphrase(string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < MinimumPassphrase)
        {
            throw new ArgumentException($"The passphrase needs at least {MinimumPassphrase} characters.",
                nameof(passphrase));
        }
    }

    private static byte[] Derive(string passphrase, KdfParameters kdf)
    {
        if (kdf.Algorithm != "argon2id")
        {
            throw new CorruptDataException($"Unknown key derivation {kdf.Algorithm}.");
        }

        var argon = PasswordBasedKeyDerivationAlgorithm.Argon2id(new Argon2Parameters
        {
            DegreeOfParallelism = 1,
            MemorySize = kdf.MemoryKiB,
            NumberOfPasses = kdf.Iterations,
        });
        return argon.DeriveBytes(Encoding.UTF8.GetBytes(passphrase.Normalize(NormalizationForm.FormKC)), kdf.Salt,
            FileCipher.KeySize);
    }

    private static WrappedKey Wrap(byte[] key, byte[] vaultKey, byte[] label)
    {
        using var aes = new AesGcm(key, 16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[vaultKey.Length];
        var tag = new byte[16];
        aes.Encrypt(nonce, vaultKey, cipher, tag, label);
        return new WrappedKey(nonce, cipher, tag);
    }

    private static byte[]? Unwrap(byte[] key, WrappedKey wrapped, byte[] label)
    {
        using var aes = new AesGcm(key, 16);
        var vaultKey = new byte[wrapped.Cipher.Length];
        try
        {
            aes.Decrypt(wrapped.Nonce, wrapped.Cipher, wrapped.Tag, vaultKey, label);
            return vaultKey;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    /// <summary>32 bytes as 52 base32 characters in groups of four: <c>7K2D-…</c>.</summary>
    internal static string FormatRecovery(byte[] key)
    {
        var text = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in key)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                text.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            text.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return string.Join('-', text.ToString().Chunk(4).Select(c => new string(c)));
    }

    /// <summary>Accepts lower case, spaces and dashes, and the letters people confuse with digits.</summary>
    internal static byte[]? ParseRecovery(string text)
    {
        var key = new byte[FileCipher.KeySize];
        int buffer = 0, bits = 0, written = 0;
        foreach (var raw in text ?? "")
        {
            var c = char.ToUpperInvariant(raw) switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                var other => other,
            };
            if (c is '-' or ' ')
            {
                continue;
            }

            var value = Alphabet.IndexOf(c, StringComparison.Ordinal);
            if (value < 0)
            {
                return null;
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                if (written == key.Length)
                {
                    return null;
                }

                key[written++] = (byte)(buffer >> (bits - 8));
                bits -= 8;
            }
        }

        return written == key.Length ? key : null;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(KeyFile))]
internal sealed partial class CryptoJsonContext : JsonSerializerContext;
