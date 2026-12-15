using System.Security.Cryptography;
using System.Text;

namespace SaveVault.Storage.Crypto;

/// <summary>
/// Encrypts one vault file for the cloud: AES-256-GCM with a random 96-bit nonce. The file's path is authenticated
/// with it, so the cloud cannot swap two files without the swap being caught. Layout:
/// <c>"SVCRYP" 00 01 | nonce (12) | ciphertext | tag (16)</c>.
/// </summary>
public sealed class FileCipher : IDisposable
{
    public const int KeySize = 32;

    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] Magic = "SVCRYP\0\u0001"u8.ToArray();

    private readonly AesGcm _aes;

    public FileCipher(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException($"The key must be {KeySize} bytes.", nameof(key));
        }

        _aes = new AesGcm(key, TagSize);
    }

    /// <summary>Bytes added to every file.</summary>
    public static int Overhead => Magic.Length + NonceSize + TagSize;

    public byte[] Encrypt(string path, ReadOnlySpan<byte> plain)
    {
        var output = new byte[Overhead + plain.Length];
        Magic.CopyTo(output, 0);
        var nonce = output.AsSpan(Magic.Length, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        var cipher = output.AsSpan(Magic.Length + NonceSize, plain.Length);
        var tag = output.AsSpan(Magic.Length + NonceSize + plain.Length, TagSize);
        _aes.Encrypt(nonce, plain, cipher, tag, Associated(path));
        return output;
    }

    /// <exception cref="CorruptDataException">The bytes were not made by this key for this path, or were changed.</exception>
    public byte[] Decrypt(string path, ReadOnlySpan<byte> sealedBytes)
    {
        if (sealedBytes.Length < Overhead || !sealedBytes[..Magic.Length].SequenceEqual(Magic))
        {
            throw new CorruptDataException($"{path} in the cloud is not a SaveVault encrypted file.");
        }

        var length = sealedBytes.Length - Overhead;
        var nonce = sealedBytes.Slice(Magic.Length, NonceSize);
        var cipher = sealedBytes.Slice(Magic.Length + NonceSize, length);
        var tag = sealedBytes.Slice(Magic.Length + NonceSize + length, TagSize);
        var plain = new byte[length];
        try
        {
            _aes.Decrypt(nonce, cipher, tag, plain, Associated(path));
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new CorruptDataException(
                $"{path} in the cloud was changed or was encrypted with another key; it is not used.", ex);
        }

        return plain;
    }

    public void Dispose() => _aes.Dispose();

    private static byte[] Associated(string path) => [.. Magic, .. Encoding.UTF8.GetBytes(path)];
}
