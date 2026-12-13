// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.
//
// Parsing and command lines follow UniGetUI's Chocolatey manager (MIT, Copyright (c) 2025 Martí Climent:
// src/UniGetUI.PackageEngine.Managers.Chocolatey/Chocolatey.cs ParseAvailableUpdates, ParseInstalledPackages,
// FALSE_PACKAGE_IDS, ThrowIfListingFailed; Helpers/ChocolateyPkgOperationHelper.cs _getOperationParameters,
// _getOperationResult). See THIRD-PARTY-NOTICES.md.

using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Capio.Engine.Managers.WinGet;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Engine.Managers.Chocolatey;

/// <summary>
/// Chocolatey through choco.exe: lists, updates, installs and uninstalls packages from the "chocolatey" source.
/// Chocolatey knows what it installed itself, so its programs are always confirmed matches. It also says which
/// uninstall keys each package made (<see cref="ClaimedProgramsAsync"/>), so the engine can leave those programs out
/// of Pinget's list: a program Chocolatey installed is updated by Chocolatey only (docs/DESIGN.md, section 3).
/// </summary>
public sealed partial class ChocolateyManager : IPackageManager, IPackageInstaller, IClaimsPrograms
{
    public const string ManagerName = "chocolatey";
    public const string SourceName = "chocolatey";
    private const string DefaultChoco = @"C:\ProgramData\chocolatey\bin\choco.exe";

    private readonly IProcessRunner _runner;
    private readonly Func<string?> _locate;
    private readonly Func<bool> _isElevated;
    private readonly string? _installDir;

    public ChocolateyManager() : this(new ProcessRunner(), Locate, IsElevated, InstallDir())
    {
    }

    /// <param name="installDir">Chocolatey's folder (C:\ProgramData\chocolatey), for the uninstall-key snapshots.</param>
    public ChocolateyManager(IProcessRunner runner, Func<string?> locate, Func<bool> isElevated, string? installDir)
    {
        _runner = runner;
        _locate = locate;
        _isElevated = isElevated;
        _installDir = installDir;
    }

    public string Name => ManagerName;

    /// <summary>Whether choco.exe is on this PC.</summary>
    public bool IsAvailable => _locate() is not null;

    public bool Handles(string source) => source.Equals(SourceName, StringComparison.OrdinalIgnoreCase);

    // ── Listing ──

    public async Task<ScanResult<InstalledPackage>> ListInstalledAsync(CancellationToken cancellationToken = default)
    {
        if (_locate() is null)
            return ScanResult<InstalledPackage>.Empty;
        string output = await ListAsync(["list", "-r", "--no-color"], cancellationToken).ConfigureAwait(false);
        return new ScanResult<InstalledPackage>(ParseInstalled(output), []);
    }

