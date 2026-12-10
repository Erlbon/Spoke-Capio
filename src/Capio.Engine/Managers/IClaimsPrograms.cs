// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Packages;

namespace Capio.Engine.Managers;

/// <summary>
/// A manager that knows which installed programs it installed (Chocolatey). The engine leaves those programs out of
/// the other managers' lists, so a program is listed and updated by the manager that installed it only.
/// </summary>
public interface IClaimsPrograms
{
    /// <summary>
    /// The programs this manager installed, keyed "Machine\&lt;uninstall key&gt;" or "User\&lt;uninstall key&gt;"
    /// (see <c>ChocolateyManager.ClaimForm</c>), with the package that installed each.
    /// </summary>
    Task<IReadOnlyDictionary<string, PackageKey>> ClaimedProgramsAsync(CancellationToken cancellationToken = default);
}
