// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Holds;

namespace Capio.Tests;

public sealed class HoldTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "capio-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateOnly Today = new(2026, 12, 10);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static Hold H(HoldKind kind, string id = "Vendor.App", string? version = null, DateOnly? until = null) =>
        new() { Source = "winget", Id = id, Kind = kind, Version = version, Until = until, Added = Today };

    [Fact]
    public void Always_blocks_every_version()
    {
        Assert.True(H(HoldKind.Always).Blocks("9.9", Today));
    }

    [Fact]
    public void Skip_blocks_only_that_version()
    {
        Hold skip = H(HoldKind.SkipVersion, version: "4.102.0");
        Assert.True(skip.Blocks("4.102.0", Today));
        Assert.True(skip.Blocks(" 4.102.0 ", Today));
        Assert.False(skip.Blocks("4.103.0", Today));
    }

    [Fact]
    public void Until_blocks_before_the_date_and_not_from_it()
    {
        Hold until = H(HoldKind.Until, until: new DateOnly(2026, 12, 20));
        Assert.True(until.Blocks("2.0", Today));
        Assert.False(until.Blocks("2.0", new DateOnly(2026, 12, 20)));
    }

    [Fact]
    public void Holds_are_kept_by_source_and_id_without_regard_to_case()
    {
        Assert.True(H(HoldKind.Always).IsFor("WinGet", "vendor.app"));
        Assert.False(H(HoldKind.Always).IsFor("msstore", "Vendor.App"));
    }

    [Fact]
    public void Store_saves_reads_replaces_and_removes_holds()
    {
        var store = new StateStore(_dir);
        Assert.Empty(store.GetHolds());

        store.SetHold(H(HoldKind.Always));
        store.SetHold(H(HoldKind.SkipVersion, id: "B.B", version: "2"));
        store.SetHold(H(HoldKind.Until, id: "vendor.APP", until: new DateOnly(2027, 1, 31))); // replaces the first

        var reread = new StateStore(_dir).GetHolds();
        Assert.Equal(2, reread.Count);
        Assert.Equal(HoldKind.Until, reread.Single(h => h.IsFor("winget", "Vendor.App")).Kind);
        Assert.Equal(new DateOnly(2027, 1, 31), reread.Single(h => h.IsFor("winget", "Vendor.App")).Until);
        Assert.Equal("2", reread.Single(h => h.Id == "B.B").Version);

        Assert.True(store.RemoveHold("winget", "b.b"));
        Assert.False(store.RemoveHold("winget", "b.b"));
        Assert.Single(store.GetHolds());
        Assert.False(File.Exists(Path.Combine(_dir, "holds.json.tmp")));
    }

    [Fact]
    public void Holds_file_is_plain_json_with_named_kinds()
    {
        var store = new StateStore(_dir);
        store.SetHold(H(HoldKind.SkipVersion, version: "4.102.0"));

        string json = File.ReadAllText(Path.Combine(_dir, "holds.json"));
        Assert.Contains("\"schema\": 1", json);
        Assert.Contains("\"kind\": \"SkipVersion\"", json);
        Assert.Contains("\"added\": \"2026-12-10\"", json);
    }

    [Fact]
    public void A_hold_without_its_version_or_date_is_refused()
    {
        var store = new StateStore(_dir);
        Assert.Throws<ArgumentException>(() => store.SetHold(H(HoldKind.SkipVersion)));
        Assert.Throws<ArgumentException>(() => store.SetHold(H(HoldKind.Until)));
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_not_overwritten()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "holds.json");
        File.WriteAllText(path, "{ this is not json");
        var store = new StateStore(_dir);

        Assert.Throws<InvalidDataException>(() => store.SetHold(H(HoldKind.Always)));
        Assert.Equal("{ this is not json", File.ReadAllText(path));
    }

    [Fact]
    public void Confirmations_are_saved_once_per_program()
    {
        var store = new StateStore(_dir);
        var c = new MatchConfirmation { Source = "winget", Id = "Microsoft.PowerToys", LocalId = @"ARP\Machine\X64\{B}" };
        store.Confirm(c);
        store.Confirm(c with { Id = "microsoft.powertoys" });

        var only = Assert.Single(new StateStore(_dir).GetConfirmations());
        Assert.True(only.IsFor("WINGET", "Microsoft.PowerToys", @"arp\machine\x64\{b}"));
    }
}
