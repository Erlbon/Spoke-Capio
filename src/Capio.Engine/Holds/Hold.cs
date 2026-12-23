// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.
//
// The three kinds of hold follow UniGetUI's IgnoredUpdatesDatabase (MIT, Copyright (c) 2025 Martí Climent:
// src/UniGetUI.PackageEngine.PackageManagerClasses/Packages/Classes/IgnoredUpdatesDatabase.cs): ignore all updates,
// ignore one version, or pause until a date. The code is Capio's own; see THIRD-PARTY-NOTICES.md.

namespace Capio.Engine.Holds;

public enum HoldKind
{
    /// <summary>Never offer updates for this program.</summary>
    Always,
    /// <summary>Skip one version; the next one is offered.</summary>
    SkipVersion,
    /// <summary>Offer no updates until a date.</summary>
    Until,
}

/// <summary>
/// Keeps a program back from updating. Held by source + id (for example winget / Mozilla.Firefox), so a hold works
/// the same whichever manager (Pinget, winget) would do the update.
/// </summary>
public sealed record Hold
{
    public required string Source { get; init; }
    public required string Id { get; init; }
    public required HoldKind Kind { get; init; }

    /// <summary>For <see cref="HoldKind.SkipVersion"/>: the version not to offer.</summary>
    public string? Version { get; init; }

    /// <summary>For <see cref="HoldKind.Until"/>: the first day updates are offered again.</summary>
    public DateOnly? Until { get; init; }

    public DateOnly Added { get; init; } = DateOnly.FromDateTime(DateTime.Today);

    public bool IsFor(string source, string id) =>
        string.Equals(Source, source, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Id, id, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether this hold keeps back an update to <paramref name="availableVersion"/> on <paramref name="today"/>.</summary>
    public bool Blocks(string availableVersion, DateOnly today) => Kind switch
    {
        HoldKind.Always => true,
        HoldKind.SkipVersion => string.Equals(Version?.Trim(), availableVersion.Trim(), StringComparison.OrdinalIgnoreCase),
        HoldKind.Until => Until is { } until && today < until,
        _ => false,
    };

    /// <summary>Plain words for the hold, for lists.</summary>
    public string Describe() => Kind switch
    {
        HoldKind.Always => "held back",
        HoldKind.SkipVersion => $"held back for version {Version} only",
        HoldKind.Until => $"held back until {Until:yyyy-MM-dd}",
        _ => Kind.ToString(),
    };
}

/// <summary>A name-only match the user has said is right: this installed program (local id) is this package.</summary>
public sealed record MatchConfirmation
{
    public required string Source { get; init; }
    public required string Id { get; init; }
    public required string LocalId { get; init; }
    public DateOnly Confirmed { get; init; } = DateOnly.FromDateTime(DateTime.Today);

    public bool IsFor(string source, string id, string localId) =>
        string.Equals(Source, source, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Id, id, StringComparison.OrdinalIgnoreCase)
        && string.Equals(LocalId, localId, StringComparison.OrdinalIgnoreCase);
}
