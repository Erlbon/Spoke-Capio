// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Managers.Pinget;
using Capio.Engine.Packages;
using Devolutions.Pinget.Core;
using static Capio.Tests.PingetMapperTests;

namespace Capio.Tests;

public class MatchCheckerTests
{
    [Theory]
    [InlineData(@"ARP\User\X64\jqlang.jq_Microsoft.Winget.Source_8wekyb3d8bbwe", "jqlang.jq", true)]
    [InlineData(@"ARP\User\X64\JQLANG.JQ_Microsoft.Winget.Source_8wekyb3d8bbwe", "jqlang.jq", true)]
    [InlineData(@"ARP\User\X64\jqlang.jq", "jqlang.jq", false)]
    [InlineData(@"ARP\User\X64\jqlang.jq_1", "jqlang.jq", false)]
    [InlineData(@"ARP\User\X64\jqlang.jqx_Microsoft.Winget.Source_8wekyb3d8bbwe", "jqlang.jq", false)]
    [InlineData(@"MSIX\jqlang.jq_Microsoft.Winget.Source_8wekyb3d8bbwe", "jqlang.jq", false)]
    public void Winget_portable_uninstall_key_confirms(string localId, string id, bool confirmed)
    {
        Assert.Equal(confirmed, MatchChecker.IsPortableKeyFor(localId, id));
    }

    private const string Guid = "{11111111-2222-3333-4444-555555555555}";
    private static readonly string ArpLocal = $@"ARP\Machine\X64\{Guid}";

    private static (MatchConfidence, string) Check(FakeCatalog catalog, ListMatch row) => new MatchChecker(catalog).Check(row);

    [Fact]
    public void An_identity_that_belongs_to_this_package_only_confirms_it()
    {
        var catalog = new FakeCatalog();
        catalog.Index[Guid.ToLowerInvariant()] = ("ProductCode", ["Vendor.App"]);

        Assert.Equal((MatchConfidence.Confirmed, "index:ProductCode"), Check(catalog, Row("Vendor.App", "App", "1.0", "2.0", localId: ArpLocal)));
        Assert.Empty(catalog.ManifestRequests); // the index settled it: no manifest fetched
    }

    [Fact]
    public void Package_family_name_and_upgrade_code_are_looked_up_too()
    {
        var catalog = new FakeCatalog();
        catalog.Index["claude_pzs8sxrjxfjjc"] = ("PackageFamilyName", ["Anthropic.Claude"]);
        var msix = Row("Anthropic.Claude", "Claude", "1", "2", localId: @"MSIX\Claude_1_x64__pzs8sxrjxfjjc")
            with { PackageFamilyNames = ["Claude_pzs8sxrjxfjjc"] };

        Assert.Equal((MatchConfidence.Confirmed, "index:PackageFamilyName"), Check(catalog, msix));

        catalog.Index["{aaaa}"] = ("UpgradeCode", ["Vendor.Msi"]);
        var msi = Row("Vendor.Msi", "Msi", "1", "2") with { UpgradeCodes = ["{AAAA}"] };
        Assert.Equal((MatchConfidence.Confirmed, "index:UpgradeCode"), Check(catalog, msi));
    }

    [Fact]
    public void An_identity_shared_by_several_packages_proves_nothing()
    {
        // As on 10 Dec 2026: uninstall key "qBittorrent" belongs to four packages.
        var catalog = new FakeCatalog();
        catalog.Index["qbittorrent"] = ("ProductCode",
            ["c0re100.qBittorrent-Enhanced-Edition", "qBittorrent.qBittorrent", "qBittorrent.qBittorrent.Beta", "qBittorrent.qBittorrent.lt2"]);
        // The manifest carries the key too, but a shared key is not used there either.
        catalog.Manifests["c0re100.qBittorrent-Enhanced-Edition"] = FakeCatalog.ManifestWith(
            "c0re100.qBittorrent-Enhanced-Edition", "5.3.1.10", new Installer { ProductCode = "qBittorrent" });

        var row = Row("c0re100.qBittorrent-Enhanced-Edition", "qBittorrent", "5.3.0", "5.3.1.10", localId: @"ARP\Machine\X86\qBittorrent");

        Assert.Equal((MatchConfidence.NameOnly, "name"), Check(catalog, row));
    }

