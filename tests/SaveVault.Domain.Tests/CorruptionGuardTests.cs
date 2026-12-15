using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

using SaveVault.Domain.Guard;

namespace SaveVault.Domain.Tests;

public sealed class CorruptionGuardTests
{
    private const string Gvas = "4756415300000000"; // "GVAS" and four zero bytes: an Unreal save header
    private const string Binary = "00ff13a700000000";

    private static SaveFingerprint File(string path, long size, string head = Binary, bool zeroed = false) =>
        new(path, size, head, zeroed);

    // ---- properties ---------------------------------------------------------------------------------------------

    private static Gen<SaveFingerprint> Fingerprint =>
        from path in Gen.Elements("slot1.sav", "slot2.sav", "profile.dat", "sub/world.sav", "settings.ini", "a", "b")
        from size in Gen.Frequency((1, Gen.Constant(0L)), (6, Gen.Choose(1, 3_000_000).Select(i => (long)i)))
        from head in Gen.Elements(Gvas, Binary, "7b0a202022736176", "5b47616d655d0d0a", "")
        from zeroed in Gen.Frequency((8, Gen.Constant(false)), (1, Gen.Constant(true)))
        select File(path, size, head, zeroed);

    private static Gen<List<SaveFingerprint>> Snapshot =>
        Gen.ListOf(Fingerprint).Select(l => l.DistinctBy(f => f.Path).Take(6).ToList());

    public static Arbitrary<List<SaveFingerprint>> SnapshotArb => Arb.From(Snapshot);

    [Property(MaxTest = 300, Arbitrary = [typeof(CorruptionGuardTests)])]
    public bool The_same_files_as_the_last_good_snapshot_are_never_suspicious(
        List<SaveFingerprint> files)
    {
        var findings = CorruptionGuard.Evaluate(files, files);
        return findings.Count == 0;
    }

    [Property(MaxTest = 300, Arbitrary = [typeof(CorruptionGuardTests)])]
    public bool Growing_files_never_trip_a_size_rule(List<SaveFingerprint> baseline, PositiveInt grow)
    {
        var grown = baseline.Select(f => f with { Size = f.Size + grow.Get }).ToList();
        return CorruptionGuard.Evaluate(grown, baseline)
            .All(f => f.Rule is not (GuardRule.SizeDrop or GuardRule.Truncated or GuardRule.Emptied));
    }

    [Property(MaxTest = 300, Arbitrary = [typeof(CorruptionGuardTests)])]
    public bool The_order_of_files_does_not_change_the_findings(List<SaveFingerprint> current,
        List<SaveFingerprint> baseline)
    {
        var a = CorruptionGuard.Evaluate(current, baseline);
        var b = CorruptionGuard.Evaluate([.. Enumerable.Reverse(current)], [.. Enumerable.Reverse(baseline)]);
        return a.SequenceEqual(b);
    }

    [Property(MaxTest = 300, Arbitrary = [typeof(CorruptionGuardTests)])]
    public bool Looser_thresholds_never_add_findings(List<SaveFingerprint> current, List<SaveFingerprint> baseline)
    {
        var strict = CorruptionGuard.Evaluate(current, baseline);
        var loose = CorruptionGuard.Evaluate(current, baseline, new GuardOptions
        {
            SizeDropShare = 0.9,
            FileShrinkShare = 0.95,
            MissingShare = 0.9,
        });
        return loose.All(strict.Contains);
    }

    [Property(MaxTest = 200, Arbitrary = [typeof(CorruptionGuardTests)])]
    public bool A_disabled_guard_finds_nothing(List<SaveFingerprint> current, List<SaveFingerprint> baseline) =>
        CorruptionGuard.Evaluate(current, baseline, new GuardOptions { Enabled = false }, ["x"]).Count == 0;

    // ---- examples, one per rule ---------------------------------------------------------------------------------

