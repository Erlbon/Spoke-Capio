// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.
//
// Adapted from UniGetUI (https://github.com/Devolutions/UniGetUI), MIT License, Copyright (c) 2025 Martí Climent:
//   src/UniGetUI.PackageEngine.Managers.WinGet/ClientHelpers/PingetCliHelper.cs  (BuildUpdatePackages, BuildInstalledPackages)
//   src/UniGetUI.PackageEngine.Managers.WinGet/WinGet.cs                         (GetLauncherGameSource)
// Taken on 10 Dec 2026 from the master branch at commit 986b923. UniGetUI reads pinget.exe's JSON output; Capio
// gets the same ListMatch records from Pinget.Core in its own process. The full MIT notice is in THIRD-PARTY-NOTICES.md.

using Capio.Engine.Packages;
using Devolutions.Pinget.Core;

namespace Capio.Engine.Managers.Pinget;

/// <summary>Turns Pinget.Core's list rows into Capio's records.</summary>
internal static class PingetMapper
{
    public const string ManagerName = "pinget";

    /// <summary>
    /// The rows of <c>List(new ListQuery { UpgradeOnly = true })</c> as updates. Rows without an available version,
    /// without a source (not linked to any catalogue, so no package key), or installed by a game launcher are left out.
    /// </summary>
    public static IReadOnlyList<PackageUpdate> ToUpdates(
        IEnumerable<ListMatch> matches, Func<ListMatch, (MatchConfidence, string)>? check = null)
    {
        List<PackageUpdate> updates = [];
        foreach (ListMatch match in matches)
        {
            if (string.IsNullOrWhiteSpace(match.AvailableVersion))
                continue;
            if (ToInstalled(match, check) is not { } installed)
                continue;
            updates.Add(new PackageUpdate { Installed = installed, AvailableVersion = match.AvailableVersion.Trim() });
        }

        return Deduplicate(updates, u => u.Key)
            .OrderBy(u => u.Installed.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(u => u.Key.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The rows of a plain <c>List</c> that are linked to a catalogue package.</summary>
    public static IReadOnlyList<InstalledPackage> ToInstalled(
        IEnumerable<ListMatch> matches, Func<ListMatch, (MatchConfidence, string)>? check = null) =>
        matches
            .Select(match => ToInstalled(match, check))
            .OfType<InstalledPackage>()
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Key.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// One row, or null when it cannot be given a package key or belongs to a game launcher. <paramref name="check"/>
    /// (the match check) runs only for rows that are kept.
    /// </summary>
    public static InstalledPackage? ToInstalled(ListMatch match, Func<ListMatch, (MatchConfidence, string)>? check = null)
    {
        if (string.IsNullOrWhiteSpace(match.SourceName) || string.IsNullOrWhiteSpace(match.Id))
            return null;

        // A row that Pinget could not link to a catalogue carries its local id as its id: no catalogue package.
        if (!string.IsNullOrEmpty(match.LocalId)
            && string.Equals(match.Id, match.LocalId, StringComparison.OrdinalIgnoreCase))
            return null;

        if (GetLauncher(match.LocalId) is not null)
            return null;

        (MatchConfidence confidence, string? matchedBy) = check is null ? (MatchConfidence.Unchecked, null) : check(match);
        return new InstalledPackage
        {
            Key = new PackageKey(ManagerName, match.SourceName, match.Id),
            Name = string.IsNullOrWhiteSpace(match.Name) ? match.Id : match.Name.Trim(),
            InstalledVersion = match.InstalledVersion?.Trim() ?? "",
            LocalId = match.LocalId ?? "",
            Publisher = NullIfBlank(match.Publisher),
            Scope = NullIfBlank(match.Scope),
            InstallLocation = NullIfBlank(match.InstallLocation),
            Match = confidence,
            MatchedBy = matchedBy,
        };
    }

    /// <summary>
    /// The game launcher that installed a program, from the last part of its local id, or null. Steam, Ubisoft
    /// Connect and GOG update their own games; a winget update of one would fight the launcher (UniGetUI skips them
    /// the same way).
    /// </summary>
    public static string? GetLauncher(string? localId)
    {
        if (string.IsNullOrEmpty(localId))
            return null;

        string key = localId.Split('\\')[^1];
        if (key.StartsWith("Steam App", StringComparison.Ordinal))
            return "Steam";
        if (key.StartsWith("Uplay Install", StringComparison.Ordinal))
            return "Ubisoft Connect";
        if (key.EndsWith("_is1", StringComparison.Ordinal))
        {
            string number = key[..^"_is1".Length];
            if (number.Length > 0 && number.All(char.IsAsciiDigit))
                return "GOG";
        }

        return null;
    }

    private static IEnumerable<T> Deduplicate<T>(IEnumerable<T> items, Func<T, PackageKey> key)
    {
        HashSet<PackageKey> seen = [];
        foreach (T item in items)
        {
            if (seen.Add(key(item)))
                yield return item;
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