    public async Task<ScanResult<PackageUpdate>> FindUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (_locate() is null)
            return ScanResult<PackageUpdate>.Empty;
        string output = await ListAsync(["outdated", "-r", "--no-color"], cancellationToken).ConfigureAwait(false);
        (List<PackageUpdate> updates, List<string> pinned) = ParseOutdated(output);
        return new ScanResult<PackageUpdate>(
            updates,
            pinned.Count == 0 ? [] : [$"Pinned in Chocolatey, so left out: {string.Join(", ", pinned)}."]);
    }

    public async Task<ScanResult<CatalogPackage>> SearchAsync(
        string query, int? count = null, string? source = null, CancellationToken cancellationToken = default)
    {
        if (_locate() is null || (source is not null && !Handles(source)))
            return ScanResult<CatalogPackage>.Empty;
        // Most popular first (as choco's id order puts add-ons before the program itself), at most 100 a page.
        string output = await ListAsync(SearchArguments(query, count), cancellationToken).ConfigureAwait(false);
        List<CatalogPackage> found = Rows(output, 2)
            .Select(r => new CatalogPackage { Key = Key(r[0]), Name = r[0], Version = r[1] })
            .ToList();
        return new ScanResult<CatalogPackage>(count is int n ? found.Take(n).ToList() : found, []);
    }

    /// <summary>
    /// The uninstall keys of the programs Chocolatey installed, as Pinget's local ids would name them without the
    /// architecture ("Machine\Mozilla Firefox"): read from Chocolatey's snapshot of each package
    /// (.chocolatey\&lt;id&gt;.&lt;version&gt;\.registry).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, PackageKey>> ClaimedProgramsAsync(CancellationToken cancellationToken = default)
    {
        Dictionary<string, PackageKey> claimed = new(StringComparer.OrdinalIgnoreCase);
        if (_installDir is null || _locate() is null)
            return claimed;
        ScanResult<InstalledPackage> installed = await ListInstalledAsync(cancellationToken).ConfigureAwait(false);
        foreach (InstalledPackage package in installed.Items)
        {
            string? snapshot = SnapshotFile(_installDir, package.Key.Id, package.InstalledVersion);
            if (snapshot is null)
                continue;
            try
            {
                foreach (string key in ReadSnapshot(File.ReadAllText(snapshot)))
                    claimed.TryAdd(key, package.Key);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                // An unreadable snapshot only means that program may also show up under Pinget.
            }
        }
        return claimed;
    }

    // ── Install, update, uninstall ──

    public Task<ActionResult> InstallAsync(
        string source, string id, string? version, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunActionAsync(InstallArguments(id, version, options), cancellationToken);

    public Task<ActionResult> UpdateAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunActionAsync(UpdateArguments(installed.Key.Id, options), cancellationToken);

    public Task<ActionResult> UninstallAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunActionAsync(UninstallArguments(installed.Key.Id, options), cancellationToken);

    internal static List<string> SearchArguments(string query, int? count) =>
        ["search", query, "-r", "--no-color", "--order-by=Popularity", $"--page-size={Math.Clamp(count ?? 50, 1, 100)}"];

    internal static List<string> InstallArguments(string id, string? version, ActionOptions options)
    {
        List<string> args = ["install", id, "-y", "--no-progress", "-r", "--no-color"];
        if (!string.IsNullOrWhiteSpace(version))
            args.AddRange([$"--version={version}", "--allow-downgrade"]);
        if (options.Interactive)
            args.Add("--notsilent");
        return args;
    }

    internal static List<string> UpdateArguments(string id, ActionOptions options)
    {
        List<string> args = ["upgrade", id, "-y", "--no-progress", "-r", "--no-color"];
        if (options.Interactive)
            args.Add("--notsilent");
        return args;
    }

    internal static List<string> UninstallArguments(string id, ActionOptions options)
    {
        List<string> args = ["uninstall", id, "-y", "-r", "--no-color"];
        if (options.Interactive)
            args.Add("--notsilent");
        return args;
    }

    private async Task<ActionResult> RunActionAsync(List<string> arguments, CancellationToken cancellationToken)
    {
        // Throwing = not started, so the engine reports it (and may try another route).
        string choco = _locate() ?? throw new InvalidOperationException("choco.exe was not found on this PC.");
        if (!_isElevated())
            throw new InvalidOperationException("Chocolatey needs administrator rights: run capio from an elevated prompt.");
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            (int exitCode, string output) = await _runner.RunAsync(choco, arguments, cancellationToken).ConfigureAwait(false);
            return ToActionResult(exitCode, output);
        }
        catch (ProcessTimedOutException ex)
        {
            return ex.ToActionResult();
        }
    }

    internal static ActionResult ToActionResult(int exitCode, string output)
    {
        List<string> lines = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Any(char.IsLetterOrDigit))
            .TakeLast(15)
            .ToList();
        // Chocolatey's "upgraded 0/1 packages" / "installed 0/0 packages": nothing was done.
        bool nothingDone = NothingDone().IsMatch(output);

        return exitCode switch
        {
            3010 or 1641 => new ActionResult { Started = true, Success = true, ExitCode = exitCode, RebootRequired = true, Messages = lines },
            // 2 is Chocolatey's enhanced exit code for "nothing to do".
            2 => new ActionResult { Started = false, Success = true, NoOp = true, ExitCode = exitCode, Messages = lines },
            0 when nothingDone => new ActionResult { Started = false, Success = true, NoOp = true, ExitCode = 0, Messages = lines },
            0 or 1605 or 1614 => new ActionResult { Started = true, Success = true, ExitCode = exitCode, Messages = lines },
            _ => new ActionResult { Started = true, Success = false, ExitCode = exitCode, Messages = [.. lines, $"choco exit code {exitCode}"] },
        };
    }

    [GeneratedRegex(@"(?:upgraded|installed|uninstalled) 0/\d+ packages", RegexOptions.IgnoreCase)]
    private static partial Regex NothingDone();

    // ── Parsing ──

    private static PackageKey Key(string id) => new(ManagerName, SourceName, id);

    /// <summary>Lines of "a|b|..." with at least <paramref name="columns"/> columns and a real package id first.</summary>
    internal static IEnumerable<string[]> Rows(string output, int columns) =>
        output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('|').Select(part => part.Trim()).ToArray())
            .Where(parts => parts.Length >= columns && PackageId().IsMatch(parts[0]) && parts[1].Any(char.IsDigit));

    /// <summary>A Chocolatey package id: letters, digits, dots, dashes, underscores, plus.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+-]*$")]
    private static partial Regex PackageId();

    internal static List<InstalledPackage> ParseInstalled(string output) =>
        Rows(output, 2)
            .Select(r => new InstalledPackage
            {
                Key = Key(r[0]),
                Name = r[0],
                InstalledVersion = r[1],
                LocalId = @"Chocolatey\" + r[0],
                Match = MatchConfidence.Confirmed,
                MatchedBy = "chocolatey",
            })
            .ToList();

    internal static (List<PackageUpdate> Updates, List<string> Pinned) ParseOutdated(string output)
    {
        List<PackageUpdate> updates = [];
        List<string> pinned = [];
        foreach (string[] r in Rows(output, 3))
        {
            if (r[1].Equals(r[2], StringComparison.OrdinalIgnoreCase) || !r[2].Any(char.IsDigit))
                continue;
            if (r.Length > 3 && r[3].Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                pinned.Add(r[0]);
                continue;
            }
            updates.Add(new PackageUpdate
            {
                Installed = new InstalledPackage
                {
                    Key = Key(r[0]),
                    Name = r[0],
                    InstalledVersion = r[1],
                    LocalId = @"Chocolatey\" + r[0],
                    Match = MatchConfidence.Confirmed,
                    MatchedBy = "chocolatey",
                },
                AvailableVersion = r[2],
            });
        }
        return (updates, pinned);
    }

    /// <summary>The snapshot of the installed version, else the newest one Chocolatey kept for the package.</summary>
    internal static string? SnapshotFile(string installDir, string id, string version)
    {
        string root = Path.Combine(installDir, ".chocolatey");
        string exact = Path.Combine(root, $"{id}.{version}", ".registry");
        if (File.Exists(exact))
            return exact;
        if (!Directory.Exists(root))
            return null;
        // "<id>.<version>" only: "7zip." must not pick up "7zip.install.26.6.0".
        return Directory.EnumerateDirectories(root, id + ".*")
            .Where(dir => Path.GetFileName(dir) is { } name && name.Length > id.Length + 1 && char.IsDigit(name[id.Length + 1]))
            .Select(dir => Path.Combine(dir, ".registry"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    /// <summary>"Machine\&lt;key&gt;" or "User\&lt;key&gt;" for each uninstall key in a .registry snapshot.</summary>
    internal static IEnumerable<string> ReadSnapshot(string xml)
    {
        foreach (XElement keyPath in XDocument.Parse(xml).Descendants("KeyPath"))
        {
            string path = keyPath.Value.Trim();
            string scope = path.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) ? "Machine"
                : path.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase) || path.StartsWith("HKEY_USERS", StringComparison.OrdinalIgnoreCase) ? "User"
                : "";
            int uninstall = path.IndexOf(@"\Uninstall\", StringComparison.OrdinalIgnoreCase);
            if (scope.Length == 0 || uninstall < 0)
                continue;
            string key = path[(uninstall + @"\Uninstall\".Length)..].TrimEnd('\\');
            if (key.Length > 0 && !key.Contains('\\'))
                yield return $@"{scope}\{key}";
        }
    }

    /// <summary>A Pinget local id ("ARP\Machine\X64\Mozilla Firefox") in the claimed form ("Machine\Mozilla Firefox").</summary>
    public static string? ClaimForm(string localId)
    {
        string[] parts = localId.Split('\\');
        return parts.Length == 4 && parts[0].Equals("ARP", StringComparison.OrdinalIgnoreCase) && parts[3].Length > 0
            ? $@"{parts[1]}\{parts[3]}"
            : null;
    }

    private async Task<string> ListAsync(List<string> arguments, CancellationToken cancellationToken)
    {
        string choco = _locate() ?? throw new InvalidOperationException("choco.exe was not found on this PC.");
        (int exitCode, string output) = await _runner.RunAsync(choco, arguments, cancellationToken).ConfigureAwait(false);
        // With enhanced exit codes, "outdated" exits 2 when updates exist and "list" 2 when nothing is installed.
        if (exitCode is not (0 or 2))
            throw new InvalidOperationException($"choco {arguments[0]} exited with code {exitCode}.");
        return output;
    }

    // ── This PC ──

    public static string? Locate()
    {
        if (File.Exists(DefaultChoco))
            return DefaultChoco;
        string? dir = Environment.GetEnvironmentVariable("ChocolateyInstall");
        if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "bin", "choco.exe")))
            return Path.Combine(dir, "bin", "choco.exe");
        return null;
    }

    private static string? InstallDir()
    {
        string? dir = Environment.GetEnvironmentVariable("ChocolateyInstall");
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            return dir;
        return Path.GetDirectoryName(Path.GetDirectoryName(Locate()));
    }

    private static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
