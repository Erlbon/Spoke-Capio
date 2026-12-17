// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Security.Cryptography;

namespace Capio.Engine.Stick;

/// <summary>What the catalogue offers now for one winget id: the version and the type of the installer a download would get.</summary>
public sealed record LatestInstaller(string Version, string Type, bool DownloadProhibited, string Nested = "")
{
    /// <summary>The type as winget show writes it: "portable (zip)" for a zip holding a portable program.</summary>
    public string Shown => Nested.Length > 0 ? $"{Nested} ({Type})" : Type;
}

/// <summary>An installer downloaded into a folder, with the manifest .yaml written next to it (empty when none).</summary>
public sealed record DownloadedFile(string InstallerPath, string ManifestYaml, string ManifestPath = "");

/// <summary>Where installers come from: Pinget in Capio, a stand-in in the tests.</summary>
public interface IInstallerSource
{
    /// <summary>The newest version and its installer, or null when the catalogue has no such id.</summary>
    LatestInstaller? Latest(string wingetId);

    /// <summary>Downloads the installer of the newest version into <paramref name="folder"/>.</summary>
    DownloadedFile Download(string wingetId, string folder);
}

/// <summary>What happened to one program. The action names are W11PPI's (Get-InstallerAction), plus "no winget id" and "prohibited".</summary>
public static class StickAction
{
    public const string NoWingetId = "no winget id";
    public const string NotFound = "notfound";
    public const string Unsupported = "unsupported";
    public const string Prohibited = "prohibited";
    public const string Download = "download";
    public const string Update = "update";
    public const string Repair = "repair";
    public const string Current = "current";
    public const string Kept = "kept";

    /// <summary>Actions that leave the program on its online method (listed at the end, as Save-Installers does).</summary>
    public static bool LeftOnline(string action) => action is NoWingetId or NotFound or Unsupported or Prohibited or Kept;

    /// <summary>Actions that download.</summary>
    public static bool Downloads(string action) => action is Download or Update or Repair;
}

public sealed record StickItem(string Key, string? WingetId, string Action, string Detail)
{
    /// <summary>The entry written to the manifest, when the installer was saved.</summary>
    public SavedInstaller? Saved { get; init; }

    /// <summary>Why the download or its check failed; nothing was changed for this program.</summary>
    public string? Error { get; init; }
}

public sealed record StickOptions
{
    /// <summary>Show what would happen; download and change nothing.</summary>
    public bool Plan { get; init; }

    /// <summary>Leave programs that are already saved as they are (new ones are still saved).</summary>
    public bool NoUpdate { get; init; }

    /// <summary>Download again whatever is already there.</summary>
    public bool Force { get; init; }

    /// <summary>The date written as "saved"; today when null.</summary>
    public DateOnly? Today { get; init; }
}

/// <summary>
/// Saves the installers of W11PPI's programs into Deploy\Installers and keeps Deploy\Installers\manifest.json, as W11PPI's
/// Tools\Save-Installers.ps1 does, but through Pinget (no winget on the PC needed). Same folder layout, same manifest, same
/// decisions, so W11PPI's engine reads the result unchanged. Run again, it updates: a newer version replaces the old file
/// only after it is downloaded and checked.
/// </summary>
public sealed class StickFiller
{
    private readonly IInstallerSource _source;

    public StickFiller(IInstallerSource source) => _source = source;

