// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Text;
using Capio.Cli;
using Capio.Engine;
using Capio.Engine.Holds;
using Capio.Engine.Managers;
using Capio.Engine.Managers.Pinget;
using Capio.Engine.Operations;
using Capio.Engine.Packages;
using Capio.Engine.Stick;

Console.OutputEncoding = Encoding.UTF8;
// A program an installer starts and leaves running must not hold the caller's end of this output open.
Native.KeepOutputFromChildren();

var (line, error) = CommandLine.Parse(args);
if (line is null)
{
    Console.Error.WriteLine(error);
    Console.Error.WriteLine();
    Console.Error.WriteLine(CommandLine.Usage);
    return ExitCodes.BadCommandLine;
}

switch (line.Command)
{
    case CapioCommand.Help:
        Console.WriteLine(CommandLine.Usage);
        return ExitCodes.Done;
    case CapioCommand.Version:
        Console.WriteLine($"capio {typeof(ProgramsEngine).Assembly.GetName().Version?.ToString(3)}");
        return ExitCodes.Done;
}

using CancellationTokenSource cancel = new();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };

PingetManagerOptions pinget = new()
{
    Diagnostics = line.Verbose ? message => Console.Error.WriteLine($"pinget: {message}") : null,
};

string command = CommandLine.Name(line.Command);
try
{
    // download works on a W11PPI Deploy folder, not on this PC's programs: no engine, no state.
    if (line.Command == CapioCommand.Download)
    {
        using PingetInstallerSource source = new(pinget);
        return Download.Run(line, source, cancel.Token);
    }

    using ProgramsEngine engine = new(pinget, new StateStore(Environment.GetEnvironmentVariable("CAPIO_STATE_DIR")));
    return line.Command switch
    {
        CapioCommand.Updates => await Updates(engine, line, cancel.Token),
        CapioCommand.List => await List(engine, line, cancel.Token),
        CapioCommand.Search => await Search(engine, line, cancel.Token),
        CapioCommand.Hold => await HoldCommand(engine, line, cancel.Token),
        CapioCommand.Unhold => Unhold(engine, line),
        CapioCommand.Holds => Holds(engine, line),
        CapioCommand.Confirm => await Confirm(engine, line, cancel.Token),
        CapioCommand.Install or CapioCommand.Update or CapioCommand.Uninstall => await Operate(engine, line, cancel.Token),
        _ => ExitCodes.BadCommandLine,
    };
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Cancelled.");
    return ExitCodes.Failed;
}
catch (Exception ex)
{
    if (line.Json)
        Console.WriteLine(Output.ToJson(new JsonDocumentOut { Command = command, Ok = false, Error = ex.Message }));
    Console.Error.WriteLine($"error: {ex.Message}");
    return ExitCodes.Failed;
}

static void Status(CommandLine line, string text)
{
    if (!line.Json)
        Console.Error.WriteLine(text);
}

static int Finish<T>(CommandLine line, JsonDocumentOut document, ScanResult<T> result, int managers, Func<string> table, string summary)
{
    if (line.Json)
    {
        Console.WriteLine(Output.ToJson(document));
    }
    else
    {
        Console.Write(table());
        Console.WriteLine(summary);
        foreach (string warning in document.Warnings)
            Console.Error.WriteLine($"warning: {warning}");
    }
    return result.FailedManagers.Count == 0 ? ExitCodes.Done
        : result.FailedManagers.Count == managers ? ExitCodes.NoManager
        : ExitCodes.Failed;
}

static async Task<int> Updates(ProgramsEngine engine, CommandLine line, CancellationToken ct)
{
    Status(line, "Looking for updates...");
    ScanResult<PackageUpdate> result = await engine.FindUpdatesAsync(line.IncludeHeld, ct);
    JsonDocumentOut document = Output.UpdatesDocument(result);
    int toCheck = result.Items.Count(u => u.Installed.Match == MatchConfidence.NameOnly);
    string summary = (result.Items.Count == 1 ? "1 program has an update." : $"{result.Items.Count} programs have updates.")
        + (toCheck > 0 ? $" {toCheck} marked \"check\": only the name links them. If the match is right, run \"capio confirm <id>\"." : "");
    return Finish(line, document, result, engine.Managers.Count,
        () => Output.UpdatesTable(document.Items!, line.IncludeHeld), summary);
}

