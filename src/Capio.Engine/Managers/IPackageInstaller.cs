// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Engine.Managers;

/// <summary>
/// A manager that can install, update and uninstall (Pinget, then system winget as backup; Chocolatey later).
/// Modelled on UniGetUI's package operations. Every call names the package by source + id; updates and uninstalls
/// get the installed program as Capio found it, so the manager can aim at that one installed copy.
/// <para>
/// Throwing means the installer never ran, and the engine may try the next manager. Returning means it ran (or the
/// manager decided not to run it); that result is final.
/// </para>
/// </summary>
public interface IPackageInstaller
{
    string Name { get; }

    /// <summary>Whether this manager can act on packages from <paramref name="source"/> ("winget", "msstore").</summary>
    bool Handles(string source);

    Task<ActionResult> InstallAsync(string source, string id, string? version, ActionOptions options, CancellationToken cancellationToken = default);

    Task<ActionResult> UpdateAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default);

    Task<ActionResult> UninstallAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default);
}
