// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

namespace Capio.Engine.Packages;

/// <summary>
/// What a package is: the manager that handles it, the source (catalogue) it comes from, and its id there.
/// Packages are found, matched and updated by this key only, never by their display name (design section 4).
/// Ids and source names compare without regard to case, as winget does.
/// </summary>
public sealed record PackageKey
{
    public PackageKey(string manager, string source, string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manager);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Manager = manager.Trim();
        Source = source.Trim();
        Id = id.Trim();
    }

    public string Manager { get; }
    public string Source { get; }
    public string Id { get; }

    public bool Equals(PackageKey? other) =>
        other is not null
        && string.Equals(Manager, other.Manager, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Source, other.Source, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.OrdinalIgnoreCase.GetHashCode(Manager),
        StringComparer.OrdinalIgnoreCase.GetHashCode(Source),
        StringComparer.OrdinalIgnoreCase.GetHashCode(Id));

    public override string ToString() => $"{Manager}/{Source}/{Id}";
}