    [Fact]
    public void A_first_snapshot_of_healthy_files_is_good()
    {
        var findings = CorruptionGuard.Evaluate([File("slot1.sav", 900_000, Gvas)], null);
        Assert.Empty(findings);
        Assert.Equal(GuardVerdict.Good, CorruptionGuard.VerdictOf(findings));
    }

    [Fact]
    public void A_zero_filled_file_is_flagged_even_without_a_baseline()
    {
        var findings = CorruptionGuard.Evaluate([File("slot1.sav", 900_000, "0000000000000000", zeroed: true)], null);
        Assert.Equal(GuardRule.ZeroFilled, Assert.Single(findings).Rule);
    }

    [Fact]
    public void A_file_that_was_already_zeroed_is_not_flagged_again()
    {
        var zero = File("prealloc.bin", 65_536, "0000000000000000", zeroed: true);
        Assert.Empty(CorruptionGuard.Evaluate([zero], [zero]));
    }

    [Fact]
    public void A_truncated_file_is_flagged()
    {
        var finding = Assert.Single(CorruptionGuard.Evaluate([File("slot1.sav", 4_096, Gvas)], [File("slot1.sav", 900_000, Gvas)]),
            f => f.Rule == GuardRule.Truncated);
        Assert.Equal("slot1.sav", finding.File);
    }

    [Fact]
    public void A_small_file_may_change_size_freely()
    {
        Assert.Empty(CorruptionGuard.Evaluate([File("settings.ini", 10)], [File("settings.ini", 3_000)]));
    }

    [Fact]
    public void An_emptied_file_is_flagged()
    {
        Assert.Contains(CorruptionGuard.Evaluate([File("profile.dat", 0)], [File("profile.dat", 120)]),
            f => f.Rule == GuardRule.Emptied);
    }

    [Fact]
    public void A_text_signature_turned_binary_is_flagged_but_binary_to_binary_is_not()
    {
        Assert.Contains(CorruptionGuard.Evaluate([File("slot1.sav", 900_000, Binary)], [File("slot1.sav", 900_000, Gvas)]),
            f => f.Rule == GuardRule.HeaderDamaged);
        Assert.Empty(CorruptionGuard.Evaluate([File("slot1.sav", 900_000, "a1b2c3d4e5f60718")],
            [File("slot1.sav", 900_000, Binary)]));
    }

    [Fact]
    public void A_large_drop_of_the_whole_save_is_flagged()
    {
        Assert.Contains(CorruptionGuard.Evaluate(
                [File("a.sav", 100_000), File("b.sav", 3_000)],
                [File("a.sav", 100_000), File("b.sav", 3_000), File("c.sav", 400_000)]),
            f => f.Rule == GuardRule.SizeDrop);
    }

    [Fact]
    public void Most_files_gone_is_flagged()
    {
        Assert.Contains(CorruptionGuard.Evaluate([File("a.sav", 10)],
                [File("a.sav", 10), File("b.sav", 10), File("c.sav", 10)]),
            f => f.Rule == GuardRule.FilesMissing);
    }

    [Fact]
    public void Unreadable_files_are_flagged()
    {
        Assert.Contains(CorruptionGuard.Evaluate([], null, unreadable: ["slot1.sav"]),
            f => f.Rule == GuardRule.Unreadable && f.File == "slot1.sav");
    }

    [Fact]
    public void A_known_format_that_breaks_is_flagged_only_when_it_was_intact_before()
    {
        var before = new SaveFingerprint("world.db", 8192, Binary, false, "sqlite");
        var broken = before with { Size = 8000, FormatIntact = false };

        var finding = Assert.Single(CorruptionGuard.Evaluate([broken], [before]));
        Assert.Equal(GuardRule.FormatBroken, finding.Rule);
        Assert.Contains("SQLite", finding.Message, StringComparison.Ordinal);

        // Broken before too, or another format now, or no baseline: not this rule's call.
        Assert.Empty(CorruptionGuard.Evaluate([broken], [broken]));
        Assert.Empty(CorruptionGuard.Evaluate([broken with { Format = "json" }], [before]));
        Assert.Empty(CorruptionGuard.Evaluate([broken], null));
    }
}
