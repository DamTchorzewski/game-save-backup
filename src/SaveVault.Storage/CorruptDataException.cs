namespace SaveVault.Storage;

/// <summary>A file of the store does not match its name or its format: it was damaged on disk or in transit.</summary>
public sealed class CorruptDataException : VaultException
{
    public CorruptDataException()
    {
    }

    public CorruptDataException(string message)
        : base(message)
    {
    }

    public CorruptDataException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
