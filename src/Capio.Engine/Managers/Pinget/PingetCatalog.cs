// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Devolutions.Pinget.Core;
using Microsoft.Data.Sqlite;

namespace Capio.Engine.Managers.Pinget;

/// <summary>The part of Pinget.Core that Capio uses, so tests can stand in for it.</summary>
internal interface IPingetCatalog : IDisposable
{
    ListResponse List(ListQuery query);

    SearchResponse Search(PackageQuery query);

    /// <summary>Installs or upgrades (Pinget upgrades when an older version is installed). Runs the installer.</summary>
    InstallResult Install(InstallRequest request);

    /// <summary>Runs the uninstaller of the installed program the request points at.</summary>
    InstallResult Uninstall(UninstallRequest request);

    /// <summary>The manifest of one package (the latest version when <paramref name="version"/> is null), or null if there is none.</summary>
    Manifest? GetManifest(string source, string id, string? version);

    /// <summary>
    /// Looks the given identities up in the source's index, which holds the identities of every version of every
    /// package. Returns the identities found, each with all the package ids that carry it; empty when none is found
    /// or the source has no local index.
    /// </summary>
    IReadOnlyList<IndexIdentity> FindInIndex(string source, IdentitySet identities);
}

/// <summary>One identity found in a source index, and every package that carries it.</summary>
/// <param name="Kind">"PackageFamilyName", "UpgradeCode" or "ProductCode".</param>
internal sealed record IndexIdentity(string Kind, string Value, IReadOnlyList<string> PackageIds);

/// <summary>The identities an installed program reports, lower-cased as winget's index stores them.</summary>
internal sealed record IdentitySet(
    IReadOnlyList<string> PackageFamilyNames,
    IReadOnlyList<string> UpgradeCodes,
    IReadOnlyList<string> ProductCodes)
{
    public static IdentitySet From(ListMatch match)
    {
        // The last part of an uninstall-registry local id is the program's uninstall key, which winget treats as
        // its product code (an MSI GUID, or a name such as "Greenshot_is1").
        List<string> productCodes = [.. match.ProductCodes];
        if (match.LocalId?.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) == true)
            productCodes.Add(match.LocalId.Split('\\')[^1]);

        return new IdentitySet(Clean(match.PackageFamilyNames), Clean(match.UpgradeCodes), Clean(productCodes));
    }

    public bool IsEmpty => PackageFamilyNames.Count == 0 && UpgradeCodes.Count == 0 && ProductCodes.Count == 0;

    public IEnumerable<string> All => PackageFamilyNames.Concat(UpgradeCodes).Concat(ProductCodes);

    private static List<string> Clean(IEnumerable<string> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();
}

/// <summary>Pinget.Core's Repository, opened on first use.</summary>
internal sealed class PingetRepositoryCatalog : IPingetCatalog
{
    private readonly RepositoryOptions _options;
    private readonly Lock _gate = new();
    private Repository? _repository;
    private Dictionary<string, string?>? _indexPaths;

    public PingetRepositoryCatalog(RepositoryOptions options) => _options = options;

    // A Repository holds an HTTP client and the source caches: one call at a time.
    private T Use<T>(Func<Repository, T> action)
    {
        lock (_gate)
        {
            _repository ??= Repository.Open(_options);
            return action(_repository);
        }
    }

    public ListResponse List(ListQuery query) => Use(repo => repo.List(query));

    public SearchResponse Search(PackageQuery query) => Use(repo => repo.Search(query));

    public InstallResult Install(InstallRequest request) => Use(repo => repo.Install(request));

    public InstallResult Uninstall(UninstallRequest request) => Use(repo => repo.Uninstall(request));

    public Manifest? GetManifest(string source, string id, string? version) => Use(repo =>
    {
        try
        {
            return repo.Show(new PackageQuery { Id = id, Source = source, Exact = true, Version = version }).Manifest;
        }
        catch (InvalidOperationException)
        {
            // SourceSearchException (no such package or version) and friends.
            return null;
        }
    });

    public IReadOnlyList<IndexIdentity> FindInIndex(string source, IdentitySet identities)
    {
        if (identities.IsEmpty || IndexPath(source) is not { } path)
            return [];

        try
        {
            using SqliteConnection connection = new($"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            // The tables Pinget and winget use to link installed programs (Repository.LookupIdentityMatchV2).
            return
            [
                .. Lookup(connection, "pfns2", "pfn", identities.PackageFamilyNames, "PackageFamilyName"),
                .. Lookup(connection, "upgradecodes2", "upgradecode", identities.UpgradeCodes, "UpgradeCode"),
                .. Lookup(connection, "productcodes2", "productcode", identities.ProductCodes, "ProductCode"),
            ];
        }
        catch (SqliteException)
        {
            // An index of another layout or one being replaced: the manifest checks still run.
            return [];
        }
    }

    private static IEnumerable<IndexIdentity> Lookup(
        SqliteConnection connection, string table, string column, IReadOnlyList<string> values, string kind)
    {
        foreach (string value in values)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText =
                $"SELECT DISTINCT p.id FROM {table} c JOIN packages p ON p.rowid = c.package WHERE c.{column} = $value";
            command.Parameters.AddWithValue("$value", value);
            List<string> ids = [];
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                    ids.Add(reader.GetString(0));
            }
            if (ids.Count > 0)
                yield return new IndexIdentity(kind, value, ids);
        }
    }

    /// <summary>
    /// Where Pinget keeps a pre-indexed source's index.db. Pinget does not publish this path, so Capio tries the
    /// layouts Pinget uses (keyed by the source's identifier or its name); none found means no index check.
    /// </summary>
    private string? IndexPath(string source)
    {
        Dictionary<string, string?> paths = Use(repo => _indexPaths ??= repo.ListSources()
            .Where(s => s.Kind == SourceKind.PreIndexed)
            .ToDictionary(
                s => s.Name,
                s => new[]
                    {
                        Path.Combine(repo.AppRoot, "sources", s.Identifier, "index.db"),
                        Path.Combine(repo.AppRoot, "sources", s.Name, "index.db"),
                        Path.Combine(repo.AppRoot, "PreIndexed", s.Identifier, "index.db"),
                    }
                    .FirstOrDefault(File.Exists),
                StringComparer.OrdinalIgnoreCase));
        return paths.GetValueOrDefault(source);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _repository?.Dispose();
            _repository = null;
        }
    }
}
