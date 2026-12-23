// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine;
using Capio.Engine.Holds;
using Capio.Engine.Managers;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Tests;

public sealed class OperationsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "capio-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    /// <summary>A pretend PC: what is installed, what the catalogue offers. Installers change it.</summary>
    private sealed class FakePc : IPackageManager
    {
        public List<InstalledPackage> Installed { get; } = [];
        public Dictionary<string, string> Latest { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "pinget";

        public Task<ScanResult<InstalledPackage>> ListInstalledAsync(CancellationToken ct = default) =>
            Task.FromResult(new ScanResult<InstalledPackage>([.. Installed], []));

        public Task<ScanResult<PackageUpdate>> FindUpdatesAsync(CancellationToken ct = default) =>
            Task.FromResult(new ScanResult<PackageUpdate>(
                Installed
                    .Where(p => Latest.TryGetValue(p.Key.Id, out string? v) && v != p.InstalledVersion)
                    .Select(p => new PackageUpdate { Installed = p, AvailableVersion = Latest[p.Key.Id] })
                    .ToList(),
                []));

        public Task<ScanResult<CatalogPackage>> SearchAsync(string q, int? c = null, string? s = null, CancellationToken ct = default) =>
            Task.FromResult(ScanResult<CatalogPackage>.Empty);
    }

    /// <summary>An installer that either throws (never started), or runs and applies <see cref="Effect"/> to the pretend PC.</summary>
    private sealed class FakeInstaller(string name) : IPackageInstaller
    {
        public string Name => name;
        public Exception? Throws { get; set; }
        public ActionResult Result { get; set; } = new() { Started = true, Success = true, ExitCode = 0 };
        public Action? Effect { get; set; }
        public List<string> Calls { get; } = [];

        public bool Handles(string source) => source is "winget" or "msstore";

        private Task<ActionResult> Run(string call)
        {
            Calls.Add(call);
            if (Throws is not null)
                throw Throws;
            if (Result.Started && Result.Success)
                Effect?.Invoke();
            return Task.FromResult(Result);
        }

        public Task<ActionResult> InstallAsync(string source, string id, string? version, ActionOptions options, CancellationToken ct = default) =>
            Run($"install {source}/{id}" + (version is null ? "" : $" {version}") + (options.AcceptPackageAgreements ? " +agreements" : ""));

        public Task<ActionResult> UpdateAsync(InstalledPackage installed, ActionOptions options, CancellationToken ct = default) =>
            Run($"update {installed.Key.Source}/{installed.Key.Id} {installed.LocalId}");

        public Task<ActionResult> UninstallAsync(InstalledPackage installed, ActionOptions options, CancellationToken ct = default) =>
            Run($"uninstall {installed.Key.Source}/{installed.Key.Id} {installed.LocalId}");
    }

    private static InstalledPackage P(string id, string version, string localId, MatchConfidence match = MatchConfidence.Confirmed) => new()
    {
        Key = new PackageKey("pinget", "winget", id),
        Name = id.Split('.')[^1],
        InstalledVersion = version,
        LocalId = localId,
        Match = match,
        MatchedBy = match == MatchConfidence.Confirmed ? "index:ProductCode" : "name",
    };

    private (ProgramsEngine Engine, FakePc Pc, FakeInstaller Pinget, FakeInstaller Winget) Setup()
    {
        FakePc pc = new();
        FakeInstaller pinget = new("pinget"), winget = new("winget");
        return (new ProgramsEngine([pc], new StateStore(_dir), installers: [pinget, winget]), pc, pinget, winget);
    }

    private static void Replace(FakePc pc, InstalledPackage from, InstalledPackage to)
    {
        pc.Installed.Remove(from);
        pc.Installed.Add(to);
    }

    // ── Update ──

    [Fact]
    public async Task An_update_is_done_when_the_same_package_reports_the_new_version()
    {
        var (engine, pc, pinget, winget) = Setup();
        var greenshot = P("Greenshot.Greenshot", "1.3.315", @"ARP\Machine\X64\Greenshot_is1");
        pc.Installed.Add(greenshot);
        pc.Latest["Greenshot.Greenshot"] = "1.3.328";
        pinget.Effect = () => Replace(pc, greenshot, greenshot with { InstalledVersion = "1.3.328" });

        var r = await engine.UpdateAsync("winget", "greenshot.greenshot");

        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.Equal(("1.3.315", "1.3.328", "pinget"), (r.FromVersion, r.ToVersion, r.DoneBy));
        Assert.Equal([@"update winget/Greenshot.Greenshot ARP\Machine\X64\Greenshot_is1"], pinget.Calls);
        Assert.Empty(winget.Calls);
    }

    [Fact]
    public async Task An_msi_update_with_a_new_product_code_still_counts()
    {
        // MSI product codes change with every version: the uninstall key changes, the package stays.
        var (engine, pc, pinget, _) = Setup();
        var adguard = P("AdGuard.AdGuard", "8.0.5584.0", @"ARP\Machine\X86\{OLD}");
        pc.Installed.Add(adguard);
        pc.Latest["AdGuard.AdGuard"] = "8.0.5604";
        pinget.Effect = () => Replace(pc, adguard, P("AdGuard.AdGuard", "8.0.5604", @"ARP\Machine\X86\{NEW}"));

        var r = await engine.UpdateAsync("winget", "AdGuard.AdGuard");

        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.Equal("8.0.5604", r.ToVersion);
    }

    [Fact]
    public async Task An_update_that_uninstalled_the_program_is_a_failure()
    {
        var (engine, pc, pinget, _) = Setup();
        var app = P("Vendor.App", "1.0", @"ARP\Machine\X64\App");
        pc.Installed.Add(app);
        pc.Latest["Vendor.App"] = "2.0";
        pinget.Effect = () => pc.Installed.Remove(app);

        var r = await engine.UpdateAsync("winget", "Vendor.App");

        Assert.Equal(OperationOutcome.Failed, r.Outcome);
        Assert.Contains("Possibly the update uninstalled it", r.Message);
    }

    [Fact]
    public async Task An_update_that_swapped_the_program_for_another_package_is_a_failure()
    {
        var (engine, pc, pinget, _) = Setup();
        var app = P("Vendor.App", "1.0", @"ARP\Machine\X64\App");
        pc.Installed.Add(app);
        pc.Latest["Vendor.App"] = "2.0";
        pinget.Effect = () => Replace(pc, app, P("Other.SameName", "2.0", @"ARP\Machine\X64\App"));

        var r = await engine.UpdateAsync("winget", "Vendor.App");

        Assert.Equal(OperationOutcome.Failed, r.Outcome);
        Assert.Contains("belongs to winget/Other.SameName", r.Message);
    }

    [Fact]
    public async Task An_update_that_changed_nothing_is_a_failure_unless_a_restart_is_pending()
    {
        var (engine, pc, pinget, _) = Setup();
        pc.Installed.Add(P("Vendor.App", "1.0", @"ARP\Machine\X64\App"));
        pc.Latest["Vendor.App"] = "2.0";

        Assert.Equal(OperationOutcome.Failed, (await engine.UpdateAsync("winget", "Vendor.App")).Outcome);

        pinget.Result = new ActionResult { Started = true, Success = true, ExitCode = 3010, RebootRequired = true };
        var r = await engine.UpdateAsync("winget", "Vendor.App");
        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.True(r.RebootRequired);
    }

    [Fact]
    public async Task Winget_is_tried_only_when_pinget_could_not_start()
    {
        var (engine, pc, pinget, winget) = Setup();
        var app = P("Vendor.App", "1.0", @"ARP\Machine\X64\App");
        pc.Installed.Add(app);
        pc.Latest["Vendor.App"] = "2.0";
        pinget.Throws = new System.ComponentModel.Win32Exception(740, "The requested operation requires elevation.");
        winget.Effect = () => Replace(pc, app, app with { InstalledVersion = "2.0" });

        var r = await engine.UpdateAsync("winget", "Vendor.App");

        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.Equal("winget", r.DoneBy);
        Assert.Contains(r.Log, l => l.StartsWith("pinget: could not start") && l.Contains("elevation"));
    }

    [Fact]
    public async Task A_failed_installer_is_not_run_again_by_winget()
    {
        var (engine, pc, pinget, winget) = Setup();
        pc.Installed.Add(P("Vendor.App", "1.0", @"ARP\Machine\X64\App"));
        pc.Latest["Vendor.App"] = "2.0";
        pinget.Result = new ActionResult { Started = true, Success = false, ExitCode = 1603 };

        var r = await engine.UpdateAsync("winget", "Vendor.App");

        Assert.Equal(OperationOutcome.Failed, r.Outcome);
        Assert.Equal(1603, r.ExitCode);
        Assert.Empty(winget.Calls);
    }

    [Fact]
    public async Task When_no_manager_can_start_the_errors_are_reported()
    {
        var (engine, pc, pinget, winget) = Setup();
        pc.Installed.Add(P("Vendor.App", "1.0", @"ARP\Machine\X64\App"));
        pc.Latest["Vendor.App"] = "2.0";
        pinget.Throws = new InvalidOperationException("No applicable installer found");
        winget.Throws = new InvalidOperationException("winget.exe was not found on this PC.");

        var r = await engine.UpdateAsync("winget", "Vendor.App");

        Assert.Equal(OperationOutcome.Failed, r.Outcome);
        Assert.Contains("No applicable installer found", r.Message);
        Assert.Contains("winget.exe was not found", r.Message);
    }

    [Fact]
    public async Task Name_only_and_held_programs_are_not_updated()
    {
        var (engine, pc, pinget, _) = Setup();
        pc.Installed.Add(P("Docker.DockerDesktop", "4.94.0", @"ARP\Machine\X64\{D}", MatchConfidence.NameOnly));
        pc.Installed.Add(P("Jellyfin.Server", "10.10.2", @"ARP\Machine\X86\JellyfinServer"));
        pc.Latest["Docker.DockerDesktop"] = "4.102.0";
        pc.Latest["Jellyfin.Server"] = "12.4";
        engine.State.SetHold(new Hold { Source = "winget", Id = "Jellyfin.Server", Kind = HoldKind.Always });

        var docker = await engine.UpdateAsync("winget", "Docker.DockerDesktop");
        var jellyfin = await engine.UpdateAsync("winget", "Jellyfin.Server");

        Assert.Equal(OperationOutcome.Refused, docker.Outcome);
        Assert.Contains("Only the name links", docker.Message);
        Assert.Equal(OperationOutcome.Refused, jellyfin.Outcome);
        Assert.Contains("held back", jellyfin.Message);
        Assert.Empty(pinget.Calls);
    }

    [Fact]
    public async Task A_confirmed_name_only_match_can_be_updated()
    {
        var (engine, pc, pinget, _) = Setup();
        var docker = P("Docker.DockerDesktop", "4.94.0", @"ARP\Machine\X64\{D}", MatchConfidence.NameOnly);
        pc.Installed.Add(docker);
        pc.Latest["Docker.DockerDesktop"] = "4.102.0";
        engine.State.Confirm(new MatchConfirmation { Source = "winget", Id = "Docker.DockerDesktop", LocalId = docker.LocalId });
        pinget.Effect = () => Replace(pc, docker, docker with { InstalledVersion = "4.102.0" });

        Assert.Equal(OperationOutcome.Done, (await engine.UpdateAsync("winget", "Docker.DockerDesktop")).Outcome);
    }

    [Fact]
    public async Task Update_of_an_up_to_date_or_missing_program()
    {
        var (engine, pc, pinget, _) = Setup();
        pc.Installed.Add(P("Vendor.App", "2.0", @"ARP\Machine\X64\App"));

        Assert.Equal(OperationOutcome.NothingToDo, (await engine.UpdateAsync("winget", "Vendor.App")).Outcome);
        Assert.Equal(OperationOutcome.Refused, (await engine.UpdateAsync("winget", "Not.Installed")).Outcome);
        Assert.Empty(pinget.Calls);
    }

    [Fact]
    public async Task Update_all_skips_held_and_refuses_name_only()
    {
        var (engine, pc, pinget, _) = Setup();
        var a = P("A.A", "1", @"ARP\Machine\X64\A");
        pc.Installed.AddRange([a, P("B.B", "1", @"ARP\Machine\X64\B", MatchConfidence.NameOnly), P("C.C", "1", @"ARP\Machine\X64\C")]);
        pc.Latest["A.A"] = pc.Latest["B.B"] = pc.Latest["C.C"] = "2";
        engine.State.SetHold(new Hold { Source = "winget", Id = "C.C", Kind = HoldKind.Always });
        pinget.Effect = () => Replace(pc, a, a with { InstalledVersion = "2" });

        var results = await engine.UpdateAllAsync();

        Assert.Equal([("A.A", OperationOutcome.Done), ("B.B", OperationOutcome.Refused)], results.Select(r => (r.Id, r.Outcome)));
        Assert.Equal([@"update winget/A.A ARP\Machine\X64\A"], pinget.Calls);
    }

    // ── Install ──

    [Fact]
    public async Task Install_is_checked_in_the_list_afterwards()
    {
        var (engine, pc, pinget, _) = Setup();
        pinget.Effect = () => pc.Installed.Add(P("jqlang.jq", "1.8.1", @"ARP\User\X64\jqlang.jq__DefaultSource"));

        var r = await engine.InstallAsync("winget", "jqlang.jq", options: new ActionOptions { AcceptPackageAgreements = true });

        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.Equal("1.8.1", r.ToVersion);
        Assert.Equal(["install winget/jqlang.jq +agreements"], pinget.Calls);
    }

    [Fact]
    public async Task Install_of_something_installed_does_nothing()
    {
        var (engine, pc, pinget, _) = Setup();
        pc.Installed.Add(P("7zip.7zip", "26.06", @"ARP\Machine\X64\7-Zip"));

        var r = await engine.InstallAsync("winget", "7zip.7zip");

        Assert.Equal(OperationOutcome.NothingToDo, r.Outcome);
        Assert.Empty(pinget.Calls);
    }

    [Fact]
    public async Task Install_that_does_not_show_up_is_done_but_says_it_was_not_checked()
    {
        var (engine, _, _, _) = Setup();

        var r = await engine.InstallAsync("winget", "Vendor.App", "1.2");

        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.Contains("could not be checked", r.Message);
    }

    [Fact]
    public async Task Agreements_not_accepted_is_refused_without_trying_winget()
    {
        var (engine, _, pinget, winget) = Setup();
        pinget.Result = new ActionResult { Started = false, Success = false, NeedsAgreement = true };

        var r = await engine.InstallAsync("winget", "Vendor.App");

        Assert.Equal(OperationOutcome.Refused, r.Outcome);
        Assert.Contains("--accept-agreements", r.Message);
        Assert.Empty(winget.Calls);
    }

    [Fact]
    public async Task A_source_no_manager_handles_fails_with_a_reason()
    {
        var (engine, _, _, _) = Setup();
        var r = await engine.InstallAsync("chocolatey", "firefox");
        Assert.Equal(OperationOutcome.Failed, r.Outcome);
        Assert.Contains("No package manager handles the source \"chocolatey\"", r.Message);
    }

    // ── Uninstall ──

    [Fact]
    public async Task Uninstall_aims_at_the_one_copy_and_checks_it_is_gone()
    {
        var (engine, pc, pinget, _) = Setup();
        var jq = P("jqlang.jq", "1.8.1", @"ARP\User\X64\jqlang.jq__DefaultSource");
        pc.Installed.Add(jq);
        pinget.Effect = () => pc.Installed.Remove(jq);

        var r = await engine.UninstallAsync("winget", "jqlang.jq");

        Assert.Equal(OperationOutcome.Done, r.Outcome);
        Assert.Equal([@"uninstall winget/jqlang.jq ARP\User\X64\jqlang.jq__DefaultSource"], pinget.Calls);
    }

    [Fact]
    public async Task Uninstall_that_left_the_program_is_a_failure()
    {
        var (engine, pc, _, _) = Setup();
        pc.Installed.Add(P("Vendor.App", "1", @"ARP\Machine\X64\App"));

        Assert.Equal(OperationOutcome.Failed, (await engine.UninstallAsync("winget", "Vendor.App")).Outcome);
    }

    [Fact]
    public async Task Uninstall_refuses_name_only_several_copies_and_missing()
    {
        var (engine, pc, pinget, _) = Setup();
        pc.Installed.Add(P("Name.Only", "1", @"ARP\Machine\X64\N", MatchConfidence.NameOnly));
        pc.Installed.Add(P("Two.Copies", "1", @"ARP\Machine\X64\T1"));
        pc.Installed.Add(P("Two.Copies", "2", @"ARP\Machine\X64\T2"));

        Assert.Equal(OperationOutcome.Refused, (await engine.UninstallAsync("winget", "Name.Only")).Outcome);
        var two = await engine.UninstallAsync("winget", "Two.Copies");
        Assert.Equal(OperationOutcome.Refused, two.Outcome);
        Assert.Contains("2 installed programs", two.Message);
        Assert.Equal(OperationOutcome.Refused, (await engine.UninstallAsync("winget", "Not.There")).Outcome);
        Assert.Empty(pinget.Calls);
    }
}
