// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Globalization;

namespace Capio.Cli;

internal enum CapioCommand
{
    Help,
    Version,
    Updates,
    List,
    Search,
    Hold,
    Unhold,
    Holds,
    Confirm,
    Install,
    Update,
    Uninstall,
    Download,
}

/// <summary>capio.exe's command line, read by hand (no parser library: the exe stays small and plain).</summary>
internal sealed record CommandLine(CapioCommand Command)
{
    public const string DefaultSource = "winget";

    public bool Json { get; init; }
    public bool Verbose { get; init; }
    public bool IncludeHeld { get; init; }

    /// <summary>The package id (hold, unhold, confirm) or the search words.</summary>
    public string? Target { get; init; }

    public string Source { get; init; } = DefaultSource;
    public bool SourceGiven { get; init; }
    public string? SkipVersion { get; init; }
    public DateOnly? Until { get; init; }
    public int? Count { get; init; }
    public string? Version { get; init; }
    public string? Choco { get; init; }
    public string? ListFile { get; init; }
    public bool All { get; init; }
    public bool AcceptAgreements { get; init; }
    public bool Interactive { get; init; }

    /// <summary>download: W11PPI's Deploy folder.</summary>
    public string? W11ppi { get; init; }

    /// <summary>download: a wizard-made config.chosen.json whose ticked programs are saved.</summary>
    public string? Chosen { get; init; }

    /// <summary>download: just these catalogue keys.</summary>
    public IReadOnlyList<string> Ids { get; init; } = [];

    public bool Plan { get; init; }
    public bool NoUpdate { get; init; }
    public bool Force { get; init; }

    public const string Usage = """
        capio - Spoke-Capio: install programs and keep them up to date.

        Usage:
          capio updates [--include-held]                  programs that have an update
          capio list                                      installed programs the catalogues know
          capio search  <words> [--source <s>] [--count <n>]
          capio hold    <id> [--source <s>] [--skip <version> | --until <yyyy-mm-dd>]
          capio unhold  <id> [--source <s>]
          capio holds                                     programs that are held back
          capio confirm <id> [--source <s>]               say that a match by name is right
          capio install   <id> [--source <s>] [--version <v>] [--choco <id>] [--accept-agreements] [--interactive]
          capio install   --list <file.tsv> [--accept-agreements] [--interactive]
          capio update    <id> [--source <s>] | --all      [--accept-agreements] [--interactive]
          capio uninstall <id> [--source <s>] [--interactive]      starts at once, without a question
          capio download --w11ppi <Deploy folder> [--chosen <config.chosen.json> | --id <a,b> | --all]
                         [--plan] [--no-update] [--force]
          capio --version | --help

        Every command takes --json (one JSON document on stdout, schema 1; messages go to stderr)
        and --verbose (the package managers' diagnostic messages on stderr).
        --source is "winget" unless given. Programs are named by package id, never by name.

        WARNING: Capio asks no question before it installs, updates or uninstalls. Uninstallers run silently
        unless you add --interactive. Check the package id first with "capio list".

        A "check" in the Match column means that only the name links the installed program to that package.
        Capio does not update or uninstall it until you run "capio confirm <id>".

        Capio does not update a program that is held back. "capio hold" keeps a program back until you run
        "capio unhold". --skip keeps back one version only, and --until keeps the program back until that date.

        install, update and uninstall use Pinget first. If Pinget cannot start the installer, they use the
        system's winget. If that cannot start it, install uses Chocolatey's package (--choco, or the choco
        column of the list). To update or uninstall a program that Chocolatey installed, add
        --source chocolatey and run capio as administrator. Capio then lists the programs again to check the result.

        download saves the installers of W11PPI's programs in <Deploy folder>\Installers and keeps its
        manifest.json up to date, as W11PPI's Tools\Save-Installers.ps1 does. It uses Pinget and needs no winget.
        It saves the open-source programs of W11PPI's catalogue, unless --chosen, --id or --all chooses others.
        Capio checks each installer against the SHA-256 in its package's manifest before it replaces a file.
        --plan only shows what the command does. --no-update does not change saved programs. --force downloads
        everything again.

        Exit codes: 0 done, 1 failed, 2 bad command line, 3 no package manager could run.
        For update --all: 1 only when an update failed. Programs marked "check" are listed as refused.
        For install --list: 1 also when a program is refused (for example its agreements were not accepted).
        """;

