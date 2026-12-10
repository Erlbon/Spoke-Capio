// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Managers.Pinget;
using Devolutions.Pinget.Core;

namespace Capio.Tests;

/// <summary>Stands in for Pinget.Core: rows, search results, manifests and index identities set by the test.</summary>
internal sealed class FakeCatalog(params ListMatch[] rows) : IPingetCatalog
{
    public List<ListQuery> Queries { get; } = [];
    public List<PackageQuery> Searches { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<SearchMatch> SearchResults { get; } = [];
    public bool SearchTruncated { get; set; }

    /// <summary>Manifests by "id" (latest) or "id@version".</summary>
    public Dictionary<string, Manifest> Manifests { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Index identities: value (lower case) → kind and the package ids that carry it.</summary>
    public Dictionary<string, (string Kind, string[] Ids)> Index { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ManifestRequests { get; } = [];
    public List<InstallRequest> Installs { get; } = [];
    public List<UninstallRequest> Uninstalls { get; } = [];
    public Exception? InstallThrows { get; set; }
    public bool Disposed { get; private set; }

    public ListResponse List(ListQuery query)
    {
        Queries.Add(query);
        return new ListResponse { Matches = [.. rows], Warnings = Warnings };
    }

    public SearchResponse Search(PackageQuery query)
    {
        Searches.Add(query);
        return new SearchResponse { Matches = SearchResults, Warnings = Warnings, Truncated = SearchTruncated };
    }

    public InstallResult Install(InstallRequest request)
    {
        Installs.Add(request);
        if (InstallThrows is not null)
            throw InstallThrows;
        return new InstallResult { PackageId = request.Query.Id ?? "", Version = "1", InstallerPath = "", InstallerType = "exe", Success = true };
    }

    public InstallResult Uninstall(UninstallRequest request)
    {
        Uninstalls.Add(request);
        return new InstallResult { PackageId = request.Query.Id ?? "", Version = "1", InstallerPath = "", InstallerType = "uninstall", Success = true };
    }

    public Manifest? GetManifest(string source, string id, string? version)
    {
        string key = version is null ? id : $"{id}@{version}";
        ManifestRequests.Add(key);
        return Manifests.GetValueOrDefault(key);
    }

    public IReadOnlyList<IndexIdentity> FindInIndex(string source, IdentitySet identities) =>
        identities.All
            .Where(Index.ContainsKey)
            .Select(v => new IndexIdentity(Index[v].Kind, v, Index[v].Ids))
            .ToList();

    public void Dispose() => Disposed = true;

    public static Manifest ManifestWith(string id, string version, params Installer[] installers) => new()
    {
        Id = id,
        Name = id,
        Version = version,
        Installers = [.. installers],
    };
}
