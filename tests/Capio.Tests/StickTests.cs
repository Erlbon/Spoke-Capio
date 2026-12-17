// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Capio.Cli;
using Capio.Engine.Stick;

namespace Capio.Tests;

/// <summary>capio download --w11ppi: W11PPI's catalogue, its manifest, and Save-Installers' decisions.</summary>
public sealed class StickTests : IDisposable
{
    private readonly string _deploy = Path.Combine(Path.GetTempPath(), "capio-stick-" + Guid.NewGuid().ToString("N"));

    public StickTests()
    {
        Directory.CreateDirectory(Path.Combine(_deploy, "Packs"));
        File.WriteAllText(Path.Combine(_deploy, "config.json"), """
            { "computer_name": "x", "software": { "dev": [ { "manager": "choco", "id": "old", "license": "MIT" } ] } }
            """);
        File.WriteAllText(Path.Combine(_deploy, "Packs", "10-tools.json"), """
            { "category": "tools", "packages": [
              { "manager": "pinget", "id": "putty", "license": "MIT", "sources": { "pinget": "PuTTY.PuTTY", "choco": "putty" } },
              { "manager": "pinget", "id": "chrome", "license": "freeware", "sources": { "pinget": "Google.Chrome" } },
              { "manager": "choco", "id": "filezilla", "license": "GPL-2.0" },
              { "manager": "pinget", "id": "compose", "license": "Apache-2.0", "depends_on": ["cli"], "sources": { "winget": "Docker.DockerCompose" } },
              { "manager": "pinget", "id": "cli", "license": "proprietary", "sources": { "pinget": "Docker.DockerCLI" } },
              { "manager": "pinget", "id": "Plain.Id", "license": "MIT" },
            ] }
            """);
        File.WriteAllText(Path.Combine(_deploy, "Packs", "20-dev.json"), """
            { "category": "dev", "packages": [ { "manager": "pinget", "id": "old", "license": "freeware", "sources": { "pinget": "Old.New" } } ] }
            """);
        File.WriteAllText(Path.Combine(_deploy, "Packs", "_example.json"), "not even json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_deploy, recursive: true); } catch (IOException) { }
    }

    // ── The catalogue ──

    [Fact]
    public void Catalogue_is_read_like_W11PPIs_Import_Catalog()
    {
        IReadOnlyList<StickProgram> catalog = W11ppiCatalog.Read(_deploy);

        // config's categories first, a pack's package replacing the config's of the same id; _ files left out
        Assert.Equal(["old", "putty", "chrome", "filezilla", "compose", "cli", "Plain.Id"], catalog.Select(p => p.Key));
        StickProgram old = catalog[0];
        Assert.Equal("Old.New", old.WingetId);
        Assert.Equal("freeware", old.License);

        Assert.Equal("PuTTY.PuTTY", catalog.Single(p => p.Key == "putty").WingetId);
        Assert.Equal("Docker.DockerCompose", catalog.Single(p => p.Key == "compose").WingetId);
        Assert.Null(catalog.Single(p => p.Key == "filezilla").WingetId);
        Assert.Equal("Plain.Id", catalog.Single(p => p.Key == "Plain.Id").WingetId);
    }

    [Fact]
    public void Selection_takes_open_programs_by_default_and_brings_dependencies_along()
    {
        IReadOnlyList<StickProgram> catalog = W11ppiCatalog.Read(_deploy);

        Assert.Equal(["putty", "filezilla", "compose", "cli", "Plain.Id"],
            W11ppiCatalog.Select(catalog, StickSelection.Open).Select(p => p.Key));
        Assert.Equal(7, W11ppiCatalog.Select(catalog, StickSelection.All).Count);
        Assert.Equal(["compose", "cli"], W11ppiCatalog.Select(catalog, StickSelection.Keys, ["compose", "nothing"]).Select(p => p.Key));
    }

    [Fact]
    public void A_wizard_config_names_its_programs_by_key_or_id()
    {
        string chosen = Path.Combine(_deploy, "config.chosen.json");
        File.WriteAllText(chosen, """{ "software": { "tools": [ { "id": "PuTTY.PuTTY", "key": "putty" }, { "id": "chrome" } ] } }""");

        Assert.Equal(["putty", "chrome"], W11ppiCatalog.ReadChosen(chosen));
    }

    [Fact]
    public void A_folder_without_config_is_refused()
    {
        Assert.Throws<FileNotFoundException>(() => W11ppiCatalog.Read(Path.Combine(_deploy, "Packs")));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("")]
    [InlineData("a/b")]
    public void A_key_that_is_not_a_folder_name_is_refused_before_anything_can_be_deleted(string id)
    {
        File.WriteAllText(Path.Combine(_deploy, "Packs", "30-bad.json"),
            $$"""{ "category": "bad", "packages": [ { "manager": "pinget", "id": "{{id}}" } ] }""");

        Assert.Throws<InvalidDataException>(() => W11ppiCatalog.Read(_deploy));
    }

    // ── W11PPI's rules ──

    [Theory]
    [InlineData(null, false, "1.0", "exe", false, false, false, "download")]
    [InlineData("1.0", false, "1.0", "exe", false, false, false, "repair")]
    [InlineData("1.0", true, "1.0", "exe", false, false, false, "current")]
    [InlineData("1.0", true, "1.0", "exe", false, false, true, "update")]
    [InlineData("1.0", true, "2.0", "exe", false, false, false, "update")]
    [InlineData("1.0", true, "2.0", "exe", false, true, false, "kept")]
    [InlineData(null, false, "1.0", "zip", false, false, false, "unsupported")]
    [InlineData(null, false, "1.0", "msstore", false, false, false, "unsupported")]
    [InlineData(null, false, "1.0", "exe", true, false, false, "prohibited")]
    public void Actions_follow_Get_InstallerAction(string? saved, bool fileOk, string latest, string type, bool prohibited, bool noUpdate, bool force, string expected)
    {
        (string, string, string)? entry = saved is null ? null : (saved, "Installers\\x\\x.exe", "");
        Assert.Equal(expected, StickFiller.ActionFor(entry, fileOk, new LatestInstaller(latest, type, prohibited), noUpdate, force));
        Assert.Equal("notfound", StickFiller.ActionFor(entry, fileOk, null, noUpdate, force));
    }

    [Theory]
    [InlineData("wix", "", "a.msi", true, "")]
    [InlineData("msix", "", "a.msixbundle", true, "")]
    [InlineData("zip", "", "a.zip", false, "")]
    [InlineData("nullsoft", "", "a.exe", true, "/S")]
    [InlineData("inno", "", "a.exe", true, "/VERYSILENT /NORESTART /SP-")]
    [InlineData("burn", "", "a.exe", true, "/quiet /norestart")]
    [InlineData("exe", "-s", "a.exe", true, "-s")]
    [InlineData("exe", "", "a.exe", false, "")]
    public void Silent_switches_follow_Get_InstallerSupport(string type, string silent, string file, bool supported, string args)
    {
        var result = InstallerSupport.For(type, silent, file);
        Assert.Equal(supported, result.Supported);
        Assert.Equal(args, result.Args);
    }

    [Fact]
    public void The_downloaded_manifest_is_read_with_W11PPIs_patterns()
    {
        DownloadedManifest m = DownloadedManifest.Parse(Yaml("Foo.Bar", "1.2", "inno", "ABC123", silent: "/SP- /VERYSILENT"));
        Assert.Equal(("Foo.Bar", "1.2", "MIT", "inno", "ABC123", "/SP- /VERYSILENT"), (m.Id, m.Version, m.License, m.Type, m.Sha256, m.Silent));
    }

    // ── Saving ──

    [Fact]
    public void Saves_the_installer_and_writes_W11PPIs_manifest_keeping_other_entries()
    {
        WriteManifest("""{ "note": "x", "installers": [ { "key": "handmade", "file": "Installers\\handmade\\h.exe", "sha256": "AA", "extra": 1 } ] }""");
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi");

        IReadOnlyList<StickItem> items = Fill(source, "putty");

        StickItem item = Assert.Single(items);
        Assert.Equal("download", item.Action);
        Assert.Null(item.Error);
        string file = Path.Combine(_deploy, "Installers", "putty", "PuTTY.PuTTY_0.85_X64_wix.msi");
        Assert.True(File.Exists(file));
        Assert.False(Directory.Exists(Path.Combine(_deploy, "Installers", "putty.new")));

        JsonArray list = (JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(_deploy, "Installers", "manifest.json")))!["installers"]!;
        Assert.Equal(1, list[0]!["extra"]!.GetValue<int>());
        JsonObject saved = (JsonObject)list[1]!;
        Assert.Equal(["key", "winget", "version", "file", "sha256", "size", "license", "winget_license", "installer_type", "args", "saved"],
            saved.Select(p => p.Key));
        Assert.Equal(@"Installers\putty\PuTTY.PuTTY_0.85_X64_wix.msi", saved["file"]!.GetValue<string>());
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))), saved["sha256"]!.GetValue<string>());
        Assert.Equal("MIT", saved["license"]!.GetValue<string>());
        Assert.Equal("2026-12-10", saved["saved"]!.GetValue<string>());
        Assert.False(File.ReadAllBytes(Path.Combine(_deploy, "Installers", "manifest.json")).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
    }

    [Fact]
    public void Run_again_it_leaves_current_ones_updates_newer_and_repairs_changed_files()
    {
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi");
        source.Offer("Plain.Id", "1.0", "nullsoft", ".exe");
        Fill(source, "putty", "Plain.Id");

        source.Offer("PuTTY.PuTTY", "0.86", "wix", ".msi");
        File.WriteAllText(Directory.GetFiles(Path.Combine(_deploy, "Installers", "Plain.Id"), "*.exe")[0], "tampered");

        IReadOnlyList<StickItem> items = Fill(source, "putty", "Plain.Id");
        Assert.Equal(["update", "repair"], items.Select(i => i.Action));
        Assert.True(File.Exists(Path.Combine(_deploy, "Installers", "putty", "PuTTY.PuTTY_0.86_X64_wix.msi")));
        Assert.False(File.Exists(Path.Combine(_deploy, "Installers", "putty", "PuTTY.PuTTY_0.85_X64_wix.msi")));

        Assert.Equal(["current", "current"], Fill(source, "putty", "Plain.Id").Select(i => i.Action));
        Assert.Equal(2, source.Downloads.Count(d => d == "PuTTY.PuTTY"));
    }

    [Fact]
    public void A_download_whose_hash_differs_is_refused_and_the_saved_file_kept()
    {
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi");
        Fill(source, "putty");
        string before = File.ReadAllText(Path.Combine(_deploy, "Installers", "manifest.json"));

        source.Offer("PuTTY.PuTTY", "0.86", "wix", ".msi", wrongHash: true);
        StickItem item = Assert.Single(Fill(source, "putty"));

        Assert.Equal("update", item.Action);
        Assert.Contains("SHA256 of the download", item.Error);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_deploy, "Installers", "manifest.json")));
        Assert.True(File.Exists(Path.Combine(_deploy, "Installers", "putty", "PuTTY.PuTTY_0.85_X64_wix.msi")));
        Assert.False(Directory.Exists(Path.Combine(_deploy, "Installers", "putty.new")));
    }

    [Fact]
    public void A_failed_lookup_is_an_error_and_the_command_exits_1()
    {
        FakeSource source = new() { LookupError = new HttpRequestException("no network") };
        StringWriter stdout = new(), stderr = new();
        CommandLine line = CommandLine.Parse(["download", "--w11ppi", _deploy, "--id", "putty", "--json"]).Line!;

        int exit = Download.Run(line, source, CancellationToken.None, stdout, stderr);

        Assert.Equal(1, exit);
        JsonObject doc = (JsonObject)JsonNode.Parse(stdout.ToString())!;
        Assert.False(doc["ok"]!.GetValue<bool>());
        Assert.Equal("no network", doc["downloads"]![0]!["error"]!.GetValue<string>());
    }

    [Fact]
    public void A_manifest_without_a_hash_is_refused()
    {
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi", noHash: true);
        Assert.Contains("no SHA-256", Assert.Single(Fill(source, "putty")).Error);
        Assert.False(File.Exists(Path.Combine(_deploy, "Installers", "manifest.json")));
    }

    [Fact]
    public void Inno_installers_get_the_switches_winget_would_write()
    {
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "inno", ".exe");
        Assert.Equal("/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART", Assert.Single(Fill(source, "putty")).Saved!.Args);
    }

    [Fact]
    public void Programs_without_an_installer_to_save_are_listed_and_nothing_is_downloaded()
    {
        FakeSource source = new();
        source.Offer("Google.Chrome", "1", "exe", ".exe", prohibited: true);
        source.Offer("Docker.DockerCLI", "1", "zip", ".zip", nested: "portable");

        IReadOnlyList<StickItem> items = new StickFiller(source).Run(_deploy,
            W11ppiCatalog.Select(W11ppiCatalog.Read(_deploy), StickSelection.Keys, ["chrome", "cli", "filezilla", "old"]),
            new StickOptions { Today = new DateOnly(2026, 12, 10) });

        string Action(string key) => items.Single(i => i.Key == key).Action;
        Assert.Equal("no winget id", Action("filezilla"));
        Assert.Equal("prohibited", Action("chrome"));
        Assert.Equal("notfound", Action("old"));
        Assert.Equal("unsupported", Action("cli"));
        Assert.Equal("portable (zip): nothing to run silently", items.Single(i => i.Key == "cli").Detail);
        Assert.Empty(source.Downloads);
    }

    [Fact]
    public void Plan_downloads_and_changes_nothing()
    {
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi");
        StickItem item = Assert.Single(new StickFiller(source).Run(_deploy,
            W11ppiCatalog.Select(W11ppiCatalog.Read(_deploy), StickSelection.Keys, ["putty"]), new StickOptions { Plan = true }));

        Assert.Equal("download", item.Action);
        Assert.Empty(source.Downloads);
        Assert.False(Directory.Exists(Path.Combine(_deploy, "Installers")));
    }

    // ── The command ──

    [Fact]
    public void The_command_line_takes_download_with_its_options()
    {
        var (line, error) = CommandLine.Parse(["download", "--w11ppi", @"E:\Deploy", "--id", "putty,git", "--plan"]);
        Assert.Null(error);
        Assert.Equal(CapioCommand.Download, line!.Command);
        Assert.Equal(@"E:\Deploy", line.W11ppi);
        Assert.Equal(["putty", "git"], line.Ids);
        Assert.True(line.Plan);

        Assert.Contains("--w11ppi", CommandLine.Parse(["download"]).Error);
        Assert.Contains("one of", CommandLine.Parse(["download", "--w11ppi", "x", "--all", "--id", "a"]).Error);
        Assert.Contains("not both", CommandLine.Parse(["download", "--w11ppi", "x", "--force", "--no-update"]).Error);
        Assert.Contains("does not take", CommandLine.Parse(["install", "Foo.Bar", "--plan"]).Error);
    }

    [Fact]
    public void The_command_writes_one_json_document_and_fails_when_a_download_failed()
    {
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi");
        source.Offer("Plain.Id", "1", "wix", ".msi", wrongHash: true);
        StringWriter stdout = new(), stderr = new();
        CommandLine line = CommandLine.Parse(["download", "--w11ppi", _deploy, "--id", "putty,Plain.Id,filezilla", "--json"]).Line!;

        int exit = Download.Run(line, source, CancellationToken.None, stdout, stderr);

        Assert.Equal(1, exit);
        JsonObject doc = (JsonObject)JsonNode.Parse(stdout.ToString())!;
        Assert.Equal("download", doc["command"]!.GetValue<string>());
        Assert.False(doc["ok"]!.GetValue<bool>());
        JsonArray downloads = (JsonArray)doc["downloads"]!;
        Assert.Equal(3, downloads.Count);
        Assert.NotNull(downloads.Single(d => d!["key"]!.GetValue<string>() == "putty")!["saved"]);
        Assert.NotNull(downloads.Single(d => d!["key"]!.GetValue<string>() == "Plain.Id")!["error"]);
    }

    [Fact]
    public void A_key_the_catalogue_does_not_have_fails_the_command_but_the_others_are_still_saved()
    {
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi");
        StringWriter stdout = new(), stderr = new();
        CommandLine line = CommandLine.Parse(["download", "--w11ppi", _deploy, "--id", "putty,gti", "--json"]).Line!;

        int exit = Download.Run(line, source, CancellationToken.None, stdout, stderr);

        Assert.Equal(1, exit);
        JsonObject doc = (JsonObject)JsonNode.Parse(stdout.ToString())!;
        Assert.False(doc["ok"]!.GetValue<bool>());
        Assert.Contains("gti", doc["error"]!.GetValue<string>());
        Assert.Equal(["PuTTY.PuTTY"], source.Downloads);
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("""{ "note": "no list here" }""")]
    public void A_manifest_that_cannot_be_read_stops_the_run_and_is_not_overwritten(string damaged)
    {
        WriteManifest(damaged);
        FakeSource source = new();
        source.Offer("PuTTY.PuTTY", "0.85", "wix", ".msi");
        StringWriter stdout = new(), stderr = new();
        CommandLine line = CommandLine.Parse(["download", "--w11ppi", _deploy, "--id", "putty", "--json"]).Line!;

        int exit = Download.Run(line, source, CancellationToken.None, stdout, stderr);

        Assert.Equal(1, exit);
        Assert.Contains("manifest.json cannot be read", ((JsonObject)JsonNode.Parse(stdout.ToString())!)["error"]!.GetValue<string>());
        Assert.Equal(damaged, File.ReadAllText(Path.Combine(_deploy, "Installers", "manifest.json")));
        Assert.Empty(source.Downloads);
    }

    // ── Helpers ──

    private IReadOnlyList<StickItem> Fill(FakeSource source, params string[] keys) =>
        new StickFiller(source).Run(_deploy, W11ppiCatalog.Select(W11ppiCatalog.Read(_deploy), StickSelection.Keys, keys),
            new StickOptions { Today = new DateOnly(2026, 12, 10) });

    private void WriteManifest(string json)
    {
        Directory.CreateDirectory(Path.Combine(_deploy, "Installers"));
        File.WriteAllText(Path.Combine(_deploy, "Installers", "manifest.json"), json);
    }

    private static string Yaml(string id, string version, string type, string sha, string silent = "") =>
        $"""
        PackageIdentifier: {id}
        PackageVersion: {version}
        License: MIT
        Installers:
        - Architecture: x64
          InstallerType: {type}
          InstallerSha256: {sha}
        {(silent.Length > 0 ? $"  InstallerSwitches:\n    Silent: {silent}\n" : "")}ManifestType: merged
        """;

    /// <summary>Stands in for Pinget: offers one version per id and "downloads" a small file with its manifest.</summary>
    private sealed class FakeSource : IInstallerSource
    {
        private readonly Dictionary<string, (string Version, string Type, string Ext, bool WrongHash, bool NoHash, bool Prohibited, string Nested)> _offers = [];
        public List<string> Downloads { get; } = [];
        public Exception? LookupError { get; init; }

        public void Offer(string id, string version, string type, string ext,
            bool wrongHash = false, bool noHash = false, bool prohibited = false, string nested = "") =>
            _offers[id] = (version, type, ext, wrongHash, noHash, prohibited, nested);

        public LatestInstaller? Latest(string wingetId) =>
            LookupError is not null ? throw LookupError
            : _offers.TryGetValue(wingetId, out var o) ? new LatestInstaller(o.Version, o.Type, o.Prohibited, o.Nested) : null;

        public DownloadedFile Download(string wingetId, string folder)
        {
            Downloads.Add(wingetId);
            var o = _offers[wingetId];
            byte[] content = Encoding.UTF8.GetBytes($"{wingetId} {o.Version}");
            string installer = Path.Combine(folder, "download" + o.Ext);
            File.WriteAllBytes(installer, content);
            string sha = o.NoHash ? "" : o.WrongHash ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
            string yamlPath = Path.Combine(folder, $"{wingetId}_{o.Version}_X64_{o.Type}.yaml");
            string yaml = Yaml(wingetId, o.Version, o.Type, sha);
            File.WriteAllText(yamlPath, yaml);
            return new DownloadedFile(installer, yaml, yamlPath);
        }
    }
}
