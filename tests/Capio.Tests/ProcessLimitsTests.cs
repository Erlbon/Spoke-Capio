// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using Capio.Engine.Managers.Chocolatey;
using Capio.Engine.Managers.WinGet;
using Capio.Engine.Operations;
using Capio.Engine.Packages;

namespace Capio.Tests;

/// <summary>A hung choco or winget is stopped after a time limit instead of holding the program lock for ever (E6).</summary>
public class ProcessLimitsTests
{
    [Fact]
    public void Lists_and_searches_get_the_short_limit()
    {
        Assert.Equal(ProcessLimits.Query, ProcessLimits.For(["list", "--limit-output"]));
        Assert.Equal(ProcessLimits.Query, ProcessLimits.For(["outdated"]));
        Assert.Equal(ProcessLimits.Query, ProcessLimits.For([]));
    }

    [Fact]
    public void Installers_get_a_long_limit_and_a_longer_one_when_their_windows_show()
    {
        Assert.Equal(ProcessLimits.SilentAction,
            ProcessLimits.For(WingetCli.InstallArguments("winget", "Mozilla.Firefox", null, new ActionOptions())));
        Assert.Equal(ProcessLimits.InteractiveAction,
            ProcessLimits.For(WingetCli.InstallArguments("winget", "Mozilla.Firefox", null, new ActionOptions { Interactive = true })));
        Assert.Equal(ProcessLimits.InteractiveAction, ProcessLimits.For(["uninstall", "git", "-y", "--notsilent"]));
        Assert.True(ProcessLimits.SilentAction > ProcessLimits.Query);
    }

    [Fact]
    public async Task A_program_past_its_limit_is_stopped_with_its_children()
    {
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var runner = new ProcessRunner(_ => TimeSpan.FromSeconds(1));
        Stopwatch clock = Stopwatch.StartNew();

        var ex = await Assert.ThrowsAsync<ProcessTimedOutException>(() =>
            runner.RunAsync(cmd, ["/c", "ping", "-n", "60", "127.0.0.1"], CancellationToken.None));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"took {clock.Elapsed}");
        Assert.Equal(TimeSpan.FromSeconds(1), ex.Limit);
        Assert.Contains("cmd.exe", ex.Message);
    }

    [Fact]
    public async Task A_program_left_running_that_holds_the_output_open_cannot_outlast_the_limit()
    {
        // cmd exits at once, but the ping it started in the background keeps cmd's output open for about 5 s.
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var runner = new ProcessRunner(_ => TimeSpan.FromSeconds(1));
        Stopwatch clock = Stopwatch.StartNew();

        await Assert.ThrowsAsync<ProcessTimedOutException>(() =>
            runner.RunAsync(cmd, ["/c", "start", "/b", "ping", "-n", "6", "127.0.0.1"], CancellationToken.None));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task A_program_within_its_limit_answers_as_before()
    {
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var runner = new ProcessRunner(_ => TimeSpan.FromSeconds(30));
        (int exitCode, string output) = await runner.RunAsync(cmd, ["/c", "echo", "hello"], CancellationToken.None);
        Assert.Equal(0, exitCode);
        Assert.Contains("hello", output);
    }

    private sealed class HungRunner : IProcessRunner
    {
        public Task<(int ExitCode, string Output)> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct) =>
            throw new ProcessTimedOutException(fileName, TimeSpan.FromMinutes(60));
    }

    [Fact]
    public async Task A_stopped_install_is_reported_as_started_and_failed()
    {
        var winget = new WingetCli(new HungRunner(), () => @"C:\winget.exe");
        ActionResult r = await winget.InstallAsync("winget", "Some.App", null, new ActionOptions());
        Assert.True(r.Started);
        Assert.False(r.Success);
        Assert.Contains(r.Messages, m => m.Contains("within 1 hour", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stopped_choco_action_is_reported_the_same_way()
    {
        var choco = new ChocolateyManager(new HungRunner(), () => @"C:\choco.exe", () => true, null);
        ActionResult r = await choco.InstallAsync("chocolatey", "git", null, new ActionOptions());
        Assert.True(r.Started);
        Assert.False(r.Success);
    }
}
