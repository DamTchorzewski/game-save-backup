namespace SaveVault.Storage.Transactions;

/// <summary>
/// The journal of one restore, written to the vault's <c>transactions</c> folder before any file of the user is
/// touched. If SaveVault stops half way, the next open of the vault rolls the restore back (docs/storage-format.md).
/// </summary>
internal sealed record RestoreJournal
{
    public required Guid Id { get; init; }

    public required JournalState State { get; init; }

    public required IReadOnlyList<JournalEntry> Entries { get; init; }
}

internal enum JournalState
{
    /// <summary>Staged files are being written next to their targets; no target has changed yet.</summary>
    Staging,

    /// <summary>Every staged file is written and verified; targets are being swapped.</summary>
    Prepared,

    /// <summary>Every target is swapped; only the backups of the old files are left to delete.</summary>
    Committed,
}

/// <summary>
/// One target file. <see cref="Staged"/> holds its new content (null: the target is deleted); <see cref="Backup"/>
/// is where the old file is moved before the swap (null: there was no old file).
/// </summary>
internal sealed record JournalEntry(string Target, string? Staged, string? Backup);
