// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Stick;

namespace Capio.Cli;

/// <summary>capio download --w11ppi: saves W11PPI's installers onto its Deploy folder (Tools\Save-Installers.ps1's job).</summary>
internal static class Download
{
    public static int Run(CommandLine line, IInstallerSource source, CancellationToken cancellationToken, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        string deploy = Path.GetFullPath(line.W11ppi!);

        int Fail(string message)
        {
            if (line.Json)
                stdout.WriteLine(Output.ToJson(new JsonDocumentOut { Command = "download", Ok = false, Downloads = [], Error = message }));
            stderr.WriteLine($"error: {message}");
            return ExitCodes.Failed;
        }

        IReadOnlyList<StickProgram> selected;
        IReadOnlyList<string> unknown;
        string mode;
        try
        {
            IReadOnlyList<StickProgram> catalog = W11ppiCatalog.Read(deploy);
            IReadOnlyList<string> keys = [];
            StickSelection selection = StickSelection.Open;
            mode = "open";
            if (line.Ids.Count > 0)
            {
                (selection, keys, mode) = (StickSelection.Keys, line.Ids, "ids");
            }
            else if (line.Chosen is not null)
            {
                (selection, keys, mode) = (StickSelection.Keys, W11ppiCatalog.ReadChosen(line.Chosen), "chosen");
            }
            else if (line.All)
            {
                (selection, mode) = (StickSelection.All, "all");
            }
            selected = W11ppiCatalog.Select(catalog, selection, keys);
            unknown = keys.Where(k => catalog.All(p => p.Key != k)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Fail($"Could not read W11PPI's catalogue in {deploy}: {ex.Message}");
        }

        if (!line.Json)
            stdout.WriteLine($"{Output.Count(selected.Count, "program")} selected ({mode}). Through Pinget, source winget.{(line.Plan ? "   PLAN ONLY: nothing is downloaded or changed" : "")}");

        StickFiller filler = new(source);
        IReadOnlyList<StickItem> items;
        try
        {
            items = filler.Run(deploy, selected,
                new StickOptions { Plan = line.Plan, NoUpdate = line.NoUpdate, Force = line.Force },
                item =>
                {
                    if (line.Json)
                        return;
                    stdout.WriteLine($"  [{item.Action}] {item.Key}: {item.Detail}");
                    if (item.Saved is { } s)
                        stdout.WriteLine($"      saved {s.File} ({s.Size / 1048576.0:N1} MB, {(s.Args.Length > 0 ? "silent: " + s.Args : "silent by the engine")})");
                    if (item.Error is { } e)
                        stdout.WriteLine($"      FAILED {item.Key}: {e}");
                },
                cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return Fail($"Could not read the installer manifest: {ex.Message}");
        }

        List<StickItem> failed = items.Where(i => i.Error is not null).ToList();
        string? unknownError = unknown.Count > 0 ? "Not in the catalogue: " + string.Join(", ", unknown) : null;
        bool ok = failed.Count == 0 && unknownError is null;
        if (line.Json)
        {
            stdout.WriteLine(Output.ToJson(new JsonDocumentOut
            {
                Command = "download",
                Ok = ok,
                Downloads = items.Select(JsonDownloadOut.From).ToList(),
                Message = Summary(items),
                Error = unknownError,
            }));
        }
        else
        {
            stdout.WriteLine();
            stdout.WriteLine(Summary(items));
            List<string> left = items.Where(i => StickAction.LeftOnline(i.Action)).Select(i => $"{i.Key} ({i.Action})").ToList();
            if (left.Count > 0)
                stdout.WriteLine("Not saved. W11PPI installs these online: " + string.Join(", ", left));
            if (failed.Count > 0)
                stderr.WriteLine("Failed: " + string.Join("; ", failed.Select(i => $"{i.Key} ({i.Error})")));
        }
        if (unknownError is not null)
            stderr.WriteLine($"error: {unknownError}");
        return ok ? ExitCodes.Done : ExitCodes.Failed;
    }

    private static string Summary(IReadOnlyList<StickItem> items) =>
        "Summary: " + string.Join(", ", items.GroupBy(i => i.Action).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Count()} {g.Key}"));
}
