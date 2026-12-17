// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine;
using Capio.Engine.Holds;
using Capio.Engine.Managers;
using Capio.Engine.Managers.Pinget;
using Capio.Engine.Packages;
using Devolutions.Pinget.Core;
using static Capio.Tests.PingetMapperTests;

namespace Capio.Tests;

public sealed class EngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "capio-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateOnly Today = new(2026, 12, 10);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private ProgramsEngine Engine(params IPackageManager[] managers) => new(managers, new StateStore(_dir), () => Today);

    private sealed class FailingManager(string name) : IPackageManager
    {
        public string Name => name;
        public Task<ScanResult<InstalledPackage>> ListInstalledAsync(CancellationToken ct = default) =>
            throw new InvalidOperationException("not installed");
        public Task<ScanResult<PackageUpdate>> FindUpdatesAsync(CancellationToken ct = default) =>
            throw new InvalidOperationException("not installed");
        public Task<ScanResult<CatalogPackage>> SearchAsync(string query, int? count = null, string? source = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("not installed");
    }

    /// <summary>A catalog whose rows are all name-only matches (no index, no manifests).</summary>
    private static FakeCatalog Rows(params ListMatch[] rows) => new(rows);

    [Fact]
    public async Task Pinget_manager_asks_for_upgrades_only()
    {
        var catalog = Rows(Row("A.A", "A", "1", "2"));
        using var manager = new PingetManager(catalog);

        var result = await manager.FindUpdatesAsync();

        Assert.Single(result.Items);
        Assert.True(Assert.Single(catalog.Queries).UpgradeOnly);
    }

    [Fact]
    public async Task Pinget_manager_lists_installed_without_upgrade_filter()
    {
        var catalog = Rows(Row("A.A", "A", "1", null));
        using var manager = new PingetManager(catalog);

        var result = await manager.ListInstalledAsync();

        Assert.Single(result.Items);
        Assert.False(Assert.Single(catalog.Queries).UpgradeOnly);
    }

    [Fact]
    public async Task Pinget_warnings_are_passed_on()
    {
        var catalog = Rows();
        catalog.Warnings.Add("msstore: could not be reached");
        using var engine = Engine(new PingetManager(catalog));

        var result = await engine.FindUpdatesAsync();

        Assert.Equal("pinget: msstore: could not be reached", Assert.Single(result.Warnings));
        Assert.Empty(result.FailedManagers);
    }

    [Fact]
    public async Task A_failing_manager_gives_a_warning_and_the_others_still_answer()
    {
        using var engine = Engine(new FailingManager("winget"), new PingetManager(Rows(Row("A.A", "A", "1", "2"))));

        var result = await engine.FindUpdatesAsync();

        Assert.Single(result.Items);
        Assert.Equal(["winget"], result.FailedManagers);
        Assert.Contains("winget: not installed", result.Warnings);
    }

    [Fact]
    public async Task The_first_manager_wins_when_two_report_the_same_key()
    {
        using var engine = Engine(
            new PingetManager(Rows(Row("A.A", "From first", "1", "2"))),
            new PingetManager(Rows(Row("A.A", "From second", "1", "3"))));

        var result = await engine.FindUpdatesAsync();

        Assert.Equal("From first", Assert.Single(result.Items).Installed.Name);
    }

    [Fact]
    public async Task Held_updates_are_left_out_unless_asked_for()
    {
        using var engine = Engine(new PingetManager(Rows(
            Row("Held.Always", "a", "1", "2"),
            Row("Skip.This", "b", "1", "2"),
            Row("Skip.Other", "c", "1", "3"),
            Row("Paused.App", "d", "1", "2"),
            Row("Free.App", "e", "1", "2"))));
        engine.State.SetHold(new Hold { Source = "winget", Id = "Held.Always", Kind = HoldKind.Always });
        engine.State.SetHold(new Hold { Source = "winget", Id = "Skip.This", Kind = HoldKind.SkipVersion, Version = "2" });
        engine.State.SetHold(new Hold { Source = "winget", Id = "Skip.Other", Kind = HoldKind.SkipVersion, Version = "2" });
        engine.State.SetHold(new Hold { Source = "winget", Id = "Paused.App", Kind = HoldKind.Until, Until = Today.AddDays(1) });

        var shown = await engine.FindUpdatesAsync();
        Assert.Equal(["Skip.Other", "Free.App"], shown.Items.Select(u => u.Key.Id).Order().Reverse());
        Assert.All(shown.Items, u => Assert.Null(u.HeldBy));

        var all = await engine.FindUpdatesAsync(includeHeld: true);
        Assert.Equal(5, all.Items.Count);
        Assert.Equal(HoldKind.Always, all.Items.Single(u => u.Key.Id == "Held.Always").HeldBy?.Kind);
        Assert.Null(all.Items.Single(u => u.Key.Id == "Skip.Other").HeldBy);
    }

    [Fact]
    public async Task Confirming_a_name_only_match_marks_it_confirmed_from_then_on()
    {
        const string local = @"ARP\Machine\X64\{BFFAA087}";
        using var engine = Engine(new PingetManager(Rows(Row("Microsoft.PowerToys", "PowerToys", "0.97", "0.102", localId: local))));

        Assert.Equal(MatchConfidence.NameOnly, Assert.Single((await engine.FindUpdatesAsync()).Items).Installed.Match);

        var applied = await engine.ConfirmMatchAsync("WinGet", "microsoft.powertoys");
        Assert.Single(applied);

        var after = Assert.Single((await engine.FindUpdatesAsync()).Items).Installed;
        Assert.Equal(MatchConfidence.Confirmed, after.Match);
        Assert.Equal("user", after.MatchedBy);
        Assert.Equal(MatchConfidence.Confirmed, Assert.Single((await engine.ListInstalledAsync()).Items).Match);
    }

    [Fact]
    public async Task A_confirmation_is_for_one_installed_program_only()
    {
        // Confirmed for one uninstall key; a second program linked to the same package by name stays "check".
        using var engine = Engine(new PingetManager(Rows(Row("Vendor.App", "App", "1", "2", localId: @"ARP\Machine\X64\Other"))));
        engine.State.Confirm(new MatchConfirmation { Source = "winget", Id = "Vendor.App", LocalId = @"ARP\Machine\X64\First" });

        Assert.Equal(MatchConfidence.NameOnly, Assert.Single((await engine.FindUpdatesAsync()).Items).Installed.Match);
    }

    [Fact]
    public async Task An_unreadable_matches_file_gives_a_warning_not_a_failure_and_is_left_alone()
    {
        Directory.CreateDirectory(_dir);
        string matches = Path.Combine(_dir, "matches.json");
        File.WriteAllText(matches, "{ not json");
        using var engine = Engine(new PingetManager(Rows(Row("A.A", "A", "1", "2"))));

        ScanResult<InstalledPackage> installed = await engine.ListInstalledAsync();

        Assert.Single(installed.Items);
        Assert.Contains("matches.json", Assert.Single(installed.Warnings));
        Assert.Single((await engine.FindUpdatesAsync()).Items);
        await Assert.ThrowsAsync<InvalidDataException>(() => engine.ConfirmMatchAsync("winget", "A.A"));
        Assert.Equal("{ not json", File.ReadAllText(matches));
    }

    [Fact]
    public async Task Confirming_an_id_nothing_has_finds_nothing_and_stores_nothing()
    {
        using var engine = Engine(new PingetManager(Rows(Row("A.A", "A", "1", "2"))));

        Assert.Empty(await engine.ConfirmMatchAsync("winget", "Nope.Nope"));
        Assert.Empty(engine.State.GetConfirmations());
    }

    [Fact]
    public async Task Search_keeps_the_catalogue_order_and_package_keys()
    {
        var catalog = Rows();
        catalog.SearchResults.Add(new SearchMatch { SourceName = "winget", SourceKind = SourceKind.PreIndexed, Id = "7zip.7zip", Name = "7-Zip", Version = "26.06" });
        catalog.SearchResults.Add(new SearchMatch { SourceName = "msstore", SourceKind = SourceKind.Rest, Id = "9MTNM25FSDRS", Name = "7zip. Zip11 App" });
        catalog.SearchTruncated = true;
        using var engine = Engine(new PingetManager(catalog));

        var result = await engine.SearchAsync(" 7zip ", count: 5);

        Assert.Equal(["7zip.7zip", "9MTNM25FSDRS"], result.Items.Select(p => p.Key.Id));
        Assert.Equal(new PackageKey("pinget", "msstore", "9MTNM25FSDRS"), result.Items[1].Key);
        Assert.Equal("7zip", Assert.Single(catalog.Searches).Query);
        Assert.Equal(5, catalog.Searches[0].Count);
        Assert.Contains(result.Warnings, w => w.Contains("More packages match"));
    }

    [Fact]
    public async Task Cancellation_is_honoured()
    {
        using var engine = Engine(new PingetManager(Rows(Row("A.A", "A", "1", "2"))));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.FindUpdatesAsync(cancellationToken: cts.Token));
    }

    [Fact]
    public void Disposing_the_engine_disposes_the_catalog()
    {
        var catalog = Rows();
        Engine(new PingetManager(catalog)).Dispose();
        Assert.True(catalog.Disposed);
    }

    [Fact]
    public void Package_keys_compare_without_case_and_trim()
    {
        Assert.Equal(new PackageKey("pinget", "winget", "Mozilla.Firefox"), new PackageKey("Pinget", " WinGet", "mozilla.firefox "));
        Assert.NotEqual(new PackageKey("pinget", "winget", "Mozilla.Firefox"), new PackageKey("pinget", "msstore", "Mozilla.Firefox"));
        Assert.Throws<ArgumentException>(() => new PackageKey("pinget", "winget", " "));
    }
}
