// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Packages;

namespace Capio.Engine.Managers;

/// <summary>
/// One package manager (Pinget, winget, Chocolatey), modelled on UniGetUI's IPackageManager.
/// Listing and search for now; install, update and uninstall come in slice 3 (docs/DESIGN.md, section 11).
/// </summary>
public interface IPackageManager
{
    /// <summary>The name used in package keys, for example "pinget".</summary>
    string Name { get; }

    Task<ScanResult<InstalledPackage>> ListInstalledAsync(CancellationToken cancellationToken = default);

    Task<ScanResult<PackageUpdate>> FindUpdatesAsync(CancellationToken cancellationToken = default);

    /// <summary>Packages in the manager's catalogues whose id, name, moniker or tags match <paramref name="query"/>.</summary>
    Task<ScanResult<CatalogPackage>> SearchAsync(
        string query, int? count = null, string? source = null, CancellationToken cancellationToken = default);
}

/// <summary>A list plus the warnings met while making it (a source that could not be reached, for example).</summary>
public sealed record ScanResult<T>(IReadOnlyList<T> Items, IReadOnlyList<string> Warnings)
{
    /// <summary>The managers that could not run at all (their error is among the warnings).</summary>
    public IReadOnlyList<string> FailedManagers { get; init; } = [];

    /// <summary>Rows left out because another manager installed that program (a Pinget row for a program Chocolatey installed).</summary>
    public IReadOnlyList<HiddenProgram> Hidden { get; init; } = [];

    public static ScanResult<T> Empty { get; } = new([], []);
}

/// <summary>A program left out of one manager's rows because <paramref name="ClaimedBy"/> installed it.</summary>
public sealed record HiddenProgram(PackageKey Key, string LocalId, PackageKey ClaimedBy);
