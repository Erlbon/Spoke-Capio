// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.
//
// The command lines follow UniGetUI's WinGet operation helper (MIT, Copyright (c) 2025 Martí Climent:
// src/UniGetUI.PackageEngine.Managers.WinGet/Helpers/WinGetPkgOperationHelper.cs, _getOperationParameters):
// --id <id> --exact --source <source>, --accept-source-agreements --disable-interactivity, --silent or --interactive,
// --include-unknown on upgrade, --version on uninstall. See THIRD-PARTY-NOTICES.md.

using System.Diagnostics;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Engine.Managers.WinGet;

/// <summary>Starts a program and waits for it; a seam so tests need not run winget.</summary>
public interface IProcessRunner
{
    /// <summary>Runs <paramref name="fileName"/> with the arguments and returns its exit code and output.</summary>
    Task<(int ExitCode, string Output)> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

/// <summary>
/// How long a package manager's program may run before it is stopped, so a hung choco or winget can never hold the one
/// lock for program work for ever (Roda's shell robustness design, finding E6). An installer is given a long time: one
/// stopped half-way can leave a program half installed, which is worse than waiting; a list or search a short one.
/// </summary>
public static class ProcessLimits
{
    /// <summary>A list, search or check.</summary>
    public static readonly TimeSpan Query = TimeSpan.FromMinutes(10);

    /// <summary>A silent install, update or uninstall.</summary>
    public static readonly TimeSpan SilentAction = TimeSpan.FromMinutes(60);

    /// <summary>One that shows the installer's own windows: the person may be reading them.</summary>
    public static readonly TimeSpan InteractiveAction = TimeSpan.FromHours(4);

    /// <summary>The limit for one run of choco or winget, from its arguments.</summary>
    public static TimeSpan For(IReadOnlyList<string> arguments)
    {
        string verb = arguments.Count > 0 ? arguments[0].ToLowerInvariant() : "";
        if (verb is not ("install" or "upgrade" or "uninstall"))
            return Query;
        bool interactive = arguments.Any(a => a.Equals("--interactive", StringComparison.OrdinalIgnoreCase)
            || a.Equals("--notsilent", StringComparison.OrdinalIgnoreCase));
        return interactive ? InteractiveAction : SilentAction;
    }
}

/// <summary>A package manager's program ran past its time limit and was stopped, with everything it had started.</summary>
public sealed class ProcessTimedOutException(string program, TimeSpan limit)
    : TimeoutException($"{Path.GetFileName(program)} did not finish within {Describe(limit)} and was stopped.")
{
    public TimeSpan Limit { get; } = limit;

    private static string Describe(TimeSpan limit) =>
        limit.TotalHours >= 1 && limit.TotalMinutes % 60 == 0 ? Count(limit.TotalHours, "hour")
        : limit.TotalMinutes >= 1 ? Count(limit.TotalMinutes, "minute")
        : Count(limit.TotalSeconds, "second");

    private static string Count(double n, string unit) => $"{n:0} {unit}" + (Math.Round(n) == 1 ? "" : "s");

    /// <summary>What a manager reports for an install, update or uninstall that was stopped: started (something may
    /// have changed; the engine's after-check looks), and failed.</summary>
    internal ActionResult ToActionResult() => new() { Started = true, Success = false, Messages = [Message] };
}

internal sealed class ProcessRunner(Func<IReadOnlyList<string>, TimeSpan> limitFor) : IProcessRunner
{
    public ProcessRunner() : this(ProcessLimits.For)
    {
    }

    /// <summary>The last 15 lines of a program's output that hold a letter or digit (progress bars and spinners dropped).</summary>
    internal static List<string> LastLines(string output) => output
        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(line => line.Any(char.IsLetterOrDigit))
        .TakeLast(15)
        .ToList();

    public async Task<(int ExitCode, string Output)> RunAsync(
        string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ProcessStartInfo start = new(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        TimeSpan limit = limitFor(arguments);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{fileName} did not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        // An installer is not stopped because the caller stopped waiting (cancelling is checked before the start), only
        // when it runs past its time limit: then it and everything it started are ended (E6). The limit also covers
        // reading its output to the end: a program it started and left running may hold that open after it exits.
        using (CancellationTokenSource overrun = new(limit))
        {
            try
            {
                await process.WaitForExitAsync(overrun.Token).ConfigureAwait(false);
                await Task.WhenAll(output, error).WaitAsync(overrun.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (overrun.IsCancellationRequested)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // It ended on its own just now, or a part of the tree could not be ended. A program left running
                    // after it exited is not in its tree any more and is left alone: it may be the one just installed.
                }
                throw new ProcessTimedOutException(fileName, limit);
            }
        }
        return (process.ExitCode, (await output.ConfigureAwait(false)) + (await error.ConfigureAwait(false)));
    }
}

/// <summary>
/// The backup manager: the system's winget.exe, used when Pinget could not start an installer (an error before the
/// installer ran, for example an installer that needs administrator rights, which winget asks for itself).
/// </summary>
public sealed class WingetCli : IPackageInstaller
{
    /// <summary>APPINSTALLER_CLI_ERROR_UPDATE_NOT_APPLICABLE: no newer version applies.</summary>
    internal const int UpdateNotApplicable = unchecked((int)0x8A15002B);

