// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Text.Json;
using Capio.Cli;
using Capio.Engine.Holds;
using Capio.Engine.Managers;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Tests;

public class CliTests
{
    private static CommandLine Good(params string[] args)
    {
        var (line, error) = CommandLine.Parse(args);
        Assert.Null(error);
        return Assert.IsType<CommandLine>(line);
    }

    private static string Bad(params string[] args)
    {
        var (line, error) = CommandLine.Parse(args);
        Assert.Null(line);
        return Assert.IsType<string>(error);
    }

    [Theory]
    [InlineData(new[] { "updates" }, "Updates", false)]
    [InlineData(new[] { "upgrades", "--json" }, "Updates", true)]
    [InlineData(new[] { "--JSON", "list" }, "List", true)]
    [InlineData(new[] { "holds" }, "Holds", false)]
    [InlineData(new[] { "--help" }, "Help", false)]
    [InlineData(new[] { "updates", "/?" }, "Help", false)]
    [InlineData(new[] { "--version" }, "Version", false)]
    public void Good_command_lines_are_read(string[] args, string command, bool json)
    {
        CommandLine line = Good(args);
        Assert.Equal(command, line.Command.ToString());
        Assert.Equal(json, line.Json);
    }

    [Fact]
    public void Hold_reads_id_source_skip_and_until()
    {
        CommandLine always = Good("hold", "Jellyfin.Server");
        Assert.Equal(("Jellyfin.Server", "winget", false), (always.Target, always.Source, always.SourceGiven));

        CommandLine skip = Good("hold", "Docker.DockerDesktop", "--skip", "4.102.0", "--source", "msstore");
        Assert.Equal(("4.102.0", "msstore", true), (skip.SkipVersion, skip.Source, skip.SourceGiven));

        Assert.Equal(new DateOnly(2027, 1, 31), Good("hold", "Microsoft.Teams", "--until", "2027-01-31").Until);
    }

    [Fact]
    public void Search_joins_its_words_and_reads_count()
    {
        CommandLine line = Good("search", "visual", "studio", "code", "--count", "10");
        Assert.Equal("visual studio code", line.Target);
        Assert.Equal(10, line.Count);
        Assert.False(line.SourceGiven);
    }

    [Fact]
    public void Install_update_uninstall_read_their_options()
    {
        CommandLine install = Good("install", "Mozilla.Firefox", "--version", "121.0", "--accept-package-agreements", "--interactive");
        Assert.Equal((CapioCommand.Install, "Mozilla.Firefox", "121.0", true, true),
            (install.Command, install.Target, install.Version, install.AcceptAgreements, install.Interactive));

        CommandLine all = Good("upgrade", "--all", "--json");
        Assert.Equal((CapioCommand.Update, true, (string?)null, true), (all.Command, all.All, all.Target, all.Json));

        CommandLine remove = Good("remove", "jqlang.jq", "--source", "winget");
        Assert.Equal((CapioCommand.Uninstall, "jqlang.jq"), (remove.Command, remove.Target));
    }

    [Fact]
    public void Install_reads_list_and_choco()
    {
        CommandLine list = Good("install", "--list", "programs.tsv", "--accept-agreements", "--json");
        Assert.Equal(("programs.tsv", (string?)null, true), (list.ListFile, list.Target, list.AcceptAgreements));

        CommandLine both = Good("install", "Mozilla.Firefox", "--choco", "firefox");
        Assert.Equal(("Mozilla.Firefox", "firefox"), (both.Target, both.Choco));

        CommandLine chocoOnly = Good("install", "--choco", "sdio");
        Assert.Equal(((string?)null, "sdio"), (chocoOnly.Target, chocoOnly.Choco));
    }

    [Fact]
    public void Updates_reads_include_held()
    {
        Assert.True(Good("updates", "--include-held").IncludeHeld);
    }