    /// <summary>W11PPI's Get-InstallerAction.</summary>
    public static string ActionFor((string Version, string File, string Sha256)? entry, bool fileOk, LatestInstaller? latest, bool noUpdate, bool force)
    {
        if (latest is null)
            return StickAction.NotFound;
        if (System.Text.RegularExpressions.Regex.IsMatch(latest.Type, "zip|portable|pwa|msstore", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return StickAction.Unsupported;
        if (latest.DownloadProhibited)
            return StickAction.Prohibited;
        if (entry is null)
            return StickAction.Download;
        if (!fileOk)
            return StickAction.Repair;
        if (force)
            return StickAction.Update;
        if (entry.Value.Version != latest.Version)
            return noUpdate ? StickAction.Kept : StickAction.Update;
        return StickAction.Current;
    }

    public IReadOnlyList<StickItem> Run(
        string deployDir, IReadOnlyList<StickProgram> programs, StickOptions options,
        Action<StickItem>? progress = null, CancellationToken cancellationToken = default)
    {
        string deployRoot = Path.GetFullPath(deployDir);
        string installers = Path.Combine(deployRoot, "Installers");
        InstallerManifest manifest = InstallerManifest.Load(deployRoot);
        string today = (options.Today ?? DateOnly.FromDateTime(DateTime.Now)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        List<StickItem> items = [];

        foreach (StickProgram program in programs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StickItem item = One(program);
            items.Add(item);
            progress?.Invoke(item);
        }
        return items;

        StickItem One(StickProgram p)
        {
            if (string.IsNullOrWhiteSpace(p.WingetId))
                return new StickItem(p.Key, null, StickAction.NoWingetId, "no winget id");

            string wid = p.WingetId;
            LatestInstaller? latest;
            try
            {
                latest = _source.Latest(wid);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new StickItem(p.Key, wid, StickAction.NotFound, $"could not look {wid} up") { Error = ex.Message };
            }

            var entry = manifest.Find(p.Key);
            bool fileOk = entry is { File.Length: > 0 } e && FileMatches(Path.Combine(deployRoot, e.File), e.Sha256);
            string action = ActionFor(entry, fileOk, latest, options.NoUpdate, options.Force);
            string detail = action switch
            {
                StickAction.NotFound => $"the catalogue has no {wid}",
                StickAction.Unsupported => $"{latest!.Shown}: nothing to run silently",
                StickAction.Prohibited => $"{wid}'s manifest forbids downloading its installer",
                StickAction.Current => $"version {latest!.Version} is current",
                StickAction.Kept => $"saved {entry!.Value.Version}, the catalogue has {latest!.Version}; left as it is (--no-update)",
                StickAction.Update => $"saved {entry!.Value.Version} -> {latest!.Version}",
                StickAction.Repair => $"the saved file is missing or changed; fetching {latest!.Version} again",
                _ => $"{latest!.Version} ({latest.Shown})",
            };
            if (!StickAction.Downloads(action) || options.Plan)
                return new StickItem(p.Key, wid, action, detail);

            // Download into a folder of its own, check it, and only then replace the old files.
            string temp = Path.Combine(installers, p.Key + ".new");
            try
            {
                if (Directory.Exists(temp))
                    Directory.Delete(temp, recursive: true);
                Directory.CreateDirectory(temp);

                DownloadedFile file = _source.Download(wid, temp);
                if (!File.Exists(file.InstallerPath))
                    throw new IOException("the download saved no installer file");
                DownloadedManifest m = DownloadedManifest.Parse(file.ManifestYaml);
                string installerPath = NameLikeWinget(file);
                string name = Path.GetFileName(installerPath);
                var support = InstallerSupport.For(m.Type, m.Silent.Length > 0 ? m.Silent : WingetDefaultSilent(m.Type), name);
                if (!support.Supported)
                    throw new InvalidDataException(support.Reason);
                if (m.Sha256.Length == 0)
                    throw new InvalidDataException("the package's manifest gives no SHA-256 for the installer, so the file cannot be checked");
                string sha = Sha256(installerPath);
                if (!sha.Equals(m.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"SHA256 of the download ({sha}) differs from the one in the package's manifest ({m.Sha256.ToUpperInvariant()})");

                // Only the installer and its .yaml are kept, as winget download leaves them.
                string final = Path.Combine(installers, p.Key);
                if (Directory.Exists(final))
                    Directory.Delete(final, recursive: true);
                Directory.Move(temp, final);

                SavedInstaller saved = new()
                {
                    Key = p.Key,
                    Winget = wid,
                    Version = m.Version.Length > 0 ? m.Version : latest!.Version,
                    File = $@"Installers\{p.Key}\{name}",
                    Sha256 = sha,
                    Size = new FileInfo(Path.Combine(final, name)).Length,
                    License = p.License,
                    WingetLicense = m.License,
                    InstallerType = m.Type,
                    Args = support.Args,
                    Saved = today,
                };
                manifest.Set(saved);
                manifest.Save();   // after every program: a stopped run keeps what it got
                return new StickItem(p.Key, wid, action, detail) { Saved = saved };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                TryDelete(temp);
                return new StickItem(p.Key, wid, action, detail) { Error = ex.Message };
            }
        }
    }

    /// <summary>
    /// The silent switches winget writes into a downloaded manifest when the package gives none for a known installer
    /// type (Pinget keeps the manifest as published). Only Inno differs from W11PPI's own defaults; with this, both
    /// tools save the same switches.
    /// </summary>
    internal static string WingetDefaultSilent(string type) => type.ToLowerInvariant() switch
    {
        "inno" => "/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
        _ => "",
    };

    /// <summary>
    /// Renames the installer after its manifest, as winget download names it ("WinSCP_6.7.2_User_X86_inno.exe"), instead of
    /// the last part of its address ("download.exe"). Keeps the name when there is no manifest or the name is taken.
    /// </summary>
    private static string NameLikeWinget(DownloadedFile file)
    {
        if (file.ManifestPath.Length == 0)
            return file.InstallerPath;
        string wanted = Path.Combine(Path.GetDirectoryName(file.InstallerPath)!,
            Path.GetFileNameWithoutExtension(file.ManifestPath) + Path.GetExtension(file.InstallerPath));
        if (string.Equals(wanted, file.InstallerPath, StringComparison.OrdinalIgnoreCase) || File.Exists(wanted))
            return file.InstallerPath;
        File.Move(file.InstallerPath, wanted);
        return wanted;
    }

    private static bool FileMatches(string path, string sha256) =>
        File.Exists(path) && (sha256.Length == 0 || Sha256(path).Equals(sha256, StringComparison.OrdinalIgnoreCase));

    internal static string Sha256(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
