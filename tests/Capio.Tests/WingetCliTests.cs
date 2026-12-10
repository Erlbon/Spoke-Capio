// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Managers.Pinget;
using Capio.Engine.Managers.WinGet;
using Capio.Engine.Operations;
using Capio.Engine.Packages;
using Devolutions.Pinget.Core;

namespace Capio.Tests;

public class WingetCliTests
{
    private static readonly InstalledPackage Greenshot = new()
    {
        Key = new PackageKey("pinget", "winget", "Greenshot.Greenshot"),
        Name = "Greenshot",
        InstalledVersion = "1.3.315",
        LocalId = @"ARP\Machine\X64\Greenshot_is1",
    };

    private sealed class FakeRunner((int, string) answer) : IProcessRunner
    {
        public List<(string File, IReadOnlyList<string> Args)> Runs { get; } = [];

        public Task<(int ExitCode, string Output)> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct)
        {
            Runs.Add((fileName, arguments));
            return Task.FromResult(answer);
        }
    }

    [Fact]
    public void Install_names_the_package_by_id_exact_and_source()
    {
        Assert.Equal(
            ["install", "--id", "Mozilla.Firefox", "--exact", "--source", "winget", "--accept-source-agreements",
             "--disable-interactivity", "--silent", "--version", "121.0", "--accept-package-agreements"],
            WingetCli.InstallArguments("winget", "Mozilla.Firefox", "121.0", new ActionOptions { AcceptPackageAgreements = true }));
    }

    [Fact]
    public void Upgrade_includes_unknown_versions_and_never_names_the_program_by_name()
    {
        List<string> args = WingetCli.UpdateArguments(Greenshot, new ActionOptions { Interactive = true });

        Assert.Equal(["upgrade", "--id", "Greenshot.Greenshot", "--exact", "--source", "winget",
            "--accept-source-agreements", "--disable-interactivity", "--interactive", "--include-unknown"], args);
        Assert.DoesNotContain("--name", args);
    }

    [Fact]
    public void Uninstall_names_the_installed_version()
    {
        Assert.Equal(["uninstall", "--id", "Greenshot.Greenshot", "--exact", "--source", "winget",
            "--accept-source-agreements", "--disable-interactivity", "--silent", "--version", "1.3.315"],
            WingetCli.UninstallArguments(Greenshot, new ActionOptions()));
        Assert.DoesNotContain("--version", WingetCli.UninstallArguments(Greenshot with { InstalledVersion = "Unknown" }, new ActionOptions()));
    }

    [Theory]
    [InlineData(0, true, true, false, false)]
    [InlineData(3010, true, true, false, true)]
    [InlineData(1641, true, true, false, true)]
    [InlineData(unchecked((int)0x8A15002B), false, true, true, false)]
    [InlineData(unchecked((int)0x8A150061), false, true, true, false)]
    [InlineData(1603, true, false, false, false)]
    public void Exit_codes_are_read(int exitCode, bool started, bool success, bool noOp, bool reboot)
    {
        ActionResult r = WingetCli.ToActionResult(exitCode, "Found Greenshot [Greenshot.Greenshot]\r\n  ██████▒▒▒  \r\nSuccessfully installed\r\n");

        Assert.Equal((started, success, noOp, reboot), (r.Started, r.Success, r.NoOp, r.RebootRequired));
        Assert.DoesNotContain(r.Messages, m => m.Contains('█'));
    }

    [Fact]
    public async Task Runs_the_located_winget_and_only_for_its_own_sources()
    {
        var runner = new FakeRunner((0, "Successfully installed"));
        var winget = new WingetCli(runner, () => @"C:\winget.exe");

        ActionResult r = await winget.UpdateAsync(Greenshot, new ActionOptions());

        Assert.True(r.Success);
        Assert.Equal(@"C:\winget.exe", Assert.Single(runner.Runs).File);
        Assert.True(winget.Handles("winget") && winget.Handles("MSStore"));
        Assert.False(winget.Handles("chocolatey"));
    }

    [Fact]
    public async Task No_winget_on_the_pc_means_not_started()
    {
        var winget = new WingetCli(new FakeRunner((0, "")), () => null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => winget.InstallAsync("winget", "A.A", null, new ActionOptions()));
    }

    [Fact]
    public void Pinget_uninstall_key_is_the_last_part_of_an_arp_local_id()
    {
        Assert.Equal("Greenshot_is1", PingetManager.UninstallKey(@"ARP\Machine\X64\Greenshot_is1"));
        Assert.Null(PingetManager.UninstallKey(@"MSIX\Claude_1_x64__pzs8sxrjxfjjc"));
        Assert.Null(PingetManager.UninstallKey(@"ARP\Machine\X64\"));
    }

    [Fact]
    public void Pinget_results_are_read()
    {
        ActionResult noOp = PingetManager.ToActionResult(new InstallResult
        {
            PackageId = "A.A", Version = "1", InstallerPath = "", InstallerType = "install", Success = true, NoOp = true,
            Warnings = ["Package is already installed and up to date"],
        });
        Assert.Equal((false, true, true), (noOp.Started, noOp.Success, noOp.NoOp));

        ActionResult failed = PingetManager.ToActionResult(new InstallResult
        {
            PackageId = "A.A", Version = "2", InstallerPath = "x.exe", InstallerType = "exe", Success = false, ExitCode = 1603,
        });
        Assert.Equal((true, false, 1603), (failed.Started, failed.Success, failed.ExitCode));
    }

    [Fact]
    public async Task Pinget_turns_missing_agreements_into_a_refusal_and_aims_uninstall_at_the_copy()
    {
        var catalog = new FakeCatalog { InstallThrows = new InvalidOperationException("Package agreements are present; rerun with --accept-package-agreements to continue.") };
        using var pinget = new PingetManager(catalog);

        ActionResult r = await pinget.InstallAsync("winget", "A.A", null, new ActionOptions());
        Assert.True(r.NeedsAgreement);
        Assert.False(r.Started);

        await pinget.UninstallAsync(Greenshot, new ActionOptions());
        UninstallRequest request = Assert.Single(catalog.Uninstalls);
        Assert.Equal(("Greenshot.Greenshot", "winget", true), (request.Query.Id, request.Query.Source, request.Query.Exact));
        Assert.Equal("Greenshot_is1", request.ProductCode);
        Assert.Equal(InstallerMode.Silent, request.Mode);
    }

    [Fact]
    public async Task Pinget_errors_before_the_installer_are_thrown_for_the_fallback()
    {
        var catalog = new FakeCatalog { InstallThrows = new InvalidOperationException("No applicable installer found") };
        using var pinget = new PingetManager(catalog);

        await Assert.ThrowsAsync<InvalidOperationException>(() => pinget.UpdateAsync(Greenshot, new ActionOptions()));
        InstallRequest sent = Assert.Single(catalog.Installs);
        Assert.Equal(("Greenshot.Greenshot", "winget", true, (string?)null), (sent.Query.Id, sent.Query.Source, sent.Query.Exact, sent.Query.Version));
    }
}
