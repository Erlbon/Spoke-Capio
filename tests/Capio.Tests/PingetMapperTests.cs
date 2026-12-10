// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Managers.Pinget;
using Capio.Engine.Packages;
using Devolutions.Pinget.Core;

namespace Capio.Tests;

public class PingetMapperTests
{
    internal static ListMatch Row(
        string id, string name, string installed, string? available,
        string? source = "winget", string localId = @"ARP\Machine\X64\{11111111-2222-3333-4444-555555555555}") => new()
    {
        Id = id,
        Name = name,
        LocalId = localId,
        InstalledVersion = installed,
        AvailableVersion = available,
        SourceName = source,
    };

    [Fact]
    public void Update_row_becomes_an_update_keyed_by_manager_source_and_id()
    {
        var updates = PingetMapper.ToUpdates([Row("Mozilla.Firefox", "Mozilla Firefox (x64 en-US)", "120.0", "121.0.1")]);

        var update = Assert.Single(updates);
        Assert.Equal(new PackageKey("pinget", "winget", "Mozilla.Firefox"), update.Key);
        Assert.Equal("Mozilla Firefox (x64 en-US)", update.Installed.Name);
        Assert.Equal("120.0", update.Installed.InstalledVersion);
        Assert.Equal("121.0.1", update.AvailableVersion);
        Assert.Equal(@"ARP\Machine\X64\{11111111-2222-3333-4444-555555555555}", update.Installed.LocalId);
        Assert.Equal(MatchConfidence.Unchecked, update.Installed.Match);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Rows_without_an_available_version_are_not_updates(string? available)
    {
        Assert.Empty(PingetMapper.ToUpdates([Row("A.B", "A", "1.0", available)]));
    }

    [Fact]
    public void Rows_without_a_source_have_no_package_key_and_are_left_out()
    {
        Assert.Empty(PingetMapper.ToUpdates([Row("A.B", "A", "1.0", "2.0", source: null)]));
        Assert.Null(PingetMapper.ToInstalled(Row("A.B", "A", "1.0", null, source: "")));
    }

    [Fact]
    public void Uncorrelated_rows_whose_id_is_their_local_id_are_left_out()
    {
        const string local = @"ARP\Machine\X64\SomeTool";
        Assert.Null(PingetMapper.ToInstalled(Row(local, "Some Tool", "1.0", null, localId: local)));
    }

    [Theory]
    [InlineData(@"ARP\Machine\X64\Steam App 570", "Steam")]
    [InlineData(@"ARP\Machine\X86\Uplay Install 4553", "Ubisoft Connect")]
    [InlineData(@"ARP\Machine\X86\1207658924_is1", "GOG")]
    [InlineData(@"ARP\Machine\X64\Greenshot_is1", null)]
    [InlineData(@"ARP\Machine\X64\_is1", null)]
    [InlineData(@"MSIX\Microsoft.WinDbg_1.2610.1001.0_x64__8wekyb3d8bbwe", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Game_launcher_installs_are_recognised(string? localId, string? launcher)
    {
        Assert.Equal(launcher, PingetMapper.GetLauncher(localId));
    }

    [Fact]
    public void Games_installed_by_a_launcher_are_not_offered_as_updates()
    {
        var updates = PingetMapper.ToUpdates(
        [
            Row("Valve.SomeGame", "Some Game", "1.0", "2.0", localId: @"ARP\Machine\X64\Steam App 570"),
            Row("Greenshot.Greenshot", "Greenshot", "1.3.315", "1.3.328", localId: @"ARP\Machine\X64\Greenshot_is1"),
        ]);

        Assert.Equal("Greenshot.Greenshot", Assert.Single(updates).Key.Id);
    }

    [Fact]
    public void Same_id_with_different_letter_case_is_one_update()
    {
        var updates = PingetMapper.ToUpdates(
        [
            Row("Microsoft.PowerToys", "PowerToys", "0.97.2", "0.102"),
            Row("microsoft.powertoys", "PowerToys (Preview)", "0.90", "0.102"),
        ]);

        Assert.Single(updates);
    }

    [Fact]
    public void Same_name_but_different_ids_stay_two_updates()
    {
        // The id-not-name rule: two programs called "qBittorrent" from different packages are never merged.
        var updates = PingetMapper.ToUpdates(
        [
            Row("qBittorrent.qBittorrent", "qBittorrent", "5.0", "5.1", localId: @"ARP\Machine\X64\qBittorrent"),
            Row("c0re100.qBittorrent-Enhanced-Edition", "qBittorrent", "5.0", "5.1", localId: @"ARP\Machine\X86\qBittorrent"),
        ]);

        Assert.Equal(2, updates.Count);
    }

    [Fact]
    public void Updates_are_sorted_by_name()
    {
        var updates = PingetMapper.ToUpdates(
        [
            Row("Z.Z", "zebra", "1", "2"),
            Row("A.A", "Apple", "1", "2"),
            Row("M.M", "mango", "1", "2"),
        ]);

        Assert.Equal(["Apple", "mango", "zebra"], updates.Select(u => u.Installed.Name));
    }

    [Fact]
    public void A_blank_name_falls_back_to_the_id_and_blank_fields_become_null()
    {
        var installed = PingetMapper.ToInstalled(Row("Vendor.Tool", " ", "1.0", null) with { Publisher = " ", Scope = "Machine" });

        Assert.NotNull(installed);
        Assert.Equal("Vendor.Tool", installed.Name);
        Assert.Null(installed.Publisher);
        Assert.Equal("Machine", installed.Scope);
    }
}
