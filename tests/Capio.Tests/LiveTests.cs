// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine;
using Capio.Engine.Holds;
using Capio.Engine.Packages;

namespace Capio.Tests;

/// <summary>
/// Runs against this PC's real programs and the internet. Skipped unless CAPIO_LIVE_TESTS=1, so the normal test run
/// stays offline and does not depend on what is installed.
/// </summary>
public class LiveTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("CAPIO_LIVE_TESTS") == "1";

    [Fact]
    public async Task Finds_updates_on_this_pc_through_pinget()
    {
        if (!Enabled)
            return;

        string state = Path.Combine(Path.GetTempPath(), "capio-live-" + Guid.NewGuid().ToString("N"));
        using var engine = new ProgramsEngine(state: new StateStore(state));
        var result = await engine.FindUpdatesAsync();

        Assert.Empty(result.FailedManagers);
        Assert.All(result.Items, u =>
        {
            Assert.Contains(u.Key.Manager, new[] { "pinget", "chocolatey" });   // Chocolatey's own packages since slice 4
            Assert.False(string.IsNullOrWhiteSpace(u.AvailableVersion));
            Assert.False(string.IsNullOrWhiteSpace(u.Installed.LocalId));
            Assert.NotEqual(MatchConfidence.Unchecked, u.Installed.Match);
        });
    }
}