    private static readonly Dictionary<string, CapioCommand> Commands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["updates"] = CapioCommand.Updates,
        ["upgrades"] = CapioCommand.Updates,
        ["list"] = CapioCommand.List,
        ["search"] = CapioCommand.Search,
        ["hold"] = CapioCommand.Hold,
        ["unhold"] = CapioCommand.Unhold,
        ["holds"] = CapioCommand.Holds,
        ["confirm"] = CapioCommand.Confirm,
        ["install"] = CapioCommand.Install,
        ["update"] = CapioCommand.Update,
        ["upgrade"] = CapioCommand.Update,
        ["uninstall"] = CapioCommand.Uninstall,
        ["remove"] = CapioCommand.Uninstall,
        ["download"] = CapioCommand.Download,
    };

    /// <summary>Which options each command takes (besides --json and --verbose).</summary>
    private static readonly Dictionary<CapioCommand, string[]> Allowed = new()
    {
        [CapioCommand.Updates] = ["--include-held"],
        [CapioCommand.List] = [],
        [CapioCommand.Search] = ["--source", "--count"],
        [CapioCommand.Hold] = ["--source", "--skip", "--until"],
        [CapioCommand.Unhold] = ["--source"],
        [CapioCommand.Holds] = [],
        [CapioCommand.Confirm] = ["--source"],
        [CapioCommand.Install] = ["--source", "--version", "--choco", "--list", "--accept-agreements", "--interactive"],
        [CapioCommand.Update] = ["--source", "--all", "--accept-agreements", "--interactive"],
        [CapioCommand.Uninstall] = ["--source", "--interactive"],
        [CapioCommand.Download] = ["--w11ppi", "--chosen", "--id", "--all", "--plan", "--no-update", "--force"],
    };

    /// <summary>Reads the arguments, or returns an error message for exit code 2.</summary>
    public static (CommandLine? Line, string? Error) Parse(IReadOnlyList<string> args)
    {
        CapioCommand? command = null;
        bool json = false, verbose = false, includeHeld = false, sourceGiven = false;
        bool all = false, acceptAgreements = false, interactive = false, plan = false, noUpdate = false, force = false;
        string? version = null, choco = null, listFile = null, w11ppi = null, chosen = null;
        List<string> ids = [];
        string source = DefaultSource;
        string? skip = null;
        DateOnly? until = null;
        int? count = null;
        List<string> words = [];
        List<string> options = [];

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            string lower = arg.ToLowerInvariant();

            if (lower is "--help" or "-h" or "-?" or "/?" or "help")
                return (new CommandLine(CapioCommand.Help), null);
            // "capio --version" shows capio's own version; after install, --version is the version to install.
            if (lower == "--version" && command is null)
                return (new CommandLine(CapioCommand.Version), null);

            if (!arg.StartsWith('-'))
            {
                if (command is null)
                {
                    if (!Commands.TryGetValue(arg, out CapioCommand found))
                        return (null, $"Unknown command: {arg}");
                    command = found;
                }
                else
                {
                    words.Add(arg);
                }
                continue;
            }

            options.Add(lower);
            switch (lower)
            {
                case "--json":
                    json = true;
                    break;
                case "--verbose" or "-v":
                    verbose = true;
                    break;
                case "--include-held":
                    includeHeld = true;
                    break;
                case "--all":
                    all = true;
                    break;
                case "--accept-agreements" or "--accept-package-agreements":
                    acceptAgreements = true;
                    options[^1] = "--accept-agreements";
                    break;
                case "--interactive":
                    interactive = true;
                    break;
                case "--plan":
                    plan = true;
                    break;
                case "--no-update":
                    noUpdate = true;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--source" or "--skip" or "--until" or "--count" or "--version" or "--choco" or "--list"
                    or "--w11ppi" or "--chosen" or "--id":
                    if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        return (null, $"{arg} needs a value.");
                    string value = args[++i].Trim();
                    switch (lower)
                    {
                        case "--source":
                            source = value;
                            sourceGiven = true;
                            break;
                        case "--skip":
                            skip = value;
                            break;
                        case "--version":
                            version = value;
                            break;
                        case "--choco":
                            choco = value;
                            break;
                        case "--list":
                            listFile = value;
                            break;
                        case "--w11ppi":
                            w11ppi = value;
                            break;
                        case "--chosen":
                            chosen = value;
                            break;
                        case "--id":
                            ids.AddRange(value.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                            break;
                        case "--until":
                            if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
                                return (null, $"--until needs a date as yyyy-mm-dd, not {value}");
                            until = date;
                            break;
                        case "--count":
                            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1)
                                return (null, $"--count needs a whole number above 0, not {value}");
                            count = n;
                            break;
                    }
                    break;
                default:
                    return (null, $"Unknown option: {arg}");
            }
        }

        if (command is not { } cmd)
            return (null, "No command given.");

        string[] allowed = Allowed[cmd];
        if (options.FirstOrDefault(o => o is not ("--json" or "--verbose" or "-v") && !allowed.Contains(o)) is { } wrong)
            return (null, $"{Name(cmd)} does not take {wrong}.");
        if (skip is not null && until is not null)
            return (null, "Give --skip or --until, not both.");

        string? target = null;
        switch (cmd)
        {
            case CapioCommand.Search:
                if (words.Count == 0)
                    return (null, "search needs words to look for.");
                target = string.Join(' ', words);
                break;
            case CapioCommand.Update when all:
                if (words.Count > 0)
                    return (null, "Give a package id or --all, not both.");
                if (sourceGiven)
                    return (null, "update --all does not take --source.");
                break;
            case CapioCommand.Install when listFile is not null:
                if (words.Count > 0 || sourceGiven || version is not null || choco is not null)
                    return (null, "install --list takes the programs from the file: no id, --source, --version or --choco.");
                break;
            case CapioCommand.Download:
                if (words.Count > 0)
                    return (null, $"Unexpected argument: {words[0]} (download takes --w11ppi <Deploy folder>).");
                if (w11ppi is null)
                    return (null, "download needs --w11ppi <Deploy folder>: the W11PPI Deploy folder to save the installers in.");
                if ((chosen is not null ? 1 : 0) + (ids.Count > 0 ? 1 : 0) + (all ? 1 : 0) > 1)
                    return (null, "Give one of --chosen, --id or --all.");
                if (noUpdate && force)
                    return (null, "Give --no-update or --force, not both.");
                break;
            case CapioCommand.Install when choco is not null && words.Count == 0 && !sourceGiven && version is null:
                // Chocolatey-only: capio install --choco firefox
                break;
            case CapioCommand.Hold or CapioCommand.Unhold or CapioCommand.Confirm or CapioCommand.Install or CapioCommand.Update or CapioCommand.Uninstall:
                if (words.Count != 1)
                    return (null, $"{Name(cmd)} needs one package id (for example Mozilla.Firefox).");
                target = words[0];
                break;
            default:
                if (words.Count > 0)
                    return (null, $"Unexpected argument: {words[0]}");
                break;
        }

        return (new CommandLine(cmd)
        {
            Json = json,
            Verbose = verbose,
            IncludeHeld = includeHeld,
            Target = target,
            Source = source,
            SourceGiven = sourceGiven,
            SkipVersion = skip,
            Until = until,
            Count = count,
            Version = version,
            Choco = choco,
            ListFile = listFile,
            All = all,
            AcceptAgreements = acceptAgreements,
            Interactive = interactive,
            W11ppi = w11ppi,
            Chosen = chosen,
            Ids = ids,
            Plan = plan,
            NoUpdate = noUpdate,
            Force = force,
        }, null);
    }

    public static string Name(CapioCommand command) => command.ToString().ToLowerInvariant();
}
