// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Capio.Engine.Holds;
using Capio.Engine.Managers;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Cli;

/// <summary>
/// One JSON document per run (W11PPI reads it with ConvertFrom-Json). "schema" changes only when a field is removed
/// or changes meaning; new fields may be added within a schema. Only the lists that belong to the command are written:
/// "items" (updates, list, confirm), "hidden" (list), "results" (search), "holds" (hold, unhold, holds), "operations" (install,
/// update, uninstall).
/// </summary>
internal sealed record JsonDocumentOut
{
    public int Schema { get; init; } = 1;
    public required string Command { get; init; }
    public required bool Ok { get; init; }
    public IReadOnlyList<JsonPackageOut>? Items { get; init; }

    /// <summary>list: programs left out of "items" because another manager installed them.</summary>
    public IReadOnlyList<JsonHiddenOut>? Hidden { get; init; }
    public IReadOnlyList<JsonCatalogOut>? Results { get; init; }
    public IReadOnlyList<JsonHoldOut>? Holds { get; init; }
    public IReadOnlyList<JsonOperationOut>? Operations { get; init; }

    /// <summary>download: one entry per program, in catalogue order.</summary>
    public IReadOnlyList<JsonDownloadOut>? Downloads { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public string? Error { get; init; }
}

/// <summary>download: what happened to one program. "action" is W11PPI's word (download, update, repair, current, kept,
/// unsupported, notfound) or "no winget id" / "prohibited"; "saved" is the manifest entry when the installer was saved.</summary>
internal sealed record JsonDownloadOut
{
    public required string Key { get; init; }
    public string? Winget { get; init; }
    public required string Action { get; init; }
    public required string Detail { get; init; }
    public Capio.Engine.Stick.SavedInstaller? Saved { get; init; }
    public string? Error { get; init; }

    public static JsonDownloadOut From(Capio.Engine.Stick.StickItem i) => new()
    {
        Key = i.Key,
        Winget = i.WingetId,
        Action = i.Action,
        Detail = i.Detail,
        Saved = i.Saved,
        Error = i.Error,
    };
}

internal sealed record JsonPackageOut
{
    public required string Manager { get; init; }
    public required string Source { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string InstalledVersion { get; init; }
    public string? AvailableVersion { get; init; }
    public required string LocalId { get; init; }
    public string? Publisher { get; init; }
    public string? Scope { get; init; }

    /// <summary>"confirmed", "nameOnly" or "unchecked".</summary>
    public required string Match { get; init; }
    public string? MatchedBy { get; init; }

    /// <summary>The hold keeping this update back (only with --include-held).</summary>
    public JsonHoldOut? Hold { get; init; }

    public static JsonPackageOut From(InstalledPackage p, string? availableVersion = null, Hold? hold = null) => new()
    {
        Manager = p.Key.Manager,
        Source = p.Key.Source,
        Id = p.Key.Id,
        Name = p.Name,
        InstalledVersion = p.InstalledVersion,
        AvailableVersion = availableVersion,
        LocalId = p.LocalId,
        Publisher = p.Publisher,
        Scope = p.Scope,
        Match = JsonNamingPolicy.CamelCase.ConvertName(p.Match.ToString()),
        MatchedBy = p.MatchedBy,
        Hold = hold is null ? null : JsonHoldOut.From(hold),
    };
}

internal sealed record JsonHiddenOut
{
    public required string Source { get; init; }
    public required string Id { get; init; }
    public required string LocalId { get; init; }

    /// <summary>The package that installed it.</summary>
    public required string ClaimedBySource { get; init; }
    public required string ClaimedById { get; init; }

    public static JsonHiddenOut From(HiddenProgram h) => new()
    {
        Source = h.Key.Source,
        Id = h.Key.Id,
        LocalId = h.LocalId,
        ClaimedBySource = h.ClaimedBy.Source,
        ClaimedById = h.ClaimedBy.Id,
    };
}

internal sealed record JsonCatalogOut
{
    public required string Manager { get; init; }
    public required string Source { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Version { get; init; }
    public string? Moniker { get; init; }

    public static JsonCatalogOut From(CatalogPackage p) => new()
    {
        Manager = p.Key.Manager,
        Source = p.Key.Source,
        Id = p.Key.Id,
        Name = p.Name,
        Version = p.Version,
        Moniker = p.Moniker,
    };
}

internal sealed record JsonHoldOut
{
    public required string Source { get; init; }
    public required string Id { get; init; }

    /// <summary>"always", "skipVersion" or "until".</summary>
    public required string Kind { get; init; }
    public string? Version { get; init; }
    public string? Until { get; init; }
    public required string Added { get; init; }
    public required string Text { get; init; }

