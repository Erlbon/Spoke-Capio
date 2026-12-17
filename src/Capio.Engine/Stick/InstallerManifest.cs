// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Capio.Engine.Stick;

/// <summary>
/// One saved installer in W11PPI's Deploy\Installers\manifest.json, the shape Tools\Save-Installers.ps1 writes and
/// W11PPI's engine reads (Read-InstallerManifest in Deploy\Common.ps1). <see cref="File"/> is relative to the Deploy folder.
/// </summary>
public sealed record SavedInstaller
{
    public required string Key { get; init; }
    public required string Winget { get; init; }
    public required string Version { get; init; }
    public required string File { get; init; }
    public required string Sha256 { get; init; }
    public required long Size { get; init; }
    public string License { get; init; } = "";
    public string WingetLicense { get; init; } = "";
    public string InstallerType { get; init; } = "";
    public string Args { get; init; } = "";
    public required string Saved { get; init; }
}

/// <summary>
/// Reads and writes Deploy\Installers\manifest.json. Entries Capio did not write itself are kept exactly as they are
/// (only the entry of a program saved again is replaced), so the file stays W11PPI's.
/// </summary>
public sealed class InstallerManifest
{
    public const string Note = "Written by Tools\\Save-Installers.ps1 or capio download. Do not edit by hand: the engine checks every file against its sha256.";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly string _path;
    private readonly List<JsonObject> _entries;

    private InstallerManifest(string path, List<JsonObject> entries)
    {
        _path = path;
        _entries = entries;
    }

    /// <summary>
    /// The manifest of a Deploy folder; empty when there is none. A file that cannot be read throws
    /// <see cref="InvalidDataException"/>: Save would otherwise overwrite the record of every other program on the stick.
    /// </summary>
    public static InstallerManifest Load(string deployDir)
    {
        string path = Path.Combine(deployDir, "Installers", "manifest.json");
        List<JsonObject> entries = [];
        if (System.IO.File.Exists(path))
        {
            try
            {
                if (JsonNode.Parse(System.IO.File.ReadAllText(path))?["installers"] is not JsonArray list)
                    throw new JsonException("it has no \"installers\" list");
                entries = list.OfType<JsonObject>().Select(e => (JsonObject)e.DeepClone()).ToList();
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{path} cannot be read ({ex.Message}). Fix or move the file; Capio does not overwrite it.", ex);
            }
        }
        return new InstallerManifest(path, entries);
    }

    public IReadOnlyList<string> Keys => _entries.Select(e => Text(e, "key")).ToList();

    /// <summary>The saved entry of a program: its version, file and SHA-256 (null when the program has none).</summary>
    public (string Version, string File, string Sha256)? Find(string key) =>
        _entries.LastOrDefault(e => Text(e, "key") == key) is { } e ? (Text(e, "version"), Text(e, "file"), Text(e, "sha256")) : null;

    public void Set(SavedInstaller entry)
    {
        _entries.RemoveAll(e => Text(e, "key") == entry.Key);
        _entries.Add(new JsonObject
        {
            ["key"] = entry.Key,
            ["winget"] = entry.Winget,
            ["version"] = entry.Version,
            ["file"] = entry.File,
            ["sha256"] = entry.Sha256,
            ["size"] = entry.Size,
            ["license"] = entry.License,
            ["winget_license"] = entry.WingetLicense,
            ["installer_type"] = entry.InstallerType,
            ["args"] = entry.Args,
            ["saved"] = entry.Saved,
        });
    }

    /// <summary>Writes the file (UTF-8 without BOM, as Save-Installers does) through a temporary file.</summary>
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        JsonObject body = new()
        {
            ["note"] = Note,
            ["installers"] = new JsonArray(_entries.Select(e => (JsonNode)e.DeepClone()).ToArray()),
        };
        string temp = _path + ".tmp";
        System.IO.File.WriteAllText(temp, body.ToJsonString(Indented), new UTF8Encoding(false));
        System.IO.File.Move(temp, _path, overwrite: true);
    }

    private static string Text(JsonObject o, string name) =>
        o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : "";
}

/// <summary>The few fields of the manifest .yaml a download writes next to the installer (W11PPI's ConvertFrom-WingetManifest).</summary>
public sealed record DownloadedManifest(string Id, string Version, string License, string Type, string Nested, string Sha256, string Url, string Silent)
{
    /// <summary>
    /// Read with W11PPI's patterns (only never reading past the end of a line), so both tools see the same values: the first InstallerType in the file is
    /// the installer's (later ones belong to AppsAndFeaturesEntries).
    /// </summary>
    public static DownloadedManifest Parse(string yaml)
    {
        string Get(string pattern)
        {
            Match m = Regex.Match(yaml ?? "", pattern, RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Trim().Trim('"').Trim('\'') : "";
        }

        return new DownloadedManifest(
            Get(@"^PackageIdentifier:[ \t]*(.+?)[ \t]*$"),
            Get(@"^PackageVersion:[ \t]*(.+?)[ \t]*$"),
            Get(@"^License:[ \t]*(.+?)[ \t]*$"),
            Get(@"^\s*InstallerType:[ \t]*(\S+)"),
            Get(@"^\s*NestedInstallerType:[ \t]*(\S+)"),
            Get(@"^\s+InstallerSha256:[ \t]*(\S+)"),
            Get(@"^\s+InstallerUrl:[ \t]*(\S+)"),
            Get(@"^\s+Silent:[ \t]*(.+?)[ \t]*$"));
    }
}

/// <summary>Can a saved installer run without anyone clicking? W11PPI's Get-InstallerSupport, rule for rule.</summary>
public static class InstallerSupport
{
    /// <summary>Supported with the silent switches W11PPI's engine passes, or not with the reason.</summary>
    public static (bool Supported, string Args, string Reason) For(string type, string silent, string fileName)
    {
        string t = (type ?? "").ToLowerInvariant();
        string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        silent ??= "";
        if (ext == ".msi")
            return (true, "", "");
        if (ext is ".msix" or ".msixbundle" or ".appx" or ".appxbundle" || t is "msix" or "appx")
            return (true, "", "");
        if (t is "zip" or "portable" or "pwa" or "msstore" || ext == ".zip")
            return (false, "", $"an archive or portable program ({t}): there is no installer to run, install it online");
        if (t is "nullsoft" or "nsis")
            return (true, silent.Length > 0 ? silent : "/S", "");
        if (t == "inno")
            return (true, silent.Length > 0 ? silent : "/VERYSILENT /NORESTART /SP-", "");
        if (t == "burn")
            return (true, silent.Length > 0 ? silent : "/quiet /norestart", "");
        if (silent.Length > 0)
            return (true, silent, "");
        return (false, "", $"no silent switch is known for this installer type ({t})");
    }
}