    [Theory]
    [InlineData(new string[0], "No command given.")]
    [InlineData(new[] { "frobnicate" }, "Unknown command: frobnicate")]
    [InlineData(new[] { "updates", "--all" }, "updates does not take --all.")]
    [InlineData(new[] { "update", "A.A", "--all" }, "Give a package id or --all, not both.")]
    [InlineData(new[] { "update", "--all", "--source", "winget" }, "update --all does not take --source.")]
    [InlineData(new[] { "uninstall", "A.A", "--version", "1" }, "uninstall does not take --version.")]
    [InlineData(new[] { "install", "A.A", "--list", "p.tsv" }, "install --list takes the programs from the file: no id, --source, --version or --choco.")]
    [InlineData(new[] { "install" }, "install needs one package id (for example Mozilla.Firefox).")]
    [InlineData(new[] { "updates", "list" }, "Unexpected argument: list")]
    [InlineData(new[] { "list", "--include-held" }, "list does not take --include-held.")]
    [InlineData(new[] { "updates", "--source", "winget" }, "updates does not take --source.")]
    [InlineData(new[] { "hold" }, "hold needs one package id (for example Mozilla.Firefox).")]
    [InlineData(new[] { "hold", "A.A", "B.B" }, "hold needs one package id (for example Mozilla.Firefox).")]
    [InlineData(new[] { "hold", "A.A", "--skip" }, "--skip needs a value.")]
    [InlineData(new[] { "hold", "A.A", "--skip", "--json" }, "--skip needs a value.")]
    [InlineData(new[] { "hold", "A.A", "--until", "31.01.2027" }, "--until needs a date as yyyy-mm-dd, not 31.01.2027")]
    [InlineData(new[] { "hold", "A.A", "--skip", "1", "--until", "2027-01-01" }, "Give --skip or --until, not both.")]
    [InlineData(new[] { "search" }, "search needs words to look for.")]
    [InlineData(new[] { "search", "x", "--count", "0" }, "--count needs a whole number above 0, not 0")]
    [InlineData(new[] { "confirm" }, "confirm needs one package id (for example Mozilla.Firefox).")]
    public void Bad_command_lines_give_an_error(string[] args, string message)
    {
        Assert.Equal(message, Bad(args));
    }

    private static InstalledPackage Greenshot(MatchConfidence match = MatchConfidence.Confirmed, string? by = "index:ProductCode") => new()
    {
        Key = new PackageKey("pinget", "winget", "Greenshot.Greenshot"),
        Name = "Greenshot 1.3.315",
        InstalledVersion = "1.3.315",
        LocalId = @"ARP\Machine\X64\Greenshot_is1",
        Match = match,
        MatchedBy = by,
    };

    [Fact]
    public void Updates_json_has_schema_1_package_keys_and_the_match()
    {
        var result = new ScanResult<PackageUpdate>(
            [new PackageUpdate { Installed = Greenshot(), AvailableVersion = "1.3.328" }],
            ["pinget: a warning"]);

        using var json = JsonDocument.Parse(Output.ToJson(Output.UpdatesDocument(result)));
        var root = json.RootElement;

        Assert.Equal(1, root.GetProperty("schema").GetInt32());
        Assert.Equal("updates", root.GetProperty("command").GetString());
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.False(root.TryGetProperty("results", out _));
        Assert.False(root.TryGetProperty("holds", out _));
        var item = Assert.Single(root.GetProperty("items").EnumerateArray());
        Assert.Equal("pinget", item.GetProperty("manager").GetString());
        Assert.Equal("winget", item.GetProperty("source").GetString());
        Assert.Equal("Greenshot.Greenshot", item.GetProperty("id").GetString());
        Assert.Equal("1.3.315", item.GetProperty("installedVersion").GetString());
        Assert.Equal("1.3.328", item.GetProperty("availableVersion").GetString());
        Assert.Equal(@"ARP\Machine\X64\Greenshot_is1", item.GetProperty("localId").GetString());
        Assert.Equal("confirmed", item.GetProperty("match").GetString());
        Assert.Equal("index:ProductCode", item.GetProperty("matchedBy").GetString());
        Assert.False(item.TryGetProperty("publisher", out _));
        Assert.False(item.TryGetProperty("hold", out _));
        Assert.Equal("pinget: a warning", Assert.Single(root.GetProperty("warnings").EnumerateArray()).GetString());
    }

    [Fact]
    public void List_json_names_the_programs_another_manager_installed()
    {
        var result = new ScanResult<InstalledPackage>([], [])
        {
            Hidden = [new HiddenProgram(new PackageKey("pinget", "winget", "VideoLAN.VLC"), @"ARP\Machine\X64\VLC", new PackageKey("chocolatey", "chocolatey", "vlc"))],
        };

        using var json = JsonDocument.Parse(Output.ToJson(Output.ListDocument(result)));
        var h = Assert.Single(json.RootElement.GetProperty("hidden").EnumerateArray());

        Assert.Equal(("winget", "VideoLAN.VLC"), (h.GetProperty("source").GetString(), h.GetProperty("id").GetString()));
        Assert.Equal(("chocolatey", "vlc"), (h.GetProperty("claimedBySource").GetString(), h.GetProperty("claimedById").GetString()));
    }

