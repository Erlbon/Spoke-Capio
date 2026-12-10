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

internal sealed class ProcessRunner : IProcessRunner
{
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

        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{fileName} did not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        // An installer is never killed half-way: cancelling stops waiting for nothing. It is checked before the start.
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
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
        (int exitCode, string output) = await _runner.RunAsync(winget, arguments, cancellationToken).ConfigureAwait(false);
        return ToActionResult(exitCode, output);
    }

    internal static ActionResult ToActionResult(int exitCode, string output)
    {
        List<string> lines = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Any(char.IsLetterOrDigit)) // drop progress bars and spinners
            .TakeLast(15)
            .ToList();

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
