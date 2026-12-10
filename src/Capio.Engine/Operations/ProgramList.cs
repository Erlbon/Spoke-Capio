// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

namespace Capio.Engine.Operations;

/// <summary>One program of a program list (docs/DESIGN.md, section 6).</summary>
public sealed record ProgramEntry
{
    /// <summary>The winget-style package id (Pinget, then system winget). Null for a Chocolatey-only entry.</summary>
    public string? Id { get; init; }

    public string Source { get; init; } = "winget";

    /// <summary>The Chocolatey package id: the last fallback, or the only route when <see cref="Id"/> is null.</summary>
    public string? Choco { get; init; }

    public string? Version { get; init; }
    public IReadOnlyList<string> Categories { get; init; } = [];
    public string? Name { get; init; }
    public string? Note { get; init; }

    /// <summary>
    /// The list's marks for this program, lowercase: "classic" (what most people use), "choice" (the list maker's
    /// pick), "new" (an early version, not yet widely used: possibly untested), "paid" (needs a licence or
    /// subscription) and "shareware" (free to try, then asks to be paid for). Capio only reads them; how they are shown and sorted is up to the program showing the list.
    /// </summary>
    public IReadOnlyList<string> Stamps { get; init; } = [];

    /// <summary>The line in the list file (1-based), for messages.</summary>
    public int Line { get; init; }
}

/// <summary>
/// Reads a program list: TSV with the columns id, source, choco, categories, name, note, stamps. Lines starting with #
/// and blank lines are skipped; so is a header line whose first column is "id". Missing columns at the end are empty.
/// </summary>
public static class ProgramList
{
    /// <summary>The stamps a list may give (the stamps column, separated by ;).</summary>
    public static readonly IReadOnlyList<string> KnownStamps = ["classic", "choice", "new", "paid", "shareware"];

    public static IReadOnlyList<ProgramEntry> Read(string path) => Parse(File.ReadAllLines(path));

    /// <exception cref="InvalidDataException">A line has neither an id nor a Chocolatey id, or a stamp that is not
    /// one of <see cref="KnownStamps"/>; the message names the line.</exception>
    public static IReadOnlyList<ProgramEntry> Parse(IEnumerable<string> lines)
    {
        List<ProgramEntry> entries = [];
        int number = 0;
        foreach (string raw in lines)
        {
            number++;
            string line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
                continue;
            string[] cells = line.Split('\t').Select(c => c.Trim()).ToArray();
            string Cell(int i) => i < cells.Length ? cells[i] : "";
            if (number == 1 && Cell(0).Equals("id", StringComparison.OrdinalIgnoreCase))
                continue;

            string? id = Empty(Cell(0)), choco = Empty(Cell(2));
            if (id is null && choco is null)
                throw new InvalidDataException($"Line {number}: give a package id or a Chocolatey id.");
            string[] stamps = Cell(6).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => s.ToLowerInvariant()).Distinct().ToArray();
            string? unknown = stamps.FirstOrDefault(s => !KnownStamps.Contains(s));
            if (unknown is not null)
                throw new InvalidDataException($"Line {number}: unknown stamp \"{unknown}\"; use {string.Join(" or ", KnownStamps)}.");
            entries.Add(new ProgramEntry
            {
                Id = id,
                Source = Empty(Cell(1)) ?? "winget",
                Choco = choco,
                Categories = Cell(3).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Name = Empty(Cell(4)),
                Note = Empty(Cell(5)),
                Stamps = stamps,
                Line = number,
            });
        }
        return entries;
    }

    private static string? Empty(string cell) => cell.Length == 0 ? null : cell;
}