    [Fact]
    public void A_held_update_carries_its_hold_in_json()
    {
        var hold = new Hold { Source = "winget", Id = "Greenshot.Greenshot", Kind = HoldKind.SkipVersion, Version = "1.3.328", Added = new DateOnly(2026, 12, 10) };
        var result = new ScanResult<PackageUpdate>([new PackageUpdate { Installed = Greenshot(), AvailableVersion = "1.3.328", HeldBy = hold }], []);

        using var json = JsonDocument.Parse(Output.ToJson(Output.UpdatesDocument(result)));
        var h = json.RootElement.GetProperty("items")[0].GetProperty("hold");

        Assert.Equal("skipVersion", h.GetProperty("kind").GetString());
        Assert.Equal("1.3.328", h.GetProperty("version").GetString());
        Assert.Equal("held back for version 1.3.328 only", h.GetProperty("text").GetString());
    }

    [Fact]
    public void A_failed_manager_makes_ok_false()
    {
        var result = new ScanResult<PackageUpdate>([], ["pinget: boom"]) { FailedManagers = ["pinget"] };
        using var json = JsonDocument.Parse(Output.ToJson(Output.UpdatesDocument(result)));
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Name_only_matches_show_check_in_the_table()
    {
        var items = new[]
        {
            JsonPackageOut.From(Greenshot(MatchConfidence.NameOnly, "name"), "1.3.328"),
            JsonPackageOut.From(Greenshot() with { Key = new PackageKey("pinget", "winget", "B.B") }, "2"),
        };

        string[] lines = Output.UpdatesTable(items, withHolds: false).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.EndsWith("Match", lines[0]);
        Assert.EndsWith("check", lines[2]);
        Assert.DoesNotContain("check", lines[3]);
    }

    [Fact]
    public void Table_cuts_long_names_and_lines_up_columns()
    {
        string[] lines = Output.Table(["Name", "Id"], [[new string('n', 60), "A.A"]])
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.EndsWith("…", lines[2][..40]);
        Assert.Equal(lines[0].IndexOf("Id", StringComparison.Ordinal), lines[2].IndexOf("A.A", StringComparison.Ordinal));
    }

    private static OperationResult Result(OperationOutcome outcome) => new()
    {
        Kind = OperationKind.Install, Source = "winget", Id = "A.A", Outcome = outcome, Message = "x",
    };

    [Fact]
    public void A_refused_install_list_is_not_ok_but_a_refused_update_all_is()
    {
        OperationResult[] results = [Result(OperationOutcome.Done), Result(OperationOutcome.Refused)];

        Assert.False(Output.OperationsDocument("install", results).Ok);
        Assert.True(Output.OperationsDocument("update", results, refusedIsOk: true).Ok);
        Assert.False(Output.OperationsDocument("update", [Result(OperationOutcome.Failed)], refusedIsOk: true).Ok);
    }

    [Fact]
    public void Confirm_reports_only_the_programs_it_could_store_and_fails_when_it_stored_none()
    {
        PackageKey key = new("pinget", "winget", "A.A");
        InstalledPackage withId = new() { Key = key, Name = "A one", InstalledVersion = "1", LocalId = @"ARP\Machine\X64\One", Match = MatchConfidence.NameOnly, MatchedBy = "name" };
        InstalledPackage noId = withId with { Name = "A two", LocalId = "" };

        JsonDocumentOut mixed = Output.ConfirmDocument("winget", "A.A", [withId, noId]);
        Assert.True(mixed.Ok);
        Assert.Contains("A one", mixed.Message);
        Assert.Contains("Not confirmed", mixed.Message);
        Assert.Equal(["confirmed", "nameOnly"], mixed.Items!.Select(i => i.Match));

        JsonDocumentOut none = Output.ConfirmDocument("winget", "A.A", [noId]);
        Assert.False(none.Ok);
        Assert.Contains("A two", none.Error);
    }

    [Fact]
    public void Search_and_holds_documents_use_their_own_lists()
    {
        var search = Output.SearchDocument(new ScanResult<CatalogPackage>(
            [new CatalogPackage { Key = new PackageKey("pinget", "winget", "7zip.7zip"), Name = "7-Zip", Version = "26.06" }], []));
        using (var json = JsonDocument.Parse(Output.ToJson(search)))
        {
            Assert.False(json.RootElement.TryGetProperty("items", out _));
            Assert.Equal("7zip.7zip", json.RootElement.GetProperty("results")[0].GetProperty("id").GetString());
        }

        var holds = Output.HoldsDocument("holds", [new Hold { Source = "winget", Id = "A.A", Kind = HoldKind.Until, Until = new DateOnly(2027, 1, 31) }]);
        using (var json = JsonDocument.Parse(Output.ToJson(holds)))
        {
            var h = json.RootElement.GetProperty("holds")[0];
            Assert.Equal("until", h.GetProperty("kind").GetString());
            Assert.Equal("2027-01-31", h.GetProperty("until").GetString());
            Assert.Equal("held back until 2027-01-31", h.GetProperty("text").GetString());
        }
    }
}
