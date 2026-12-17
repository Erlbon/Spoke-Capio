// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Capio.Engine.Stick;

/// <summary>One program of W11PPI's catalogue, with the fields saving its installer needs.</summary>
/// <param name="Key">The catalogue key (the pack's "id": "git", "nanazip"): the manifest's "key".</param>
/// <param name="WingetId">The winget id Pinget downloads ("Git.Git"), or null when the program has none.</param>
/// <param name="License">The pack's "license" ("MIT", "freeware", ...), empty when it gives none.</param>
public sealed record StickProgram(string Key, string? WingetId, string License, IReadOnlyList<string> DependsOn)
{
    /// <summary>W11PPI's Test-OpenLicense: an SPDX id or "public-domain" is open; "freeware", "proprietary" and none are not.</summary>
    public bool IsOpen => License.Trim().Length > 0
        && !License.Trim().Equals("freeware", StringComparison.OrdinalIgnoreCase)
        && !License.Trim().Equals("proprietary", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Which programs to save: W11PPI's Save-Installers modes.</summary>
public enum StickSelection
{
    /// <summary>Every open-source program of the catalogue (the default).</summary>
    Open,

    /// <summary>Every program, closed ones too.</summary>
    All,

    /// <summary>The keys given.</summary>
    Keys,
}

/// <summary>
/// Reads W11PPI's software catalogue from a Deploy folder the way its Import-Catalog does (Deploy\Common.ps1): the
/// config's "software" first, then every Packs\*.json in name order (files starting with _ left out), a package with the
/// same id replacing the earlier one. Only reads: nothing in the Deploy folder is changed.
/// </summary>
public static class W11ppiCatalog
{
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static IReadOnlyList<StickProgram> Read(string deployDir)
    {
        string configPath = Path.Combine(deployDir, "config.json");
        if (!File.Exists(configPath))
            throw new FileNotFoundException($"No config.json in {deployDir}: is this W11PPI's Deploy folder?", configPath);

        // category -> packages, in the order W11PPI builds them
        List<(string Category, List<JsonObject> Packages)> categories = [];
        List<JsonObject> CategoryList(string name)
        {
            foreach (var c in categories)
                if (c.Category == name)
                    return c.Packages;
            List<JsonObject> list = [];
            categories.Add((name, list));
            return list;
        }

        if (Parse(configPath)["software"] is JsonObject software)
            foreach (var (name, value) in software)
                Merge(CategoryList(name), value);

        string packDir = Path.Combine(deployDir, "Packs");
        if (Directory.Exists(packDir))
        {
            foreach (string file in Directory.GetFiles(packDir, "*.json")
                         .Where(f => !Path.GetFileName(f).StartsWith('_'))
                         .Order(StringComparer.OrdinalIgnoreCase))
            {
                JsonObject pack = Parse(file);
                string category = Text(pack, "category");
                if (category.Length == 0)
                    throw new InvalidDataException($"pack {Path.GetFileName(file)} has no 'category'");
                Merge(CategoryList(category), pack["packages"]);
            }
        }

        return categories.SelectMany(c => c.Packages).Select(ToProgram).ToList();
    }

    /// <summary>
    /// The keys a wizard-made config (config.chosen.json) ticked: every package under its "software", by its "key" or
    /// else its "id", as Save-Installers -Chosen reads it.
    /// </summary>
    public static IReadOnlyList<string> ReadChosen(string chosenPath)
    {
        List<string> keys = [];
        if (Parse(chosenPath)["software"] is JsonObject software)
            foreach (var (_, value) in software)
                foreach (JsonObject p in Packages(value))
                    keys.Add(Text(p, "key") is { Length: > 0 } key ? key : Text(p, "id"));
        return keys;
    }

    /// <summary>The programs to save, in catalogue order, with every depends_on brought along (Get-InstallerSelection).</summary>
    public static IReadOnlyList<StickProgram> Select(IReadOnlyList<StickProgram> catalog, StickSelection mode, IReadOnlyCollection<string>? keys = null)
    {
        HashSet<string> wanted = new(keys ?? [], StringComparer.Ordinal);
        Dictionary<string, StickProgram> have = new(StringComparer.Ordinal);
        foreach (StickProgram p in catalog)
        {
            bool take = mode switch
            {
                StickSelection.All => true,
                StickSelection.Open => p.IsOpen,
                _ => wanted.Contains(p.Key),
            };
            if (take)
                have[p.Key] = p;
        }

        bool added = true;
        while (added)
        {
            added = false;
            foreach (StickProgram p in have.Values.ToList())
                foreach (string d in p.DependsOn)
                    if (!have.ContainsKey(d) && catalog.FirstOrDefault(c => c.Key == d) is { } dep)
                    {
                        have[d] = dep;
                        added = true;
                    }
        }

        return catalog.Where(p => have.ContainsKey(p.Key)).ToList();
    }

    private static JsonObject Parse(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: Lenient) as JsonObject
                ?? throw new InvalidDataException($"{Path.GetFileName(path)} is not a JSON object");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not valid JSON: {ex.Message}", ex);
        }
    }

    private static IEnumerable<JsonObject> Packages(JsonNode? value) => value switch
    {
        JsonArray array => array.OfType<JsonObject>(),
        JsonObject single => [single],
        _ => [],
    };

    private static void Merge(List<JsonObject> list, JsonNode? packages)
    {
        foreach (JsonObject p in Packages(packages))
        {
            string id = Text(p, "id");
            list.RemoveAll(x => Text(x, "id") == id);
            list.Add(p);
        }
    }

    private static StickProgram ToProgram(JsonObject p)
    {
        string id = Text(p, "id");
        // The key becomes a folder name under Installers, which is deleted recursively when a download replaces it.
        if (id.Length == 0 || id is "." or ".." || id != Path.GetFileName(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException($"a package has the id \"{id}\", which cannot be used as a folder name");
        string manager = Text(p, "manager");
        return new StickProgram(
            id,
            WingetId(p, id, manager),
            Text(p, "license"),
            p["depends_on"] is JsonArray deps ? deps.Select(d => d?.GetValueKind() == JsonValueKind.String ? d.GetValue<string>() : "").Where(d => d.Length > 0).ToList() : []);
    }

    /// <summary>W11PPI's Get-SourceId for "winget": sources.winget, else sources.pinget, else the id of a winget or pinget package.</summary>
    private static string? WingetId(JsonObject p, string id, string manager)
    {
        if (p["sources"] is JsonObject sources)
        {
            foreach (string name in new[] { "winget", "pinget" })
            {
                switch (sources[name])
                {
                    case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                        return v.GetValue<string>();
                    case JsonObject o when Text(o, "path") is { Length: > 0 } path:
                        return path;
                }
            }
        }
        return manager is "winget" or "pinget" && id.Length > 0 ? id : null;
    }

    /// <summary>A string field, trimmed; empty when the field is missing or not a string.</summary>
    internal static string Text(JsonObject o, string name) =>
        o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>().Trim() : "";
}
