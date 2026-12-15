using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;

namespace SaveVault.Domain.Tests;

public sealed class RetentionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private static GameSnapshot Snapshot(int daysAgo, GuardVerdict guard = GuardVerdict.Good) =>
        new($"id{daysAgo:00}", Now.AddDays(-daysAgo), 1, 10, SnapshotReason.Manual, [], guard);

    [Fact]
    public void Keep_all_forgets_nothing()
    {
        Assert.Empty(RetentionPolicy.KeepAll.ToForget([Snapshot(1), Snapshot(400)], Now));
        Assert.Empty(new RetentionPolicy(0, -3).ToForget([Snapshot(1), Snapshot(400)], Now));
    }

    [Fact]
    public void Last_n_and_younger_than_d_days_are_kept_together()
    {
        GameSnapshot[] history = [.. Enumerable.Range(0, 10).Select(d => Snapshot(d * 10))];

        Assert.Equal(["id30", "id40", "id50", "id60", "id70", "id80", "id90"],
            new RetentionPolicy(KeepLast: 3).ToForget(history, Now));
        Assert.Equal(["id50", "id60", "id70", "id80", "id90"],
            new RetentionPolicy(KeepLast: 2, KeepDays: 45).ToForget(history, Now));
    }

    [Fact]
    public void The_newest_trusted_snapshot_survives_any_policy()
    {
        GameSnapshot[] history = [Snapshot(0, GuardVerdict.Suspicious), Snapshot(1, GuardVerdict.Suspicious), Snapshot(2)];

        Assert.Equal(["id01"], new RetentionPolicy(KeepLast: 1).ToForget(history, Now));
    }
}
