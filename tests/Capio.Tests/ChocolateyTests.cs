// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine;
using Capio.Engine.Holds;
using Capio.Engine.Managers;
using Capio.Engine.Managers.Chocolatey;
using Capio.Engine.Managers.WinGet;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Tests;

public sealed class ChocolateyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "capio-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    // Output as choco 2.8.0 printed it on the test PC (not elevated: the retry noise comes first).
    private const string ListOutput = """
        This is try 1/3. Retrying after 300 milliseconds.
         Error converted to warning:
         Access to the path 'C:\ProgramData\chocolatey\choco.exe.old' is denied.
        Maximum tries of 3 reached. Throwing error.
        7zip|26.6.0
        7zip.install|26.6.0
        Firefox|162.0.0
        paint.net|5.1.12
        """;

    private const string OutdatedOutput = """
        choco-upgrade-all-at|0.1.0|0.1.0|false
        docker-desktop|4.94.0|4.101.0|true
        Everything|1.4.11028|1.4.11032|false
        paint.net|5.1.12|5.2.1|false
        Did you know Pro / Business automatically syncs with Programs and Features?|x|y|false
        """;

    private const string Snapshot = """
        <?xml version="1.0" encoding="utf-8"?>
        <registrySnapshot>
          <keys>
            <key displayName="Mozilla Firefox (x64 en-US)">
              <RegistryView>Registry64</RegistryView>
              <KeyPath>HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Mozilla Firefox</KeyPath>
            </key>
            <key displayName="Mozilla Maintenance Service">
              <KeyPath>HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MozillaMaintenanceService</KeyPath>
            </key>
            <key displayName="Per user">
              <KeyPath>HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\SomeUserApp</KeyPath>
            </key>
            <key displayName="Not an uninstall key">
              <KeyPath>HKEY_LOCAL_MACHINE\SOFTWARE\Mozilla</KeyPath>
            </key>
          </keys>
        </registrySnapshot>
        """;

    // ── Parsing and command lines ──

    [Fact]
    public void Installed_rows_skip_noise_and_are_confirmed()
    {
        List<InstalledPackage> rows = ChocolateyManager.ParseInstalled(ListOutput);

        Assert.Equal(["7zip", "7zip.install", "Firefox", "paint.net"], rows.Select(r => r.Key.Id));
        InstalledPackage firefox = rows[2];
        Assert.Equal(("chocolatey", "chocolatey", "162.0.0", @"Chocolatey\Firefox"),
            (firefox.Key.Manager, firefox.Key.Source, firefox.InstalledVersion, firefox.LocalId));
        Assert.Equal((MatchConfidence.Confirmed, "chocolatey"), (firefox.Match, firefox.MatchedBy));
    }

    [Fact]
    public void Outdated_skips_same_versions_and_noise_and_reports_pinned()
    {
        var (updates, pinned) = ChocolateyManager.ParseOutdated(OutdatedOutput);

        Assert.Equal([("Everything", "1.4.11032"), ("paint.net", "5.2.1")], updates.Select(u => (u.Key.Id, u.AvailableVersion)));
        Assert.Equal(["docker-desktop"], pinned);
    }

    [Fact]
    public void Snapshot_gives_scope_and_uninstall_key()
    {
        Assert.Equal([@"Machine\Mozilla Firefox", @"Machine\MozillaMaintenanceService", @"User\SomeUserApp"],
            ChocolateyManager.ReadSnapshot(Snapshot));
    }

    [Theory]
    [InlineData(@"ARP\Machine\X64\Mozilla Firefox", @"Machine\Mozilla Firefox")]
    [InlineData(@"ARP\User\X86\SomeUserApp", @"User\SomeUserApp")]
    [InlineData(@"MSIX\Claude_1_x64__pzs8sxrjxfjjc", null)]
    [InlineData(@"Chocolatey\Firefox", null)]
    public void Pinget_local_ids_in_claimed_form(string localId, string? expected)
    {
        Assert.Equal(expected, ChocolateyManager.ClaimForm(localId));
    }

    [Fact]
    public void Snapshot_file_prefers_the_installed_version_and_never_takes_the_install_package()
    {
        string root = Path.Combine(_dir, ".chocolatey");
        string Make(string folder)
        {
            Directory.CreateDirectory(Path.Combine(root, folder));
            string file = Path.Combine(root, folder, ".registry");
            File.WriteAllText(file, Snapshot);
            return file;
        }
        string old = Make("7zip.25.1.0");
        string install = Make("7zip.install.26.6.0");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        Directory.CreateDirectory(Path.Combine(root, "7zip.26.6.0")); // installed version, no snapshot

        Assert.Equal(old, ChocolateyManager.SnapshotFile(_dir, "7zip", "26.6.0"));
        Assert.Equal(install, ChocolateyManager.SnapshotFile(_dir, "7zip.install", "26.6.0"));
        Assert.Null(ChocolateyManager.SnapshotFile(_dir, "Firefox", "162.0.0"));
    }

    [Fact]
    public void Command_lines()
    {
        Assert.Equal(["install", "firefox", "-y", "--no-progress", "-r", "--no-color", "--version=121.0", "--allow-downgrade"],
            ChocolateyManager.InstallArguments("firefox", "121.0", new ActionOptions()));
        Assert.Equal(["upgrade", "firefox", "-y", "--no-progress", "-r", "--no-color", "--notsilent"],
            ChocolateyManager.UpdateArguments("firefox", new ActionOptions { Interactive = true }));
        Assert.Equal(["search", "fire fox", "-r", "--no-color", "--order-by=Popularity", "--page-size=100"],
            ChocolateyManager.SearchArguments("fire fox", 500));
        Assert.Equal(["uninstall", "firefox", "-y", "-r", "--no-color"],
            ChocolateyManager.UninstallArguments("firefox", new ActionOptions()));
    }

    [Theory]
    [InlineData(0, "Chocolatey upgraded 1/1 packages.", true, true, false)]
    [InlineData(0, "Chocolatey upgraded 0/1 packages.", false, true, true)]
    [InlineData(2, "", false, true, true)]
    [InlineData(3010, "", true, true, false)]
    [InlineData(1, "Chocolatey upgraded 0/1 packages. 1 packages failed.", true, false, false)]
    public void Exit_codes_are_read(int exitCode, string output, bool started, bool success, bool noOp)
    {
        ActionResult r = ChocolateyManager.ToActionResult(exitCode, output);
        Assert.Equal((started, success, noOp), (r.Started, r.Success, r.NoOp));
    }

    private sealed class Runner(Func<IReadOnlyList<string>, (int, string)> answer) : IProcessRunner
    {
        public List<IReadOnlyList<string>> Runs { get; } = [];

        public Task<(int ExitCode, string Output)> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct)
        {
            Runs.Add(arguments);
            return Task.FromResult(answer(arguments));
        }
    }

    [Fact]
    public async Task Without_choco_nothing_is_listed_and_actions_do_not_start()
    {
        var choco = new ChocolateyManager(new Runner(_ => (0, "")), () => null, () => true, null);

        Assert.Empty((await choco.ListInstalledAsync()).Items);
        Assert.Empty(await choco.ClaimedProgramsAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => choco.InstallAsync("chocolatey", "firefox", null, new ActionOptions()));
    }

    [Fact]
    public async Task Not_elevated_means_not_started_and_choco_is_not_run()
    {
        var runner = new Runner(_ => (0, ""));
        var choco = new ChocolateyManager(runner, () => @"C:\choco.exe", () => false, null);

        await Assert.ThrowsAsync<NeedsAdministratorException>(() => choco.InstallAsync("chocolatey", "firefox", null, new ActionOptions()));
        Assert.Empty(runner.Runs);

        var engine = new ProgramsEngine([], new StateStore(_dir), installers: [choco]);
        var result = await engine.InstallAsync(new ProgramEntry { Choco = "firefox" });
        using var json = System.Text.Json.JsonDocument.Parse(Capio.Cli.Output.ToJson(Capio.Cli.Output.OperationsDocument("install", [result])));
        Assert.True(json.RootElement.GetProperty("operations")[0].GetProperty("needsAdministrator").GetBoolean());
    }

    [Fact]
    public async Task Claims_come_from_the_installed_versions_snapshot()
    {
        Directory.CreateDirectory(Path.Combine(_dir, ".chocolatey", "Firefox.162.0.0"));
        File.WriteAllText(Path.Combine(_dir, ".chocolatey", "Firefox.162.0.0", ".registry"), Snapshot);
        var choco = new ChocolateyManager(new Runner(_ => (0, ListOutput)), () => @"C:\choco.exe", () => true, _dir);

        IReadOnlyDictionary<string, PackageKey> claimed = await choco.ClaimedProgramsAsync();

        Assert.Equal("Firefox", claimed[@"machine\mozilla firefox"].Id);
        Assert.Equal(3, claimed.Count);
    }

    [Fact]
    public async Task A_failed_listing_throws()
    {
        var choco = new ChocolateyManager(new Runner(_ => (1, "boom")), () => @"C:\choco.exe", () => true, null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => choco.FindUpdatesAsync());
    }

    // ── The engine with Chocolatey ──

    /// <summary>A manager with fixed rows; with claims when it plays Chocolatey.</summary>
    private sealed class Rows(string name, IReadOnlyDictionary<string, PackageKey>? claims = null) : IPackageManager, IClaimsPrograms
    {
        public List<InstalledPackage> Installed { get; } = [];
        public List<PackageUpdate> Updates { get; } = [];
        public string Name => name;

        public Task<ScanResult<InstalledPackage>> ListInstalledAsync(CancellationToken ct = default) =>
            Task.FromResult(new ScanResult<InstalledPackage>([.. Installed], []));

        public Task<ScanResult<PackageUpdate>> FindUpdatesAsync(CancellationToken ct = default) =>
            Task.FromResult(new ScanResult<PackageUpdate>([.. Updates], []));

        public Task<ScanResult<CatalogPackage>> SearchAsync(string q, int? c = null, string? s = null, CancellationToken ct = default) =>
            Task.FromResult(ScanResult<CatalogPackage>.Empty);

        public Task<IReadOnlyDictionary<string, PackageKey>> ClaimedProgramsAsync(CancellationToken ct = default) =>
            Task.FromResult(claims ?? new Dictionary<string, PackageKey>());
    }

    private sealed class Installer(string name, Func<string, bool> handles, Action<string>? effect = null, bool throws = false) : IPackageInstaller
    {
        public List<string> Calls { get; } = [];
        public string Name => name;
        public bool Handles(string source) => handles(source);

        public Task<ActionResult> InstallAsync(string source, string id, string? version, ActionOptions options, CancellationToken ct = default)
        {
            Calls.Add($"install {source}/{id}");
            if (throws)
                throw new InvalidOperationException($"{name} could not start");
            effect?.Invoke(id);
            return Task.FromResult(new ActionResult { Started = true, Success = true, ExitCode = 0 });
        }

        public Task<ActionResult> UpdateAsync(InstalledPackage installed, ActionOptions options, CancellationToken ct = default) =>
            InstallAsync(installed.Key.Source, installed.Key.Id, null, options, ct);

        public Task<ActionResult> UninstallAsync(InstalledPackage installed, ActionOptions options, CancellationToken ct = default) =>
            InstallAsync(installed.Key.Source, installed.Key.Id, null, options, ct);
    }

    private static InstalledPackage Winget(string id, string localId, MatchConfidence match = MatchConfidence.NameOnly) => new()
    {
        Key = new PackageKey("pinget", "winget", id),
        Name = id,
        InstalledVersion = "1.0",
        LocalId = localId,
        Match = match,
    };

    private static InstalledPackage Choco(string id) => ChocolateyManager.ParseInstalled($"{id}|1.0")[0];

    private static readonly Dictionary<string, PackageKey> FirefoxClaim = new(StringComparer.OrdinalIgnoreCase)
    {
        [@"Machine\Mozilla Firefox"] = new PackageKey("chocolatey", "chocolatey", "Firefox"),
    };

    [Fact]
    public async Task A_program_chocolatey_installed_is_listed_and_updated_under_chocolatey_only()
    {
        Rows pinget = new("pinget"), choco = new("chocolatey", FirefoxClaim);
        pinget.Installed.Add(Winget("Mozilla.Firefox", @"ARP\Machine\X64\Mozilla Firefox"));
        pinget.Installed.Add(Winget("Other.App", @"ARP\Machine\X64\Other", MatchConfidence.Confirmed));
        pinget.Updates.Add(new PackageUpdate { Installed = pinget.Installed[0], AvailableVersion = "2.0" });
        choco.Installed.Add(Choco("Firefox"));
        using var engine = new ProgramsEngine([pinget, choco], new StateStore(_dir), installers: []);

        ScanResult<InstalledPackage> list = await engine.ListInstalledAsync();
        Assert.Equal(["Firefox", "Other.App"], list.Items.Select(p => p.Key.Id));
        HiddenProgram hidden = Assert.Single(list.Hidden);
        Assert.Equal(("Mozilla.Firefox", "Firefox"), (hidden.Key.Id, hidden.ClaimedBy.Id));

        Assert.Empty((await engine.FindUpdatesAsync()).Items);
    }

    [Fact]
    public async Task Update_or_install_of_the_hidden_winget_package_points_to_chocolatey()
    {
        Rows pinget = new("pinget"), choco = new("chocolatey", FirefoxClaim);
        pinget.Installed.Add(Winget("Mozilla.Firefox", @"ARP\Machine\X64\Mozilla Firefox"));
        choco.Installed.Add(Choco("Firefox"));
        Installer pingetInstaller = new("pinget", s => s != "chocolatey");
        using var engine = new ProgramsEngine([pinget, choco], new StateStore(_dir), installers: [pingetInstaller]);

        OperationResult update = await engine.UpdateAsync("winget", "Mozilla.Firefox");
        OperationResult install = await engine.InstallAsync("winget", "Mozilla.Firefox");

        Assert.Equal(OperationOutcome.Refused, update.Outcome);
        Assert.Contains("chocolatey/Firefox", update.Message);
        Assert.Equal(OperationOutcome.NothingToDo, install.Outcome);
        Assert.Contains("through chocolatey as Firefox", install.Message);
        Assert.Empty(pingetInstaller.Calls);
    }

    [Fact]
    public async Task Chocolatey_is_the_last_route_only_when_no_winget_route_could_start()
    {
        Rows pinget = new("pinget"), choco = new("chocolatey");
        Installer p = new("pinget", s => s != "chocolatey", throws: true);
        Installer w = new("winget", s => s == "winget", throws: true);
        Installer c = new("chocolatey", s => s == "chocolatey", id => choco.Installed.Add(Choco(id)));
        using var engine = new ProgramsEngine([pinget, choco], new StateStore(_dir), installers: [p, w, c]);

        OperationResult r = await engine.InstallAsync(new ProgramEntry { Id = "Mozilla.Firefox", Choco = "firefox" });

        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.Equal(("chocolatey", "firefox", "chocolatey"), (r.Source, r.Id, r.DoneBy));
        Assert.Equal(["install winget/Mozilla.Firefox"], p.Calls);
        Assert.Equal(["install chocolatey/firefox"], c.Calls);
        Assert.Contains(r.Log, l => l.Contains("Trying Chocolatey"));
    }

    [Fact]
    public async Task Chocolatey_is_not_tried_after_a_winget_installer_ran()
    {
        Rows pinget = new("pinget"), choco = new("chocolatey");
        Installer p = new("pinget", s => s != "chocolatey");
        Installer c = new("chocolatey", s => s == "chocolatey");
        using var engine = new ProgramsEngine([pinget, choco], new StateStore(_dir), installers: [p, c]);

        OperationResult r = await engine.InstallAsync(new ProgramEntry { Id = "Mozilla.Firefox", Choco = "firefox" });

        Assert.Equal("pinget", r.DoneBy);
        Assert.Empty(c.Calls);
    }

    [Fact]
    public async Task A_list_installs_in_order_and_skips_what_is_there()
    {
        Rows pinget = new("pinget"), choco = new("chocolatey");
        choco.Installed.Add(Choco("7zip"));
        Installer p = new("pinget", s => s != "chocolatey", id => pinget.Installed.Add(Winget(id, @"ARP\Machine\X64\" + id, MatchConfidence.Confirmed)));
        Installer c = new("chocolatey", s => s == "chocolatey", id => choco.Installed.Add(Choco(id)));
        using var engine = new ProgramsEngine([pinget, choco], new StateStore(_dir), installers: [p, c]);
        IReadOnlyList<ProgramEntry> list = ProgramList.Parse([
            "# id\tsource\tchoco\tcategories\tname\tnote",
            "7zip.7zip\twinget\t7zip\tUtility;Archiving\t7-Zip",
            "Mozilla.Firefox\twinget\tfirefox\tNetwork;WebBrowser\tFirefox",
            "\t\tsdio\tSystem\tSnappy Driver Installer",
        ]);

        IReadOnlyList<OperationResult> results = await engine.InstallListAsync(list);

        Assert.Equal(
            [("chocolatey/7zip", OperationOutcome.NothingToDo), ("winget/Mozilla.Firefox", OperationOutcome.Done), ("chocolatey/sdio", OperationOutcome.Done)],
            results.Select(r => ($"{r.Source}/{r.Id}", r.Outcome)));
        Assert.Equal(["install winget/Mozilla.Firefox"], p.Calls);
        Assert.Equal(["install chocolatey/sdio"], c.Calls);
    }

    // ── Program lists ──

    [Fact]
    public void Program_list_reads_columns_and_skips_comments_header_and_blank_lines()
    {
        IReadOnlyList<ProgramEntry> list = ProgramList.Parse([
            "id\tsource\tchoco",
            "# a comment",
            "",
            "Mozilla.Firefox\twinget\tfirefox\tNetwork;WebBrowser\tFirefox\tthe browser",
            "7zip.7zip",
            "\t\tsdio",
        ]);

        Assert.Equal(3, list.Count);
        Assert.Equal(("Mozilla.Firefox", "winget", "firefox", "Firefox", "the browser", 4),
            (list[0].Id, list[0].Source, list[0].Choco, list[0].Name, list[0].Note, list[0].Line));
        Assert.Equal(["Network", "WebBrowser"], list[0].Categories);
        Assert.Equal(("7zip.7zip", "winget", (string?)null), (list[1].Id, list[1].Source, list[1].Choco));
        Assert.Equal(((string?)null, "sdio"), (list[2].Id, list[2].Choco));
    }

    [Fact]
    public void Program_list_reads_stamps_in_any_case_once_each()
    {
        IReadOnlyList<ProgramEntry> list = ProgramList.Parse([
            "Mozilla.Firefox	winget	firefox	Network;WebBrowser	Firefox		Choice; classic;choice;NEW;Paid",
            "7zip.7zip	winget	7zip	Utility	7-Zip	note",
        ]);

        Assert.Equal(["choice", "classic", "new", "paid"], list[0].Stamps);
        Assert.Empty(list[1].Stamps);
    }

    [Fact]
    public void Program_list_unknown_stamp_is_an_error()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ProgramList.Parse(["7zip.7zip	winget	7zip	Utility	7-Zip		clasic"]));
        Assert.Contains("Line 1", ex.Message);
        Assert.Contains("clasic", ex.Message);
    }

    [Fact]
    public void Program_list_line_without_any_id_is_an_error()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ProgramList.Parse(["7zip.7zip", "\twinget\t\tUtility"]));
        Assert.Contains("Line 2", ex.Message);
    }
}