    public static JsonHoldOut From(Hold h) => new()
    {
        Source = h.Source,
        Id = h.Id,
        Kind = JsonNamingPolicy.CamelCase.ConvertName(h.Kind.ToString()),
        Version = h.Version,
        Until = h.Until?.ToString("yyyy-MM-dd"),
        Added = h.Added.ToString("yyyy-MM-dd"),
        Text = h.Describe(),
    };
}

internal sealed record JsonOperationOut
{
    /// <summary>"install", "update" or "uninstall".</summary>
    public required string Kind { get; init; }
    public required string Source { get; init; }
    public required string Id { get; init; }
    public string? Name { get; init; }

    /// <summary>"done", "nothingToDo", "refused" or "failed".</summary>
    public required string Outcome { get; init; }
    public required bool Ok { get; init; }
    public string? DoneBy { get; init; }
    public string? FromVersion { get; init; }
    public string? ToVersion { get; init; }
    public int? ExitCode { get; init; }
    public bool RebootRequired { get; init; }
    public bool NeedsAdministrator { get; init; }
    public required string Message { get; init; }
    public IReadOnlyList<string> Log { get; init; } = [];

    public static JsonOperationOut From(OperationResult r) => new()
    {
        Kind = JsonNamingPolicy.CamelCase.ConvertName(r.Kind.ToString()),
        Source = r.Source,
        Id = r.Id,
        Name = r.Name,
        Outcome = JsonNamingPolicy.CamelCase.ConvertName(r.Outcome.ToString()),
        Ok = r.Succeeded,
        DoneBy = r.DoneBy,
        FromVersion = r.FromVersion,
        ToVersion = r.ToVersion,
        ExitCode = r.ExitCode,
        RebootRequired = r.RebootRequired,
        NeedsAdministrator = r.NeedsAdministrator,
        Message = r.Message,
        Log = r.Log,
    };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(JsonDocumentOut))]
internal sealed partial class CapioJsonContext : JsonSerializerContext;

internal static class Output
{
    public static string ToJson(JsonDocumentOut document) =>
        JsonSerializer.Serialize(document, CapioJsonContext.Default.JsonDocumentOut);

    /// <summary>"1 program", "4 programs".</summary>
    public static string Count(int n, string noun) => $"{n} {noun}" + (n == 1 ? "" : "s");

    public static JsonDocumentOut UpdatesDocument(ScanResult<PackageUpdate> result) => new()
    {
        Command = "updates",
        Ok = result.FailedManagers.Count == 0,
        Items = result.Items.Select(u => JsonPackageOut.From(u.Installed, u.AvailableVersion, u.HeldBy)).ToList(),
        Warnings = result.Warnings,
    };

    public static JsonDocumentOut ListDocument(ScanResult<InstalledPackage> result) => new()
    {
        Command = "list",
        Ok = result.FailedManagers.Count == 0,
        Items = result.Items.Select(p => JsonPackageOut.From(p)).ToList(),
        Hidden = result.Hidden.Select(JsonHiddenOut.From).ToList(),
        Warnings = result.Warnings,
    };

    public static JsonDocumentOut SearchDocument(ScanResult<CatalogPackage> result) => new()
    {
        Command = "search",
        Ok = result.FailedManagers.Count == 0,
        Results = result.Items.Select(JsonCatalogOut.From).ToList(),
        Warnings = result.Warnings,
    };

    public static JsonDocumentOut HoldsDocument(string command, IEnumerable<Hold> holds, string? message = null) => new()
    {
        Command = command,
        Ok = true,
        Holds = holds.Select(JsonHoldOut.From).ToList(),
        Message = message,
    };

    /// <summary>
    /// What capio confirm reports for the programs found. A name-only row is stored only when it has a local id, so only
    /// those are reported as confirmed; the others are named, and when none was stored the command failed.
    /// </summary>
    public static JsonDocumentOut ConfirmDocument(string source, string id, IReadOnlyList<InstalledPackage> found)
    {
        bool Stored(InstalledPackage p) => p.Match == MatchConfidence.NameOnly && p.LocalId.Length > 0;
        List<InstalledPackage> stored = found.Where(Stored).ToList();
        List<InstalledPackage> unstorable = found.Where(p => p.Match == MatchConfidence.NameOnly && p.LocalId.Length == 0).ToList();

        List<string> message = [];
        if (stored.Count > 0)
            message.Add($"Confirmed: {string.Join(", ", stored.Select(p => $"{p.Name} ({p.LocalId})"))} {(stored.Count == 1 ? "is" : "are")} {source}/{id}. "
                + (stored.Count == 1 ? "It can" : "They can") + " now be updated.");
        if (unstorable.Count > 0)
            message.Add($"Not confirmed, because Capio found no id for the installed program: {string.Join(", ", unstorable.Select(p => p.Name))}.");
        if (message.Count == 0)
            message.Add($"{found[0].Name} was already confirmed ({found[0].MatchedBy}). There is nothing to do.");

        bool ok = stored.Count > 0 || unstorable.Count == 0;
        return new()
        {
            Command = "confirm",
            Ok = ok,
            Items = found.Select(p => JsonPackageOut.From(Stored(p) ? p with { Match = MatchConfidence.Confirmed, MatchedBy = "user" } : p)).ToList(),
            Message = ok ? string.Join(" ", message) : null,
            Error = ok ? null : string.Join(" ", message),
        };
    }

