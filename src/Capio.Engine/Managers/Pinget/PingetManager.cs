// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Operations;
using Capio.Engine.Packages;
using Devolutions.Pinget.Core;

namespace Capio.Engine.Managers.Pinget;

/// <summary>
/// The first manager in Capio's order: Pinget through Devolutions.Pinget.Core in this process (no pinget.exe).
/// It uses the winget community source and winget's ids. Pinget keeps its state and caches in
/// %LOCALAPPDATA%\Devolutions\Pinget unless <see cref="PingetManagerOptions.AppRoot"/> says otherwise.
/// </summary>
public sealed class PingetManager : IPackageManager, IPackageInstaller, IDisposable
{
    private readonly IPingetCatalog _catalog;
    private readonly MatchChecker _checker;

    public PingetManager(PingetManagerOptions? options = null)
        : this(new PingetRepositoryCatalog(ToRepositoryOptions(options ?? new PingetManagerOptions())))
    {
    }

    internal PingetManager(IPingetCatalog catalog)
    {
        _catalog = catalog;
        _checker = new MatchChecker(catalog);
    }

    public string Name => PingetMapper.ManagerName;

    public Task<ScanResult<InstalledPackage>> ListInstalledAsync(CancellationToken cancellationToken = default) =>
        RunAsync(() =>
        {
            ListResponse response = _catalog.List(new ListQuery());
            return Result(response, PingetMapper.ToInstalled(response.Matches, Checked(cancellationToken)));
        }, cancellationToken);

    public Task<ScanResult<PackageUpdate>> FindUpdatesAsync(CancellationToken cancellationToken = default) =>
        RunAsync(() =>
        {
            ListResponse response = _catalog.List(new ListQuery { UpgradeOnly = true });
            return Result(response, PingetMapper.ToUpdates(response.Matches, Checked(cancellationToken)));
        }, cancellationToken);

    public Task<ScanResult<CatalogPackage>> SearchAsync(
        string query, int? count = null, string? source = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        if (source is not null && !Handles(source))
            return Task.FromResult(ScanResult<CatalogPackage>.Empty);
        return RunAsync(() =>
        {
            SearchResponse response = _catalog.Search(new PackageQuery { Query = query.Trim(), Count = count, Source = source });
            List<CatalogPackage> items = response.Matches
                .Where(m => !string.IsNullOrWhiteSpace(m.SourceName) && !string.IsNullOrWhiteSpace(m.Id))
                .Select(m => new CatalogPackage
                {
                    Key = new PackageKey(Name, m.SourceName, m.Id),
                    Name = string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name.Trim(),
                    Version = string.IsNullOrWhiteSpace(m.Version) ? null : m.Version.Trim(),
                    Moniker = string.IsNullOrWhiteSpace(m.Moniker) ? null : m.Moniker.Trim(),
                })
                .ToList();
            List<string> warnings = Clean(response.Warnings);
            if (response.Truncated)
                warnings.Add("More packages match. Only the first ones show here.");
            return new ScanResult<CatalogPackage>(items, warnings);
        }, cancellationToken);
    }

    // ── Install, update, uninstall ──

    /// <summary>Pinget handles the winget-style sources it knows; never Chocolatey's.</summary>
    public bool Handles(string source) =>
        !string.IsNullOrWhiteSpace(source) && !source.Equals("chocolatey", StringComparison.OrdinalIgnoreCase);

    public Task<ActionResult> InstallAsync(
        string source, string id, string? version, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunAsync(() => Install(new PackageQuery { Id = id, Source = source, Exact = true, Version = version }, options), cancellationToken);

    /// <summary>
    /// Pinget has no separate upgrade call: its install of a package that is installed in an older version upgrades it,
    /// in the installed program's scope (as pinget.exe's upgrade command does).
    /// </summary>
    public Task<ActionResult> UpdateAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunAsync(() => Install(new PackageQuery { Id = installed.Key.Id, Source = installed.Key.Source, Exact = true }, options), cancellationToken);

    public Task<ActionResult> UninstallAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunAsync(() =>
        {
            // Aim at this one installed copy: its uninstall key is a product code in Pinget's list filter.
            UninstallRequest request = new()
            {
                Query = new PackageQuery { Id = installed.Key.Id, Source = installed.Key.Source, Exact = true },
                ProductCode = UninstallKey(installed.LocalId),
                Mode = Mode(options),
            };
            return ToActionResult(_catalog.Uninstall(request));
        }, cancellationToken);

    private ActionResult Install(PackageQuery query, ActionOptions options)
    {
        InstallRequest request = new()
        {
            Query = query,
            Mode = Mode(options),
            AcceptPackageAgreements = options.AcceptPackageAgreements,
        };
        try
        {
            return ToActionResult(_catalog.Install(request));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Package agreements", StringComparison.OrdinalIgnoreCase))
        {
            // Not a failure of Pinget: winget would refuse the same way. Final, so no fallback.
            return new ActionResult { Started = false, Success = false, NeedsAgreement = true, Messages = [ex.Message] };
        }
    }

    /// <summary>The last part of an uninstall-registry local id ("ARP\Machine\X64\Greenshot_is1" → "Greenshot_is1"), else null.</summary>
    internal static string? UninstallKey(string localId) =>
        localId.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) && !localId.EndsWith('\\')
            ? localId.Split('\\')[^1]
            : null;

    private static InstallerMode Mode(ActionOptions options) =>
        options.Interactive ? InstallerMode.Interactive : InstallerMode.Silent;

    internal static ActionResult ToActionResult(InstallResult result) => new()
    {
        Started = !result.NoOp,
        Success = result.Success,
        NoOp = result.NoOp,
        ExitCode = result.ExitCode,
        RebootRequired = result.RebootRequired,
        Messages = result.Warnings.Where(w => !string.IsNullOrWhiteSpace(w)).ToList(),
    };

    private Func<ListMatch, (MatchConfidence, string)> Checked(CancellationToken cancellationToken) => match =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _checker.Check(match);
    };

    private static ScanResult<T> Result<T>(ListResponse response, IReadOnlyList<T> items)
    {
        List<string> warnings = Clean(response.Warnings);
        if (response.Truncated)
            warnings.Add("The list is not complete: Pinget did not return every program.");
        return new ScanResult<T>(items, warnings);
    }

    private static List<string> Clean(IEnumerable<string> warnings) =>
        warnings.Where(w => !string.IsNullOrWhiteSpace(w)).ToList();

    // Pinget.Core is synchronous: run it off the caller's thread (Roda's UI thread, for one).
    private static Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            T result = work();
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }, cancellationToken);

    public void Dispose() => _catalog.Dispose();

    internal static RepositoryOptions ToRepositoryOptions(PingetManagerOptions options) => new()
    {
        AppRoot = options.AppRoot,
        UserAgent = options.UserAgent,
        Diagnostics = options.Diagnostics is { } log
            ? warning => log($"{warning.Operation}: {warning.Message}")
            : null,
    };
}

public sealed record PingetManagerOptions
{
    /// <summary>Where Pinget keeps its state; null for Pinget's default (shared with pinget.exe).</summary>
    public string? AppRoot { get; init; }

    public string UserAgent { get; init; } = $"Spoke-Capio/{typeof(PingetManager).Assembly.GetName().Version?.ToString(3) ?? "0"}";

    /// <summary>Receives Pinget's diagnostic messages (source refreshes and the like).</summary>
    public Action<string>? Diagnostics { get; init; }
}