    /// <summary>APPINSTALLER_CLI_ERROR_PACKAGE_ALREADY_INSTALLED.</summary>
    internal const int PackageAlreadyInstalled = unchecked((int)0x8A150061);

    private readonly IProcessRunner _runner;
    private readonly Func<string?> _locate;

    public WingetCli() : this(new ProcessRunner(), Locate)
    {
    }

    public WingetCli(IProcessRunner runner, Func<string?> locate)
    {
        _runner = runner;
        _locate = locate;
    }

    public string Name => "winget";

    /// <summary>winget's own sources only.</summary>
    public bool Handles(string source) =>
        source.Equals("winget", StringComparison.OrdinalIgnoreCase) || source.Equals("msstore", StringComparison.OrdinalIgnoreCase);

    public Task<ActionResult> InstallAsync(
        string source, string id, string? version, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunAsync(InstallArguments(source, id, version, options), cancellationToken);

    public Task<ActionResult> UpdateAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunAsync(UpdateArguments(installed, options), cancellationToken);

    public Task<ActionResult> UninstallAsync(InstalledPackage installed, ActionOptions options, CancellationToken cancellationToken = default) =>
        RunAsync(UninstallArguments(installed, options), cancellationToken);

    internal static List<string> InstallArguments(string source, string id, string? version, ActionOptions options)
    {
        List<string> args = ["install", .. Common(source, id, options)];
        if (!string.IsNullOrWhiteSpace(version))
            args.AddRange(["--version", version]);
        if (options.AcceptPackageAgreements)
            args.Add("--accept-package-agreements");
        return args;
    }

    internal static List<string> UpdateArguments(InstalledPackage installed, ActionOptions options)
    {
        List<string> args = ["upgrade", .. Common(installed.Key.Source, installed.Key.Id, options), "--include-unknown"];
        if (options.AcceptPackageAgreements)
            args.Add("--accept-package-agreements");
        return args;
    }

    internal static List<string> UninstallArguments(InstalledPackage installed, ActionOptions options)
    {
        List<string> args = ["uninstall", .. Common(installed.Key.Source, installed.Key.Id, options)];
        // The installed version narrows it to this copy when several versions are installed side by side.
        if (!string.IsNullOrWhiteSpace(installed.InstalledVersion)
            && !installed.InstalledVersion.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            args.AddRange(["--version", installed.InstalledVersion]);
        return args;
    }

    private static IEnumerable<string> Common(string source, string id, ActionOptions options) =>
    [
        "--id", id, "--exact", "--source", source,
        "--accept-source-agreements", "--disable-interactivity",
        options.Interactive ? "--interactive" : "--silent",
    ];

    private async Task<ActionResult> RunAsync(List<string> arguments, CancellationToken cancellationToken)
    {
        // Throwing here (no winget) means "not started": the engine reports it with the other managers' errors.
        string winget = _locate() ?? throw new InvalidOperationException("winget.exe was not found on this PC.");
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            (int exitCode, string output) = await _runner.RunAsync(winget, arguments, cancellationToken).ConfigureAwait(false);
            return ToActionResult(exitCode, output);
        }
        catch (ProcessTimedOutException ex)
        {
            return ex.ToActionResult();
        }
    }

    internal static ActionResult ToActionResult(int exitCode, string output)
    {
        List<string> lines = ProcessRunner.LastLines(output);

        return exitCode switch
        {
            0 => new ActionResult { Started = true, Success = true, ExitCode = 0, Messages = lines },
            // Installer exit codes Windows uses for "done, restart needed".
            3010 or 1641 => new ActionResult { Started = true, Success = true, ExitCode = exitCode, RebootRequired = true, Messages = lines },
            UpdateNotApplicable or PackageAlreadyInstalled =>
                new ActionResult { Started = false, Success = true, NoOp = true, ExitCode = exitCode, Messages = lines },
            _ => new ActionResult { Started = true, Success = false, ExitCode = exitCode, Messages = [.. lines, $"winget exit code 0x{exitCode:X8}"] },
        };
    }

    /// <summary>winget.exe on PATH, or in the user's WindowsApps folder (where the App Installer puts it).</summary>
    public static string? Locate()
    {
        IEnumerable<string> candidates = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim('"'), "winget.exe"))
            .Append(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe"));
        foreach (string candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException)
            {
                // A malformed PATH entry.
            }
        }
        return null;
    }
}