static async Task<int> List(ProgramsEngine engine, CommandLine line, CancellationToken ct)
{
    Status(line, "Listing installed programs...");
    ScanResult<InstalledPackage> result = await engine.ListInstalledAsync(ct);
    JsonDocumentOut document = Output.ListDocument(result);
    return Finish(line, document, result, engine.Managers.Count,
        () => Output.ListTable(document.Items!), Output.Count(result.Items.Count, "program") + ".");
}

static async Task<int> Search(ProgramsEngine engine, CommandLine line, CancellationToken ct)
{
    Status(line, $"Searching for \"{line.Target}\"...");
    ScanResult<CatalogPackage> result = await engine.SearchAsync(
        line.Target!, line.Count ?? 50, line.SourceGiven ? line.Source : null, ct);
    JsonDocumentOut document = Output.SearchDocument(result);
    return Finish(line, document, result, engine.Managers.Count,
        () => Output.SearchTable(document.Results!), Output.Count(result.Items.Count, "package") + ".");
}

static async Task<int> HoldCommand(ProgramsEngine engine, CommandLine line, CancellationToken ct)
{
    Hold hold = new()
    {
        Source = line.Source,
        Id = line.Target!,
        Kind = line.SkipVersion is not null ? HoldKind.SkipVersion : line.Until is not null ? HoldKind.Until : HoldKind.Always,
        Version = line.SkipVersion,
        Until = line.Until,
    };

    engine.State.SetHold(hold);
    string message = $"{hold.Source}/{hold.Id}: {hold.Describe()}.";
    if (line.Json)
    {
        Console.WriteLine(Output.ToJson(Output.HoldsDocument("hold", [hold], message)));
        return ExitCodes.Done;
    }

    // Warn a person about a typing error: a hold on an id that no installed program has does nothing (it is kept
    // anyway, for a program installed later).
    ScanResult<InstalledPackage> installed = await engine.ListInstalledAsync(ct);
    bool isInstalled = installed.Items.Any(p => p.Key.Source.Equals(hold.Source, StringComparison.OrdinalIgnoreCase)
                                             && p.Key.Id.Equals(hold.Id, StringComparison.OrdinalIgnoreCase));

    Console.WriteLine(message + (isInstalled ? "" : " Note: no installed program has this package id."));
    return ExitCodes.Done;
}

static int Unhold(ProgramsEngine engine, CommandLine line)
{
    bool removed = engine.State.RemoveHold(line.Source, line.Target!);
    string message = removed
        ? $"{line.Source}/{line.Target} is no longer held back."
        : $"{line.Source}/{line.Target} was not held back.";
    Report(line, Output.HoldsDocument("unhold", [], message), message);
    return ExitCodes.Done;
}

static int Holds(ProgramsEngine engine, CommandLine line)
{
    JsonDocumentOut document = Output.HoldsDocument("holds", engine.State.GetHolds());
    if (line.Json)
        Console.WriteLine(Output.ToJson(document));
    else
    {
        Console.Write(Output.HoldsTable(document.Holds!));
        Console.WriteLine(Output.Count(document.Holds!.Count, "program") + " held back.");
    }
    return ExitCodes.Done;
}

static async Task<int> Confirm(ProgramsEngine engine, CommandLine line, CancellationToken ct)
{
    Status(line, "Checking installed programs...");
    IReadOnlyList<InstalledPackage> found = await engine.ConfirmMatchAsync(line.Source, line.Target!, ct);
    if (found.Count == 0)
    {
        string notFound = $"No installed program has the package {line.Source}/{line.Target}.";
        if (line.Json)
            Console.WriteLine(Output.ToJson(new JsonDocumentOut { Command = "confirm", Ok = false, Items = [], Error = notFound }));
        Console.Error.WriteLine($"error: {notFound}");
        return ExitCodes.Failed;
    }

    JsonDocumentOut document = Output.ConfirmDocument(line.Source, line.Target!, found);
    if (!document.Ok)
    {
        if (line.Json)
            Console.WriteLine(Output.ToJson(document));
        Console.Error.WriteLine($"error: {document.Error}");
        return ExitCodes.Failed;
    }
    Report(line, document, document.Message!);
    return ExitCodes.Done;
}

