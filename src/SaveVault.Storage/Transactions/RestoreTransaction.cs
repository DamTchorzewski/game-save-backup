using System.Text.Json;

using SaveVault.Storage.Snapshots;

namespace SaveVault.Storage.Transactions;

/// <summary>Runs, rolls back and recovers restores described by a <see cref="RestoreJournal"/>.</summary>
internal sealed class RestoreTransaction
{
    public const string StagedMarker = ".svrestore-";
    public const string BackupMarker = ".svbackup-";

    private readonly VaultLayout _layout;
    private readonly FaultInjector _faults;
    private RestoreJournal _journal;

    public RestoreTransaction(VaultLayout layout, FaultInjector faults, IReadOnlyList<(string Target, bool Delete)> targets)
    {
        _layout = layout;
        _faults = faults;
        var id = Guid.NewGuid();
        var suffix = id.ToString("N")[..12];
        _journal = new RestoreJournal
        {
            Id = id,
            State = JournalState.Staging,
            Entries = targets.Select(t => new JournalEntry(
                t.Target,
                t.Delete ? null : t.Target + StagedMarker + suffix,
                File.Exists(t.Target) ? t.Target + BackupMarker + suffix : null)).ToArray(),
        };
    }

    public IReadOnlyList<JournalEntry> Entries => _journal.Entries;

    private string JournalPath => JournalPathFor(_layout, _journal.Id);

    public void Begin() => Save(JournalState.Staging);

    /// <summary>Swaps every staged file in. On an error the targets are rolled back before it is rethrown.</summary>
    public void Commit()
    {
        Save(JournalState.Prepared);
        try
        {
            var i = 0;
            foreach (var entry in _journal.Entries)
            {
                if (entry.Backup is not null && File.Exists(entry.Target))
                {
                    File.Move(entry.Target, entry.Backup, overwrite: true);
                }

                _faults.Hit($"restore:swap:{i}:backed-up");
                if (entry.Staged is not null)
                {
                    File.Move(entry.Staged, entry.Target, overwrite: true);
                }

                _faults.Hit($"restore:swap:{i++}:moved");
            }
        }
        catch (Exception ex) when (ex is not SimulatedCrashException)
        {
            RollBack(_journal);
            Delete(JournalPath);
            throw;
        }

        Save(JournalState.Committed);
        Finish(_journal);
        Delete(JournalPath);
    }

    /// <summary>Removes staged files after a failure before the commit.</summary>
    public void Abandon()
    {
        RollBack(_journal);
        Delete(JournalPath);
    }

    /// <summary>Finishes or rolls back every journal left by an interrupted restore. Returns how many there were.</summary>
    public static int Recover(VaultLayout layout)
    {
        if (!Directory.Exists(layout.TransactionsDirectory))
        {
            return 0;
        }

        var recovered = 0;
        foreach (var path in Directory.EnumerateFiles(layout.TransactionsDirectory, "*.json"))
        {
            RestoreJournal? journal;
            try
            {
                journal = JsonSerializer.Deserialize(File.ReadAllBytes(path), StorageJsonContext.Default.RestoreJournal);
            }
            catch (JsonException)
            {
                // An unreadable journal was cut while being written: the atomic write makes that impossible, but a
                // damaged disk is not. Leave it for `check` to report rather than guess.
                continue;
            }

            if (journal is null)
            {
                continue;
            }

            if (journal.State == JournalState.Committed)
            {
                Finish(journal);
            }
            else
            {
                RollBack(journal);
            }

            Delete(path);
            recovered++;
        }

        return recovered;
    }

    public static string JournalPathFor(VaultLayout layout, Guid id) =>
        Path.Combine(layout.TransactionsDirectory, id.ToString("N") + ".json");

    private void Save(JournalState state)
    {
        _journal = _journal with { State = state };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(_journal, StorageJsonContext.Default.RestoreJournal);
        AtomicFile.Write(JournalPath, bytes, _faults, $"journal:{state.ToString().ToLowerInvariant()}");
    }

    private static void RollBack(RestoreJournal journal)
    {
        foreach (var entry in journal.Entries.Reverse())
        {
            if (entry.Staged is not null && File.Exists(entry.Staged))
            {
                // Never swapped in: the target is still the user's file (or was moved to the backup just before).
                Delete(entry.Staged);
            }
            else if (entry.Staged is not null && entry.Backup is null && File.Exists(entry.Target)
                     && journal.State != JournalState.Staging)
            {
                // A new file that the restore created: remove it.
                Delete(entry.Target);
            }

            if (entry.Backup is not null && File.Exists(entry.Backup))
            {
                File.Move(entry.Backup, entry.Target, overwrite: true);
            }
        }
    }

    private static void Finish(RestoreJournal journal)
    {
        foreach (var entry in journal.Entries)
        {
            if (entry.Backup is not null)
            {
                Delete(entry.Backup);
            }
        }
    }

    private static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
