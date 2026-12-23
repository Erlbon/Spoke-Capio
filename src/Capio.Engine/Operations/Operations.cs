// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Packages;

namespace Capio.Engine.Operations;

public enum OperationKind
{
    Install,
    Update,
    Uninstall,
}

/// <summary>How an install, update or uninstall ended.</summary>
public enum OperationOutcome
{
    /// <summary>Done, and the after-check found the expected state.</summary>
    Done,
    /// <summary>Nothing needed doing (already installed, already up to date).</summary>
    NothingToDo,
    /// <summary>Capio did not start it: held, linked by name only, not installed, agreements not accepted, and the like.</summary>
    Refused,
    /// <summary>Tried and failed, or the after-check did not find the expected state.</summary>
    Failed,
}

/// <summary>How an operation is run.</summary>
public sealed record ActionOptions
{
    /// <summary>Accept the package's licence agreements (winget's --accept-package-agreements). W11PPI sets this.</summary>
    public bool AcceptPackageAgreements { get; init; }

    /// <summary>Show the installer's own windows instead of running it silently.</summary>
    public bool Interactive { get; init; }
}

/// <summary>What one package manager reports after it ran (or refused to run) an installer.</summary>
public sealed record ActionResult
{
    /// <summary>True when the installer or uninstaller ran. A failure after that is final: no fallback to the next manager.</summary>
    public required bool Started { get; init; }
    public required bool Success { get; init; }

    /// <summary>The manager saw nothing to do (already installed, already up to date).</summary>
    public bool NoOp { get; init; }

    /// <summary>Not started because the package's agreements were not accepted.</summary>
    public bool NeedsAgreement { get; init; }

    public int? ExitCode { get; init; }
    public bool RebootRequired { get; init; }
    public IReadOnlyList<string> Messages { get; init; } = [];
}

/// <summary>A manager did not start because it needs administrator rights.</summary>
public sealed class NeedsAdministratorException(string message) : InvalidOperationException(message);

/// <summary>The end of one install, update or uninstall, after Capio's after-check.</summary>
public sealed record OperationResult
{
    public required OperationKind Kind { get; init; }

    /// <summary>The package asked for (manager as listed; <see cref="DoneBy"/> says which manager ran it).</summary>
    public required string Source { get; init; }
    public required string Id { get; init; }

    public required OperationOutcome Outcome { get; init; }

    /// <summary>The program's name, when Capio knows it.</summary>
    public string? Name { get; init; }

    /// <summary>The manager that ran the installer: "pinget" or "winget".</summary>
    public string? DoneBy { get; init; }

    public string? FromVersion { get; init; }

    /// <summary>The version installed afterwards, as the after-check found it.</summary>
    public string? ToVersion { get; init; }

    public int? ExitCode { get; init; }
    public bool RebootRequired { get; init; }

    /// <summary>A manager did not start it because it needs administrator rights (Chocolatey).</summary>
    public bool NeedsAdministrator { get; init; }

    /// <summary>In plain words: why it was refused or failed, or what was done.</summary>
    public required string Message { get; init; }

    /// <summary>What happened on the way (each manager tried, warnings).</summary>
    public IReadOnlyList<string> Log { get; init; } = [];

    public bool Succeeded => Outcome is OperationOutcome.Done or OperationOutcome.NothingToDo;
}
