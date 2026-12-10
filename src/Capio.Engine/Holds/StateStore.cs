// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Capio.Engine.Holds;

/// <summary>
/// Capio's own state on this PC: holds (holds.json) and confirmed name-only matches (matches.json), in
/// %LOCALAPPDATA%\Spoke-Capio unless another folder is given. Each file is written whole to a temporary file and
/// then moved into place, so a crash never leaves half a file. A file Capio cannot read is never overwritten:
/// the change is refused with an error instead.
/// </summary>
public sealed class StateStore
{
    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Spoke-Capio");

    private readonly string _holdsPath;
    private readonly string _matchesPath;
    private readonly Lock _gate = new();

    public StateStore(string? directory = null)
    {
        Directory = directory ?? DefaultDirectory;
        _holdsPath = Path.Combine(Directory, "holds.json");
        _matchesPath = Path.Combine(Directory, "matches.json");
    }

    public string Directory { get; }

    // ── Holds ──

    public IReadOnlyList<Hold> GetHolds()
    {
        lock (_gate)
            return Read(_holdsPath, StateJsonContext.Default.HoldsFile).Holds;
    }

    /// <summary>Adds a hold, replacing any hold this program already has (one hold per program).</summary>
    public void SetHold(Hold hold)
    {
        ArgumentNullException.ThrowIfNull(hold);
        if (hold.Kind == HoldKind.SkipVersion && string.IsNullOrWhiteSpace(hold.Version))
            throw new ArgumentException("A version to skip is needed.", nameof(hold));
        if (hold.Kind == HoldKind.Until && hold.Until is null)
            throw new ArgumentException("A date is needed.", nameof(hold));

        lock (_gate)
        {
            HoldsFile file = Read(_holdsPath, StateJsonContext.Default.HoldsFile);
            List<Hold> holds = [.. file.Holds.Where(h => !h.IsFor(hold.Source, hold.Id)), hold];
            Write(_holdsPath, file with { Holds = Sorted(holds) }, StateJsonContext.Default.HoldsFile);
        }
    }

    /// <summary>Removes the hold on a program. Returns false when it had none.</summary>
    public bool RemoveHold(string source, string id)
    {
        lock (_gate)
        {
            HoldsFile file = Read(_holdsPath, StateJsonContext.Default.HoldsFile);
            List<Hold> kept = file.Holds.Where(h => !h.IsFor(source, id)).ToList();
            if (kept.Count == file.Holds.Count)
                return false;
            Write(_holdsPath, file with { Holds = kept }, StateJsonContext.Default.HoldsFile);
            return true;
        }
    }

    // ── Confirmed matches ──

    public IReadOnlyList<MatchConfirmation> GetConfirmations()
    {
        lock (_gate)
            return Read(_matchesPath, StateJsonContext.Default.MatchesFile).Confirmed;
    }

    public void Confirm(MatchConfirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        lock (_gate)
        {
            MatchesFile file = Read(_matchesPath, StateJsonContext.Default.MatchesFile);
            if (file.Confirmed.Any(c => c.IsFor(confirmation.Source, confirmation.Id, confirmation.LocalId)))
                return;
            Write(_matchesPath, file with { Confirmed = [.. file.Confirmed, confirmation] }, StateJsonContext.Default.MatchesFile);
        }
    }

    // ── Files ──

    private static List<Hold> Sorted(IEnumerable<Hold> holds) =>
        holds.OrderBy(h => h.Source, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Id, StringComparer.OrdinalIgnoreCase).ToList();

    private static T Read<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : new()
    {
        if (!File.Exists(path))
            return new T();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), type) ?? new T();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} cannot be read ({ex.Message}). Fix or move the file; Capio does not overwrite it.", ex);
        }
    }

    private void Write<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, type));
        File.Move(temp, path, overwrite: true);
    }
}

internal sealed record HoldsFile
{
    public int Schema { get; init; } = 1;
    public List<Hold> Holds { get; init; } = [];
}

internal sealed record MatchesFile
{
    public int Schema { get; init; } = 1;
    public List<MatchConfirmation> Confirmed { get; init; } = [];
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(HoldsFile))]
[JsonSerializable(typeof(MatchesFile))]
internal sealed partial class StateJsonContext : JsonSerializerContext;
