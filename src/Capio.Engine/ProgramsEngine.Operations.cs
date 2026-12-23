// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Managers;
using Capio.Engine.Managers.Chocolatey;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Engine;

/// <summary>
/// Install, update and uninstall (docs/DESIGN.md, sections 3 and 4). Each operation:
/// <list type="number">
/// <item>checks first: an update needs a confirmed match and no hold; an uninstall needs one confirmed installed copy;</item>
/// <item>runs the managers in fallback order (Pinget, then system winget). A manager that throws never started the
/// installer, so the next one may try; once an installer has run, its result is final (no second run of the same
/// installer by another manager);</item>
/// <item>lists the installed programs again and checks the result: after an update the package must still be installed
/// in a new version, and the program's uninstall key must not now belong to another package (the UniGetUI v2026.3.6
/// bug: an update that uninstalled the program or swapped it for another one of the same name).</item>
/// </list>
/// </summary>
public sealed partial class ProgramsEngine
{
    // ── Install ──

    /// <summary>Installs one package, named by source + id.</summary>
    public Task<OperationResult> InstallAsync(
        string source, string id, string? version = null, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return InstallAsync(new ProgramEntry { Id = id, Source = source, Version = version }, options, cancellationToken);
    }

    /// <summary>
    /// Installs a program-list entry: its winget-style package (Pinget, then system winget), or its Chocolatey package
    /// when neither could start the installer, or when the entry has only a Chocolatey id. Nothing is done when the
    /// program is installed already, by either route.
    /// </summary>
    public async Task<OperationResult> InstallAsync(ProgramEntry entry, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        options ??= new ActionOptions();
        (string source, string id) = entry.Id is not null ? (entry.Source, entry.Id) : (ChocolateyManager.SourceName, entry.Choco!);
        OperationResult Result(OperationOutcome outcome, string message) =>
            new() { Kind = OperationKind.Install, Source = source, Id = id, Name = entry.Name, Outcome = outcome, Message = message };

        ScanResult<InstalledPackage> before = await ListInstalledAsync(cancellationToken).ConfigureAwait(false);
        InstalledPackage? present =
            (entry.Id is null ? null : Find(before.Items, entry.Source, entry.Id).FirstOrDefault())
            ?? (entry.Choco is null ? null : Find(before.Items, ChocolateyManager.SourceName, entry.Choco).FirstOrDefault());
        if (present is not null)
        {
            return Result(OperationOutcome.NothingToDo,
                $"{present.Name} is already installed ({present.InstalledVersion}"
                + (present.Key.Source.Equals(source, StringComparison.OrdinalIgnoreCase) ? "" : $", as {present.Key.Source}/{present.Key.Id}")
                + "). To get a newer version, update it.") with
            {
                Source = present.Key.Source,
                Id = present.Key.Id,
                Name = present.Name,
                FromVersion = present.InstalledVersion,
                ToVersion = present.InstalledVersion,
            };
        }
        if (entry.Id is not null
            && before.Hidden.FirstOrDefault(h => Is(h.Key, entry.Source, entry.Id)) is { } hidden)
        {
            return Result(OperationOutcome.NothingToDo,
                $"{entry.Source}/{entry.Id} is already installed, through {hidden.ClaimedBy.Source} as {hidden.ClaimedBy.Id}. "
                + $"Update it as {hidden.ClaimedBy.Source}/{hidden.ClaimedBy.Id}.");
        }

        List<string> log = [];
        if (entry.Id is not null)
        {
            Chain chain = await RunChainAsync(entry.Source, i => i.InstallAsync(entry.Source, entry.Id, entry.Version, options, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            // Chocolatey only when no winget route could start the installer: an installer that ran is never run again.
            if (chain.Result is not null || entry.Choco is null)
                return await CheckInstallAsync(chain, entry.Source, entry.Id, entry.Name, cancellationToken).ConfigureAwait(false);
            log.AddRange(chain.Log);
            log.Add($"Trying Chocolatey's package {entry.Choco}.");
        }

        Chain choco = await RunChainAsync(ChocolateyManager.SourceName,
            i => i.InstallAsync(ChocolateyManager.SourceName, entry.Choco!, null, options, cancellationToken), cancellationToken).ConfigureAwait(false);
        return await CheckInstallAsync(choco with { Log = [.. log, .. choco.Log] }, ChocolateyManager.SourceName, entry.Choco!, entry.Name, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Installs every entry of a program list in order (W11PPI: capio install --list).</summary>
    public async Task<IReadOnlyList<OperationResult>> InstallListAsync(
        IEnumerable<ProgramEntry> entries, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        List<OperationResult> results = [];
        foreach (ProgramEntry entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await InstallAsync(entry, options, cancellationToken).ConfigureAwait(false));
        }
        return results;
    }

    private async Task<OperationResult> CheckInstallAsync(Chain chain, string source, string id, string? name, CancellationToken cancellationToken)
    {
        if (Stopped(chain, OperationKind.Install, source, id) is { } stopped)
            return stopped with { Name = name };

        IReadOnlyList<InstalledPackage> after = (await ListInstalledAsync(cancellationToken).ConfigureAwait(false)).Items;
        InstalledPackage? installed = Find(after, source, id).FirstOrDefault();
        return installed is not null
            ? Finished(chain, OperationKind.Install, source, id, OperationOutcome.Done, $"Installed {installed.Name} {installed.InstalledVersion}.") with
            {
                Name = installed.Name,
                ToVersion = installed.InstalledVersion,
            }
            : Finished(chain, OperationKind.Install, source, id, OperationOutcome.Done,
                $"The installer reported success, but {source}/{id} is not in the list of installed programs yet. The result could not be checked.") with
            {
                Name = name,
            };
    }

    // ── Update ──

    /// <summary>Updates one program, named by source + id.</summary>
    public async Task<OperationResult> UpdateAsync(
        string source, string id, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        options ??= new ActionOptions();

        ScanResult<PackageUpdate> updates = await FindUpdatesAsync(includeHeld: true, cancellationToken).ConfigureAwait(false);
        PackageUpdate? update = updates.Items.FirstOrDefault(u => Is(u.Key, source, id));
        if (update is null)
        {
            IReadOnlyList<InstalledPackage> installed = (await ListInstalledAsync(cancellationToken).ConfigureAwait(false)).Items;
            return Find(installed, source, id).FirstOrDefault() is { } current
                ? new OperationResult
                {
                    Kind = OperationKind.Update, Source = source, Id = id, Name = current.Name,
                    Outcome = OperationOutcome.NothingToDo, FromVersion = current.InstalledVersion, ToVersion = current.InstalledVersion,
                    Message = $"{current.Name} {current.InstalledVersion} is up to date.",
                }
                : Refused(OperationKind.Update, source, id, await NotInstalledAsync(source, id, cancellationToken).ConfigureAwait(false));
        }

        return await UpdateOneAsync(update, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates every program with an update waiting, one at a time. Held programs are left out; programs linked by
    /// name only are not updated and come back as refused, so the caller can show them.
    /// </summary>
    public async Task<IReadOnlyList<OperationResult>> UpdateAllAsync(ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        ScanResult<PackageUpdate> updates = await FindUpdatesAsync(includeHeld: false, cancellationToken).ConfigureAwait(false);
        List<OperationResult> results = [];
        foreach (PackageUpdate update in updates.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await UpdateOneAsync(update, options, cancellationToken).ConfigureAwait(false));
        }
        return results;
    }

    private async Task<OperationResult> UpdateOneAsync(PackageUpdate update, ActionOptions options, CancellationToken cancellationToken)
    {
        InstalledPackage before = update.Installed;
        string source = before.Key.Source, id = before.Key.Id;

        if (update.HeldBy is { } hold)
            return Refused(OperationKind.Update, source, id, $"{before.Name} is {hold.Describe()}. Unhold it first.") with { Name = before.Name };
        if (before.Match == MatchConfidence.NameOnly)
        {
            return Refused(OperationKind.Update, source, id,
                $"Only the name links {before.Name} to {source}/{id}. Confirm the match first.") with { Name = before.Name };
        }

        Chain chain = await RunChainAsync(source, i => i.UpdateAsync(before, options, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (Stopped(chain, OperationKind.Update, source, id) is { } stopped)
            return stopped with { Name = before.Name, FromVersion = before.InstalledVersion };

        IReadOnlyList<InstalledPackage> after = (await ListInstalledAsync(cancellationToken).ConfigureAwait(false)).Items;
        (OperationOutcome outcome, string message, string? toVersion) = CheckUpdate(before, update.AvailableVersion, after, chain.Result!.RebootRequired);
        return Finished(chain, OperationKind.Update, source, id, outcome, message) with
        {
            Name = before.Name,
            FromVersion = before.InstalledVersion,
            ToVersion = toVersion,
        };
    }

    /// <summary>The after-check of an update, on the installed list as it is afterwards.</summary>
    internal static (OperationOutcome Outcome, string Message, string? ToVersion) CheckUpdate(
        InstalledPackage before, string availableVersion, IReadOnlyList<InstalledPackage> after, bool rebootRequired)
    {
        string source = before.Key.Source, id = before.Key.Id;

        // The program's uninstall key now belongs to another package: it was swapped for something else.
        if (after.FirstOrDefault(p => SameLocalId(p, before) && !Is(p.Key, source, id)) is { } other)
        {
            return (OperationOutcome.Failed,
                $"After the update, {before.LocalId} belongs to {other.Key.Source}/{other.Key.Id} ({other.Name}), not to {source}/{id}. Look for the program in Windows Settings.",
                null);
        }

        List<InstalledPackage> same = Find(after, source, id).ToList();
        if (same.Count == 0)
        {
            return (OperationOutcome.Failed,
                $"After the update, no installed program has the package {source}/{id}. Possibly the update uninstalled it. Look for the program in Windows Settings.",
                null);
        }

        InstalledPackage? changed =
            same.FirstOrDefault(p => !SameVersion(p.InstalledVersion, before.InstalledVersion) && SameVersion(p.InstalledVersion, availableVersion))
            ?? same.FirstOrDefault(p => SameLocalId(p, before) && !SameVersion(p.InstalledVersion, before.InstalledVersion))
            ?? same.FirstOrDefault(p => !SameVersion(p.InstalledVersion, before.InstalledVersion));
        if (changed is not null)
            return (OperationOutcome.Done, $"Updated {before.Name} from {before.InstalledVersion} to {changed.InstalledVersion}.", changed.InstalledVersion);

        return rebootRequired
            ? (OperationOutcome.Done, $"Updated {before.Name}. Restart Windows to finish. Until then it is still version {before.InstalledVersion}.", before.InstalledVersion)
            : (OperationOutcome.Failed, $"The update ran, but {before.Name} is still version {before.InstalledVersion}.", before.InstalledVersion);
    }

    // ── Uninstall ──

    public async Task<OperationResult> UninstallAsync(
        string source, string id, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        options ??= new ActionOptions();

        List<InstalledPackage> copies = Find((await ListInstalledAsync(cancellationToken).ConfigureAwait(false)).Items, source, id).ToList();
        if (copies.Count == 0)
            return Refused(OperationKind.Uninstall, source, id, await NotInstalledAsync(source, id, cancellationToken).ConfigureAwait(false));
        if (copies.Count > 1)
        {
            return Refused(OperationKind.Uninstall, source, id,
                $"{copies.Count} installed programs have the package {source}/{id} ({string.Join(", ", copies.Select(c => $"{c.Name} {c.InstalledVersion}"))}). Uninstall the correct one in Windows Settings.");
        }

        InstalledPackage before = copies[0];
        if (before.Match == MatchConfidence.NameOnly)
        {
            return Refused(OperationKind.Uninstall, source, id,
                $"Only the name links {before.Name} to {source}/{id}. Confirm the match first.") with { Name = before.Name };
        }

        Chain chain = await RunChainAsync(source, i => i.UninstallAsync(before, options, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (Stopped(chain, OperationKind.Uninstall, source, id) is { } stopped)
            return stopped with { Name = before.Name, FromVersion = before.InstalledVersion };

        IReadOnlyList<InstalledPackage> after = (await ListInstalledAsync(cancellationToken).ConfigureAwait(false)).Items;
        bool stillThere = after.Any(p => SameLocalId(p, before));
        (OperationOutcome outcome, string message) = (stillThere, chain.Result!.RebootRequired) switch
        {
            (false, _) => (OperationOutcome.Done, $"Uninstalled {before.Name} {before.InstalledVersion}."),
            (true, true) => (OperationOutcome.Done, $"Uninstalled {before.Name}. Restart Windows to finish."),
            (true, false) => (OperationOutcome.Failed, $"The uninstaller ran, but {before.Name} ({before.LocalId}) is still installed."),
        };
        return Finished(chain, OperationKind.Uninstall, source, id, outcome, message) with
        {
            Name = before.Name,
            FromVersion = before.InstalledVersion,
        };
    }

    /// <summary>Why a package is not in the list: not installed, or installed through another manager.</summary>
    private async Task<string> NotInstalledAsync(string source, string id, CancellationToken cancellationToken)
    {
        ScanResult<InstalledPackage> installed = await ListInstalledAsync(cancellationToken).ConfigureAwait(false);
        return installed.Hidden.FirstOrDefault(h => Is(h.Key, source, id)) is { } hidden
            ? $"{source}/{id} was installed through {hidden.ClaimedBy.Source}. Use {hidden.ClaimedBy.Source}/{hidden.ClaimedBy.Id} (--source {hidden.ClaimedBy.Source})."
            : $"No installed program has the package {source}/{id}.";
    }

    // ── The fallback chain ──

    private sealed record Chain(ActionResult? Result, string? DoneBy, List<string> Log, bool NeedsAdministrator = false);

    private async Task<Chain> RunChainAsync(string source, Func<IPackageInstaller, Task<ActionResult>> action, CancellationToken cancellationToken)
    {
        List<string> log = [];
        bool needsAdministrator = false;
        foreach (IPackageInstaller installer in _installers.Where(i => i.Handles(source)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                ActionResult result = await action(installer).ConfigureAwait(false);
                log.Add(installer.Name + ": " + Describe(result));
                log.AddRange(result.Messages.Select(m => $"{installer.Name}: {m}"));
                return new Chain(result, installer.Name, log);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Add($"{installer.Name}: could not start ({ex.Message})");
                needsAdministrator |= ex is NeedsAdministratorException;
            }
        }
        if (log.Count == 0)
            log.Add($"No package manager handles the source \"{source}\".");
        return new Chain(null, null, log, needsAdministrator);
    }

    private static string Describe(ActionResult r) =>
        r.NeedsAgreement ? "the package has licence agreements that you must accept"
        : r.NoOp ? "nothing to do"
        : r.Success ? $"done (exit code {r.ExitCode ?? 0})" + (r.RebootRequired ? ", restart needed" : "")
        : $"failed (exit code {r.ExitCode})";

    /// <summary>The result when the chain ended without a successful run, or null when the after-check should follow.</summary>
    private static OperationResult? Stopped(Chain chain, OperationKind kind, string source, string id)
    {
        if (chain.Result is not { } r)
            return new OperationResult
            {
                Kind = kind, Source = source, Id = id, Outcome = OperationOutcome.Failed, Log = chain.Log,
                NeedsAdministrator = chain.NeedsAdministrator,
                Message = "No package manager could start it: " + string.Join("; ", chain.Log),
            };
        if (r.NeedsAgreement)
            return Finished(chain, kind, source, id, OperationOutcome.Refused,
                "The package has licence agreements that you must accept. On the command line, add --accept-agreements.");
        if (r.NoOp)
            return Finished(chain, kind, source, id, OperationOutcome.NothingToDo, "Nothing to do: " + (r.Messages.FirstOrDefault() ?? "already in place."));
        if (!r.Success)
            return Finished(chain, kind, source, id, OperationOutcome.Failed,
                $"{chain.DoneBy} ran the {(kind == OperationKind.Uninstall ? "uninstaller" : "installer")}, which failed (exit code {r.ExitCode}).");
        return null;
    }

    private static OperationResult Finished(Chain chain, OperationKind kind, string source, string id, OperationOutcome outcome, string message) => new()
    {
        Kind = kind,
        Source = source,
        Id = id,
        Outcome = outcome,
        Message = message,
        DoneBy = chain.DoneBy,
        ExitCode = chain.Result?.ExitCode,
        RebootRequired = chain.Result?.RebootRequired ?? false,
        Log = chain.Log,
    };

    private static OperationResult Refused(OperationKind kind, string source, string id, string message) =>
        new() { Kind = kind, Source = source, Id = id, Outcome = OperationOutcome.Refused, Message = message };

    private static IEnumerable<InstalledPackage> Find(IEnumerable<InstalledPackage> list, string source, string id) =>
        list.Where(p => Is(p.Key, source, id));

    private static bool Is(PackageKey key, string source, string id) =>
        key.Source.Equals(source.Trim(), StringComparison.OrdinalIgnoreCase) && key.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool SameLocalId(InstalledPackage a, InstalledPackage b) =>
        a.LocalId.Length > 0 && a.LocalId.Equals(b.LocalId, StringComparison.OrdinalIgnoreCase);

    private static bool SameVersion(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
}
