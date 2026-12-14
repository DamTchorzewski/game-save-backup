namespace SaveVault.Storage;

/// <summary>
/// One writer per vault: an open handle on the vault's lock file with no sharing. The OS releases it when the process
/// ends, so a crash never leaves a stale lock.
/// </summary>
internal sealed class VaultLock : IDisposable
{
    private readonly FileStream _stream;

    private VaultLock(FileStream stream) => _stream = stream;

    public static VaultLock Acquire(string path, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                stream.SetLength(0);
                var owner = System.Text.Encoding.UTF8.GetBytes($"{Environment.ProcessId} {Environment.MachineName}\n");
                stream.Write(owner);
                stream.Flush();
                return new VaultLock(stream);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }
            catch (IOException ex)
            {
                throw new VaultLockedException(
                    "The vault is in use by another SaveVault process (the app, the watcher or the CLI).", ex);
            }
        }
    }

    public void Dispose() => _stream.Dispose();
}

/// <summary>Another process holds the vault's lock.</summary>
public sealed class VaultLockedException : VaultException
{
    public VaultLockedException()
    {
    }

    public VaultLockedException(string message)
        : base(message)
    {
    }

    public VaultLockedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