    [Fact]
    public void An_identity_of_another_package_does_not_confirm()
    {
        var catalog = new FakeCatalog();
        catalog.Index[Guid.ToLowerInvariant()] = ("ProductCode", ["Other.Package"]);

        Assert.Equal(MatchConfidence.NameOnly, Check(catalog, Row("Vendor.App", "App", "1.0", "2.0", localId: ArpLocal)).Item1);
    }

    [Fact]
    public void Latest_manifest_confirms_through_apps_and_features_entries()
    {
        var catalog = new FakeCatalog();
        catalog.Manifests["Vendor.App"] = FakeCatalog.ManifestWith("Vendor.App", "2.0", new Installer
        {
            AppsAndFeaturesEntries = [new AppsAndFeaturesEntry { ProductCode = Guid.ToUpperInvariant() }],
        });

        Assert.Equal((MatchConfidence.Confirmed, "manifest"), Check(catalog, Row("Vendor.App", "App", "1.0", "2.0", localId: ArpLocal)));
    }

    [Fact]
    public void Installed_version_manifest_is_tried_when_the_latest_differs()
    {
        var catalog = new FakeCatalog();
        catalog.Manifests["Vendor.App"] = FakeCatalog.ManifestWith("Vendor.App", "2.0", new Installer { ProductCode = "{new-code}" });
        catalog.Manifests["Vendor.App@1.0"] = FakeCatalog.ManifestWith("Vendor.App", "1.0", new Installer { ProductCode = Guid });

        Assert.Equal((MatchConfidence.Confirmed, "manifest:installed-version"), Check(catalog, Row("Vendor.App", "App", "1.0", "2.0", localId: ArpLocal)));
        Assert.Equal(["Vendor.App", "Vendor.App@1.0"], catalog.ManifestRequests);
    }

    [Fact]
    public void Nothing_found_is_a_name_only_match()
    {
        var catalog = new FakeCatalog();
        catalog.Manifests["Vendor.App"] = FakeCatalog.ManifestWith("Vendor.App", "2.0", new Installer { ProductCode = "{other}" });

        Assert.Equal((MatchConfidence.NameOnly, "name"), Check(catalog, Row("Vendor.App", "App", "1.0", "2.0", localId: ArpLocal)));
    }

    [Fact]
    public void A_row_with_no_identities_at_all_is_name_only()
    {
        var row = Row("Vendor.App", "App", "1.0", "2.0", localId: "");
        Assert.Equal((MatchConfidence.NameOnly, "name"), Check(new FakeCatalog(), row));
    }

    [Fact]
    public void Uninstall_key_counts_as_a_product_code_and_identities_are_lower_cased()
    {
        var set = IdentitySet.From(Row("A.A", "A", "1", null, localId: @"ARP\User\X64\Greenshot_is1")
            with { ProductCodes = ["{ABC}", "{abc}"], PackageFamilyNames = [" Pfn_X "] });

        Assert.Equal(["{abc}", "greenshot_is1"], set.ProductCodes);
        Assert.Equal(["pfn_x"], set.PackageFamilyNames);
    }

    [Fact]
    public async Task Pinget_manager_runs_the_check_for_updates()
    {
        var catalog = new FakeCatalog(Row("Vendor.App", "App", "1.0", "2.0", localId: ArpLocal));
        catalog.Index[Guid.ToLowerInvariant()] = ("ProductCode", ["Vendor.App"]);
        using var manager = new PingetManager(catalog);

        var update = Assert.Single((await manager.FindUpdatesAsync()).Items);

        Assert.Equal(MatchConfidence.Confirmed, update.Installed.Match);
        Assert.Equal("index:ProductCode", update.Installed.MatchedBy);
    }
}