    /// <param name="refusedIsOk">update --all: ok unless something failed (refused ones are listed).
    /// One program or install --list: ok only when everything is done or had nothing to do.</param>
    public static JsonDocumentOut OperationsDocument(string command, IReadOnlyList<OperationResult> results, bool refusedIsOk = false) => new()
    {
        Command = command,
        Ok = refusedIsOk ? results.All(r => r.Outcome != OperationOutcome.Failed) : results.All(r => r.Succeeded),
        Operations = results.Select(JsonOperationOut.From).ToList(),
    };

    /// <summary>One line per operation for people: outcome, package, message.</summary>
    public static string OperationsText(IReadOnlyList<JsonOperationOut> operations)
    {
        StringBuilder sb = new();
        foreach (JsonOperationOut op in operations)
        {
            string mark = op.Outcome switch
            {
                "done" => "done   ",
                "nothingToDo" => "nothing",
                "refused" => "refused",
                _ => "FAILED ",
            };
            sb.AppendLine($"{mark}  {op.Source}/{op.Id}: {op.Message}" + (op.DoneBy is null ? "" : $" [{op.DoneBy}]"));
        }
        return sb.ToString();
    }

    /// <summary>"check" for a match made by name only (see the usage text), empty otherwise.</summary>
    public static string MatchMark(string match) => match == "nameOnly" ? "check" : "";

    public static string UpdatesTable(IReadOnlyList<JsonPackageOut> items, bool withHolds) =>
        Table(
            withHolds ? ["Name", "Id", "Installed", "Available", "Match", "Held back"] : ["Name", "Id", "Installed", "Available", "Match"],
            items.Select(i => withHolds
                ? new[] { i.Name, i.Id, i.InstalledVersion, i.AvailableVersion ?? "", MatchMark(i.Match), i.Hold?.Text ?? "" }
                : new[] { i.Name, i.Id, i.InstalledVersion, i.AvailableVersion ?? "", MatchMark(i.Match) }));

    public static string ListTable(IReadOnlyList<JsonPackageOut> items) =>
        Table(["Name", "Id", "Installed", "Source", "Match"],
            items.Select(i => new[] { i.Name, i.Id, i.InstalledVersion, i.Source, MatchMark(i.Match) }));

    public static string SearchTable(IReadOnlyList<JsonCatalogOut> results) =>
        Table(["Name", "Id", "Version", "Source"],
            results.Select(r => new[] { r.Name, r.Id, r.Version ?? "", r.Source }));

    public static string HoldsTable(IReadOnlyList<JsonHoldOut> holds) =>
        Table(["Id", "Source", "Held back", "Since"],
            holds.Select(h => new[] { h.Id, h.Source, h.Text, h.Added }));

    /// <summary>A plain table for people. The first column is cut at 40 characters, the others at 50.</summary>
    public static string Table(string[] headers, IEnumerable<string[]> rowsIn)
    {
        List<string[]> rows = rowsIn.ToList();
        int[] widths = headers.Select((h, c) => Math.Min(c == 0 ? 40 : 50,
            rows.Select(r => r[c].Length).Prepend(h.Length).Max())).ToArray();

        StringBuilder sb = new();
        AppendRow(sb, headers, widths);
        sb.AppendLine(new string('-', widths.Sum() + 2 * (widths.Length - 1)));
        foreach (string[] row in rows)
            AppendRow(sb, row, widths);
        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, string[] cells, int[] widths)
    {
        for (int c = 0; c < cells.Length; c++)
        {
            string cell = cells[c].Length > widths[c] ? cells[c][..(widths[c] - 1)] + "…" : cells[c];
            sb.Append(c == cells.Length - 1 ? cell : cell.PadRight(widths[c] + 2));
        }
        sb.AppendLine();
    }
}
