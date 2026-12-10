// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Holds;

namespace Capio.Engine.Packages;

/// <summary>How sure Capio is that an installed program is the catalogue package it was linked to (design section 4).</summary>
public enum MatchConfidence
{
    /// <summary>Not checked.</summary>
    Unchecked,
    /// <summary>
    /// A product code, upgrade code, package family name or uninstall key of the installed program belongs to the
    /// package in its catalogue, or the user confirmed the match.
    /// </summary>
    Confirmed,
    /// <summary>Only the name (and publisher) links them. Never updated without the user confirming it.</summary>
    NameOnly,
}

/// <summary>A program on this PC that a package manager knows.</summary>
public sealed record InstalledPackage
{
    public required PackageKey Key { get; init; }

    /// <summary>For showing only. Never used to find or match the package.</summary>
    public required string Name { get; init; }

    public required string InstalledVersion { get; init; }

    /// <summary>
    /// The program's own identity on this PC, as the manager reports it: for Pinget/winget the uninstall-registry entry
    /// (<c>ARP\Machine\X64\{GUID}</c>) or the MSIX package (<c>MSIX\Name_Version_Arch__Publisher</c>).
    /// After an update, the same local id must report the new version (design section 4).
    /// </summary>
    public required string LocalId { get; init; }

    public string? Publisher { get; init; }

    /// <summary>"User" or "Machine" when known.</summary>
    public string? Scope { get; init; }

    public string? InstallLocation { get; init; }

    public MatchConfidence Match { get; init; } = MatchConfidence.Unchecked;

    /// <summary>
    /// What confirmed the match: "index:ProductCode", "index:UpgradeCode", "index:PackageFamilyName",
    /// "manifest", "manifest:installed-version" or "user"; "name" for a name-only match; null when unchecked.
    /// </summary>
    public string? MatchedBy { get; init; }
}

/// <summary>An installed program with a newer version waiting in its catalogue.</summary>
public sealed record PackageUpdate
{
    public required InstalledPackage Installed { get; init; }
    public required string AvailableVersion { get; init; }

    /// <summary>The hold that keeps this update back, or null. Held updates are only listed when asked for.</summary>
    public Hold? HeldBy { get; init; }

    public PackageKey Key => Installed.Key;
}

/// <summary>A package in a catalogue (a search result).</summary>
public sealed record CatalogPackage
{
    public required PackageKey Key { get; init; }
    public required string Name { get; init; }
    public string? Version { get; init; }
    public string? Moniker { get; init; }
}
