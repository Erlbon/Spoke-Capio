// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Packages;
using Devolutions.Pinget.Core;

namespace Capio.Engine.Managers.Pinget;

/// <summary>
/// Decides whether an installed program really is the catalogue package Pinget linked it to (docs/DESIGN.md, section 4).
/// Pinget links in three passes (winget's installed database, the index's identities, then normalised name and
/// publisher) but its ListMatch does not say which one matched, so Capio checks again, cheapest first:
/// <list type="number">
/// <item>the uninstall key winget and Pinget write for a portable package they installed themselves:
/// "&lt;package id&gt;_&lt;source identifier&gt;" (jq: "jqlang.jq_Microsoft.Winget.Source_8wekyb3d8bbwe");</item>
/// <item>the source index: an identity of the program (package family name, upgrade code, product code or uninstall
/// key) belongs to this package, in any version, and to no other package;</item>
/// <item>the latest manifest's installers and Apps-and-Features entries;</item>
/// <item>the manifest of the installed version (MSI product codes change with every version).</item>
/// </list>
/// An identity that several packages share proves nothing (uninstall key "qBittorrent" belongs to four packages on
/// 10 Dec 2026), so it is left out of all three steps. Nothing left means the name was all that linked them.
/// </summary>
internal sealed class MatchChecker(IPingetCatalog catalog)
{
    /// <summary>True for "ARP\...\&lt;id&gt;_&lt;source identifier&gt;" (a portable package winget or Pinget installed).</summary>
    internal static bool IsPortableKeyFor(string localId, string id)
    {
        if (!localId.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(id))
            return false;
        string key = localId.Split('\\')[^1];
        return key.Length > id.Length + 1
            && key.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase)
            && key[(id.Length + 1)..].Contains('_'); // the source identifier, e.g. Microsoft.Winget.Source_8wekyb3d8bbwe
    }

    public (MatchConfidence Match, string MatchedBy) Check(ListMatch match)
    {
        if (string.IsNullOrWhiteSpace(match.SourceName) || string.IsNullOrWhiteSpace(match.Id))
            return (MatchConfidence.NameOnly, "name");

        if (IsPortableKeyFor(match.LocalId, match.Id))
            return (MatchConfidence.Confirmed, "portable");

        IdentitySet identities = IdentitySet.From(match);
        if (identities.IsEmpty)
            return (MatchConfidence.NameOnly, "name");

        IReadOnlyList<IndexIdentity> found = catalog.FindInIndex(match.SourceName, identities);
        if (found.FirstOrDefault(f => f.PackageIds.Count == 1 && SameId(f.PackageIds[0], match.Id)) is { } own)
            return (MatchConfidence.Confirmed, "index:" + own.Kind);

        HashSet<string> shared = new(
            found.Where(f => f.PackageIds.Count > 1).Select(f => f.Value), StringComparer.OrdinalIgnoreCase);
        HashSet<string> usable = new(identities.All.Where(v => !shared.Contains(v)), StringComparer.OrdinalIgnoreCase);
        if (usable.Count == 0)
            return (MatchConfidence.NameOnly, "name");

        if (Contains(catalog.GetManifest(match.SourceName, match.Id, null), usable))
            return (MatchConfidence.Confirmed, "manifest");

        if (!string.IsNullOrWhiteSpace(match.InstalledVersion)
            && Contains(catalog.GetManifest(match.SourceName, match.Id, match.InstalledVersion), usable))
            return (MatchConfidence.Confirmed, "manifest:installed-version");

        return (MatchConfidence.NameOnly, "name");
    }

    private static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static bool Contains(Manifest? manifest, IReadOnlySet<string> identities)
    {
        if (manifest is null)
            return false;

        return manifest.Installers
            .SelectMany(i => new[] { i.ProductCode, i.UpgradeCode, i.PackageFamilyName }
                .Concat(i.AppsAndFeaturesEntries.SelectMany(a => new[] { a.ProductCode, a.UpgradeCode })))
            .Any(code => !string.IsNullOrWhiteSpace(code) && identities.Contains(code.Trim()));
    }
}
