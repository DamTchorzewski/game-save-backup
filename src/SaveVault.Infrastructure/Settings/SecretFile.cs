using System.Security.Cryptography;
using System.Text;

namespace SaveVault.Infrastructure.Settings;

/// <summary>
/// A small secret of the user's (the SteamGridDB API key), kept out of settings.json: DPAPI for the current user on
/// Windows, a file only the owner can read on Linux, like the cloud key.
/// </summary>
public sealed class SecretFile(string path)
{
    private static readonly byte[] Entropy = "SaveVault secret v1"u8.ToArray();

    public string? Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            var plain = OperatingSystem.IsWindows()
                ? ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser)
                : bytes;
            var text = Encoding.UTF8.GetString(plain).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps the secret; null or blank deletes it.</summary>
    public void Save(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            File.Delete(path);
            return;
        }

        var plain = Encoding.UTF8.GetBytes(secret.Trim());
        var bytes = OperatingSystem.IsWindows()
            ? ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)
            : plain;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.Delete(temp);
        if (!OperatingSystem.IsWindows())
        {
            using var handle = File.Create(temp);
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }
}
