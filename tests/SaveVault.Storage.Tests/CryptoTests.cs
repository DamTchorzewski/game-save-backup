using System.Text;

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

using SaveVault.Storage.Crypto;

namespace SaveVault.Storage.Tests;

public sealed class CryptoTests
{
    /// <summary>Cheap Argon2 for tests; the real cost is in <see cref="KdfParameters"/>.</summary>
    internal static KdfParameters Fast => new() { MemoryKiB = 64, Iterations = 1, Salt = new byte[16] };

    [Property(MaxTest = 100)]
    public Property Encrypted_files_decrypt_to_the_same_bytes_and_hide_them(byte[] plain, NonEmptyString path)
    {
        using var cipher = new FileCipher(new byte[32]);
        var sealedBytes = cipher.Encrypt(path.Get, plain);
        return (cipher.Decrypt(path.Get, sealedBytes).AsSpan().SequenceEqual(plain)
                && sealedBytes.Length == plain.Length + FileCipher.Overhead)
            .Label("round trip");
    }

    [Property(MaxTest = 100)]
    public Property Any_flipped_bit_is_caught(PositiveInt where, byte[] tail)
    {
        using var cipher = new FileCipher(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());
        var sealedBytes = cipher.Encrypt("packs/ab/x", [1, 2, 3, .. tail]);
        var index = where.Get % sealedBytes.Length;
        sealedBytes[index] ^= 0x10;
        return Throws(() => cipher.Decrypt("packs/ab/x", sealedBytes)).ToProperty();
    }

    [Fact]
    public void A_file_moved_to_another_path_is_refused()
    {
        using var cipher = new FileCipher(new byte[32]);
        var sealedBytes = cipher.Encrypt("snapshots/aaa", "game: tidebreaker"u8);
        Assert.Throws<CorruptDataException>(() => cipher.Decrypt("snapshots/bbb", sealedBytes));
    }

    [Fact]
    public void The_same_file_encrypts_differently_each_time()
    {
        using var cipher = new FileCipher(new byte[32]);
        Assert.NotEqual(cipher.Encrypt("config", "x"u8), cipher.Encrypt("config", "x"u8));
    }

    [Fact]
    public void Passphrase_and_recovery_key_both_unlock_and_wrong_ones_do_not()
    {
        var keys = CloudKeys.Create("correct horse battery", kdf: Fast);
        var file = KeyFile.Decode(keys.File.Encode());

        Assert.Equal(keys.VaultKey, CloudKeys.Unlock(file, "correct horse battery"));
        Assert.Null(CloudKeys.Unlock(file, "correct horse batterz"));
        Assert.Equal(keys.VaultKey, CloudKeys.UnlockWithRecovery(file, keys.RecoveryKey.ToLowerInvariant().Replace('-', ' ')));
        Assert.Null(CloudKeys.UnlockWithRecovery(file, CloudKeys.FormatRecovery(new byte[32])));
        Assert.Null(CloudKeys.UnlockWithRecovery(file, "not a key"));

        var json = Encoding.UTF8.GetString(file.Encode());
        Assert.DoesNotContain("correct horse", json, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(keys.VaultKey), json, StringComparison.Ordinal);
        Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){12}[0-9A-HJKMNP-TV-Z]{4}$", keys.RecoveryKey);
    }

    [Fact]
    public void A_new_passphrase_keeps_the_vault_key_and_retires_the_old_one()
    {
        var keys = CloudKeys.Create("first passphrase", kdf: Fast);
        var changed = CloudKeys.ChangePassphrase(keys.File, keys.VaultKey, "second passphrase");

        Assert.Equal(keys.VaultKey, CloudKeys.Unlock(changed, "second passphrase"));
        Assert.Null(CloudKeys.Unlock(changed, "first passphrase"));
        Assert.Equal(keys.VaultKey, CloudKeys.UnlockWithRecovery(changed, keys.RecoveryKey));
    }

    [Fact]
    public void A_short_passphrase_is_refused() =>
        Assert.Throws<ArgumentException>(() => CloudKeys.Create("short", kdf: Fast));

    [Fact]
    public void Real_cost_parameters_are_argon2id_with_64_MiB()
    {
        var keys = CloudKeys.Create("a real passphrase");
        Assert.Equal(("argon2id", 65536, 3), (keys.File.Kdf.Algorithm, keys.File.Kdf.MemoryKiB, keys.File.Kdf.Iterations));
        Assert.Equal(keys.VaultKey, CloudKeys.Unlock(keys.File, "a real passphrase"));
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (CorruptDataException)
        {
            return true;
        }
    }
}