static async Task<int> Operate(ProgramsEngine engine, CommandLine line, CancellationToken ct)
{
    ActionOptions options = new() { AcceptPackageAgreements = line.AcceptAgreements, Interactive = line.Interactive };
    string id = line.Target ?? "";
    IReadOnlyList<ProgramEntry>? list = null;
    if (line.ListFile is not null)
    {
        try
        {
            list = ProgramList.Read(line.ListFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            string message = $"Could not read the program list {Path.GetFullPath(line.ListFile)}: {ex.Message}";
            if (line.Json)
                Console.WriteLine(Output.ToJson(new JsonDocumentOut { Command = "install", Ok = false, Operations = [], Error = message }));
            Console.Error.WriteLine($"error: {message}");
            return ExitCodes.Failed;
        }
    }

    Status(line, line.Command switch
    {
        CapioCommand.Install when list is not null => $"Installing {Output.Count(list.Count, "program")} from {line.ListFile}...",
        CapioCommand.Install when line.Target is null => $"Installing chocolatey/{line.Choco}...",
        CapioCommand.Install => $"Installing {line.Source}/{id}...",
        CapioCommand.Update when line.All => "Updating every program that has an update...",
        CapioCommand.Update => $"Updating {line.Source}/{id}...",
        _ => $"Uninstalling {line.Source}/{id}...",
    });

    IReadOnlyList<OperationResult> results = line.Command switch
    {
        CapioCommand.Install when list is not null => await engine.InstallListAsync(list, options, ct),
        CapioCommand.Install => [await engine.InstallAsync(
            new ProgramEntry { Id = line.Target, Source = line.Source, Version = line.Version, Choco = line.Choco }, options, ct)],
        CapioCommand.Update when line.All => await engine.UpdateAllAsync(options, ct),
        CapioCommand.Update => [await engine.UpdateAsync(line.Source, id, options, ct)],
        _ => [await engine.UninstallAsync(line.Source, id, options, ct)],
    };

    JsonDocumentOut document = Output.OperationsDocument(CommandLine.Name(line.Command), results, refusedIsOk: line.All);
    if (line.Json)
    {
        Console.WriteLine(Output.ToJson(document));
    }
    else
    {
        Console.Write(Output.OperationsText(document.Operations!));
        if (line.Verbose)
            foreach (string entry in results.SelectMany(r => r.Log))
                Console.Error.WriteLine("  " + entry);
        if (list is not null)
            Console.WriteLine($"{results.Count(r => r.Outcome == OperationOutcome.Done)} installed, "
                + $"{results.Count(r => r.Outcome == OperationOutcome.NothingToDo)} already there, "
                + $"{results.Count(r => r.Outcome == OperationOutcome.Refused)} refused, "
                + $"{results.Count(r => r.Outcome == OperationOutcome.Failed)} failed.");
        if (line.All)
            Console.WriteLine($"{results.Count(r => r.Outcome == OperationOutcome.Done)} updated, "
                + $"{results.Count(r => r.Outcome == OperationOutcome.Refused)} refused, "
                + $"{results.Count(r => r.Outcome == OperationOutcome.Failed)} failed.");
        if (results.Any(r => r.RebootRequired))
            Console.WriteLine("Restart Windows to finish.");
    }
    return document.Ok ? ExitCodes.Done : ExitCodes.Failed;
}

static void Report(CommandLine line, JsonDocumentOut document, string message)
{
    if (line.Json)
        Console.WriteLine(Output.ToJson(document));
    else
        Console.WriteLine(message);
}

internal static class Native
{
    private const uint HandleFlagInherit = 1;

    public static void KeepOutputFromChildren()
    {
        foreach (int output in new[] { -11, -12 })   // STD_OUTPUT_HANDLE, STD_ERROR_HANDLE
            SetHandleInformation(GetStdHandle(output), HandleFlagInherit, 0);
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int which);

    [DllImport("kernel32.dll")]
    private static extern bool SetHandleInformation(nint handle, uint mask, uint flags);
}

internal static class ExitCodes
{
    public const int Done = 0;
    public const int Failed = 1;
    public const int BadCommandLine = 2;
    public const int NoManager = 3;
}
