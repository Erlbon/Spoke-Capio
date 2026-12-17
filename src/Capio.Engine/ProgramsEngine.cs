// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Holds;
using Capio.Engine.Managers;
using Capio.Engine.Managers.Chocolatey;
using Capio.Engine.Managers.Pinget;
using Capio.Engine.Managers.WinGet;
using Capio.Engine.Packages;

namespace Capio.Engine;

/// <summary>
/// Spoke-Capio's engine: what Roda and capio.exe call. It asks each package manager in Capio's order and joins
/// the answers by package key. A manager that fails gives a warning; it does not stop the others.
/// Holds and confirmed matches are kept in a <see cref="StateStore"/>. See docs/DESIGN.md.
/// </summary>
public sealed partial class ProgramsEngine : IDisposable
{
    private readonly IReadOnlyList<IPackageManager> _managers;
    private readonly IReadOnlyList<IPackageInstaller> _installers;
    private readonly Func<DateOnly> _today;

    /// <summary>
    /// The engine with Capio's managers in order and the state in its default folder: Pinget and Chocolatey list,
    /// install, update and uninstall; the system's winget is the backup for Pinget's operations.
    /// </summary>
    public ProgramsEngine(PingetManagerOptions? pinget = null, StateStore? state = null)
        : this(new PingetManager(pinget), new ChocolateyManager(), state ?? new StateStore())
    {
    }

    private ProgramsEngine(PingetManager pinget, ChocolateyManager choco, StateStore state)
        : this([pinget, choco], state, installers: [pinget, new WingetCli(), choco])
    {
    }

    /// <param name="installers">The managers for install, update and uninstall, in fallback order; by default the
    /// <paramref name="managers"/> that can install.</param>
    public ProgramsEngine(
        IReadOnlyList<IPackageManager> managers,
        StateStore state,
        Func<DateOnly>? today = null,
        IReadOnlyList<IPackageInstaller>? installers = null)
    {
        ArgumentNullException.ThrowIfNull(managers);
        ArgumentNullException.ThrowIfNull(state);
        _managers = managers;
        _installers = installers ?? managers.OfType<IPackageInstaller>().ToList();
        State = state;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Today));
    }

    public IReadOnlyList<IPackageManager> Managers => _managers;

    /// <summary>The managers that install, update and uninstall, in fallback order.</summary>
    public IReadOnlyList<IPackageInstaller> Installers => _installers;

    /// <summary>Holds and confirmed matches.</summary>
    public StateStore State { get; }

    /// <summary>Installed programs that a manager's catalogue knows.</summary>
    public async Task<ScanResult<InstalledPackage>> ListInstalledAsync(CancellationToken cancellationToken = default)
    {
        ScanResult<InstalledPackage> result = await CollectAsync(
            m => m.ListInstalledAsync(cancellationToken), p => p.Key, p => p.Name, cancellationToken,
            // One row per installed copy: two copies of one package (side-by-side versions) are both kept.
            distinct: p => (p.Key, p.LocalId.ToUpperInvariant()),
            installedOf: p => p).ConfigureAwait(false);
        IReadOnlyList<MatchConfirmation> confirmed = ReadConfirmations(out string? warning);
        return result with
        {
            Items = result.Items.Select(p => ApplyConfirmation(p, confirmed)).ToList(),
            Warnings = warning is null ? result.Warnings : [.. result.Warnings, warning],
        };
    }

    /// <summary>
    /// Confirmations only lift a name-only match to confirmed, so none is the safe default when matches.json cannot be
    /// read: listing and installing still work. Changing the file stays refused.
    /// </summary>
    private IReadOnlyList<MatchConfirmation> ReadConfirmations(out string? warning)
    {
        try
        {
            warning = null;
            return State.GetConfirmations();
        }
        catch (InvalidDataException ex)
        {
            warning = $"{ex.Message} Confirmed matches are ignored until then.";
            return [];
        }
    }

    /// <summary>
    /// Installed programs with a newer version waiting. Held updates are left out unless
    /// <paramref name="includeHeld"/> is set; then they come with <see cref="PackageUpdate.HeldBy"/> filled in.
    /// </summary>
    public async Task<ScanResult<PackageUpdate>> FindUpdatesAsync(bool includeHeld = false, CancellationToken cancellationToken = default)
    {
        ScanResult<PackageUpdate> result = await CollectAsync(
            m => m.FindUpdatesAsync(cancellationToken), u => u.Key, u => u.Installed.Name, cancellationToken,
            installedOf: u => u.Installed).ConfigureAwait(false);

        IReadOnlyList<MatchConfirmation> confirmed = ReadConfirmations(out string? warning);
        IReadOnlyList<Hold> holds = State.GetHolds();
        DateOnly today = _today();

        List<PackageUpdate> items = [];
        foreach (PackageUpdate update in result.Items)
        {
            Hold? hold = holds.FirstOrDefault(h => h.IsFor(update.Key.Source, update.Key.Id) && h.Blocks(update.AvailableVersion, today));
            if (hold is not null && !includeHeld)
                continue;
            items.Add(update with { Installed = ApplyConfirmation(update.Installed, confirmed), HeldBy = hold });
        }
        return result with { Items = items, Warnings = warning is null ? result.Warnings : [.. result.Warnings, warning] };
    }

    /// <summary>Packages in the catalogues that match a search.</summary>
    public Task<ScanResult<CatalogPackage>> SearchAsync(
        string query, int? count = null, string? source = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        return CollectAsync(
            m => m.SearchAsync(query, count, source, cancellationToken), p => p.Key, p => p.Name, cancellationToken, sort: false);
    }

    /// <summary>
    /// Confirms that the installed program(s) linked to <paramref name="source"/>/<paramref name="id"/> only by name
    /// really are that package, so they can be updated. Returns the programs it applied to (empty when no installed
    /// program has that package key).
    /// </summary>
    public async Task<IReadOnlyList<InstalledPackage>> ConfirmMatchAsync(string source, string id, CancellationToken cancellationToken = default)
    {
        ScanResult<InstalledPackage> installed = await ListInstalledAsync(cancellationToken).ConfigureAwait(false);
        List<InstalledPackage> found = installed.Items
            .Where(p => string.Equals(p.Key.Source, source, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(p.Key.Id, id, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (InstalledPackage package in found.Where(p => p.Match == MatchConfidence.NameOnly && p.LocalId.Length > 0))
            State.Confirm(new MatchConfirmation { Source = package.Key.Source, Id = package.Key.Id, LocalId = package.LocalId });
        return found;
    }

    private static InstalledPackage ApplyConfirmation(InstalledPackage package, IReadOnlyList<MatchConfirmation> confirmed) =>
        package.Match == MatchConfidence.NameOnly
        && confirmed.Any(c => c.IsFor(package.Key.Source, package.Key.Id, package.LocalId))
            ? package with { Match = MatchConfidence.Confirmed, MatchedBy = "user" }
            : package;

    private async Task<ScanResult<T>> CollectAsync<T>(
        Func<IPackageManager, Task<ScanResult<T>>> scan,
        Func<T, PackageKey> key,
        Func<T, string> name,
        CancellationToken cancellationToken,
        bool sort = true,
        Func<T, object>? distinct = null,
        Func<T, InstalledPackage>? installedOf = null)
    {
        List<T> items = [];
        List<string> warnings = [];
        List<string> failed = [];
        HashSet<object> seen = [];
        List<HiddenProgram> hidden = [];

        // Programs a manager installed itself (Chocolatey) are left out of the other managers' rows.
        Dictionary<string, PackageKey> claimed = new(StringComparer.OrdinalIgnoreCase);
        if (installedOf is not null)
        {
            foreach (IClaimsPrograms claimer in _managers.OfType<IClaimsPrograms>())
            {
                try
                {
                    foreach (var (program, by) in await claimer.ClaimedProgramsAsync(cancellationToken).ConfigureAwait(false))
                        claimed.TryAdd(program, by);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    warnings.Add($"{((IPackageManager)claimer).Name}: could not read which programs it installed ({ex.Message})");
                }
            }
        }

        bool Keep(T item)
        {
            if (installedOf is null || claimed.Count == 0)
                return true;
            InstalledPackage installed = installedOf(item);
            if (ChocolateyManager.ClaimForm(installed.LocalId) is not { } form
                || !claimed.TryGetValue(form, out PackageKey? by)
                || by.Manager.Equals(installed.Key.Manager, StringComparison.OrdinalIgnoreCase))
                return true;
            hidden.Add(new HiddenProgram(installed.Key, installed.LocalId, by));
            return false;
        }

        foreach (IPackageManager manager in _managers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ScanResult<T> result;
            try
            {
                result = await scan(manager).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                warnings.Add($"{manager.Name}: {ex.Message}");
                failed.Add(manager.Name);
                continue;
            }

            warnings.AddRange(result.Warnings.Select(w => $"{manager.Name}: {w}"));
            items.AddRange(result.Items.Where(item => Keep(item) && seen.Add(distinct?.Invoke(item) ?? key(item))));
        }

        if (sort)
        {
            items.Sort((a, b) =>
            {
                int byName = StringComparer.CurrentCultureIgnoreCase.Compare(name(a), name(b));
                return byName != 0 ? byName : StringComparer.OrdinalIgnoreCase.Compare(key(a).Id, key(b).Id);
            });
        }
        return new ScanResult<T>(items, warnings) { FailedManagers = failed, Hidden = hidden };
    }

    public void Dispose()
    {
        foreach (IDisposable disposable in _managers.Cast<object>().Concat(_installers).OfType<IDisposable>().Distinct())
            disposable.Dispose();
    }
}
