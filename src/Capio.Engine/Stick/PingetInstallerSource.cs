// Copyright 2026 the Spoke-Capio contributors. Licensed under the Apache License, Version 2.0.

using Capio.Engine.Managers.Pinget;
using Devolutions.Pinget.Core;

namespace Capio.Engine.Stick;

/// <summary>
/// Installers from winget's community source through Pinget.Core's download (the same as "winget download": the installer
/// plus its manifest .yaml), so the PC needs no winget. Only the winget source: the Microsoft Store's packages have no
/// installer file to save.
/// </summary>
public sealed class PingetInstallerSource : IInstallerSource, IDisposable
{
    public const string Source = "winget";

    private readonly RepositoryOptions _options;
    private readonly Lock _gate = new();
    private Repository? _repository;

    public PingetInstallerSource(PingetManagerOptions? options = null) =>
        _options = PingetManager.ToRepositoryOptions(options ?? new PingetManagerOptions());

    private T Use<T>(Func<Repository, T> action)
    {
        lock (_gate)
        {
            _repository ??= Repository.Open(_options);
            return action(_repository);
        }
    }

    private static PackageQuery Query(string id) => new() { Id = id, Source = Source, Exact = true };

    public LatestInstaller? Latest(string wingetId) => Use(repo =>
    {
        ShowResult shown;
        try
        {
            shown = repo.Show(Query(wingetId));
        }
        catch (InvalidOperationException)
        {
            // SourceSearchException and friends: no such package.
            return null;
        }
        Installer? installer = shown.SelectedInstaller;
        return new LatestInstaller(
            shown.Manifest?.Version ?? "",
            installer?.InstallerType ?? "",
            installer?.DownloadCommandProhibited ?? false,
            installer?.NestedInstallerType ?? "");
    });

    public DownloadedFile Download(string wingetId, string folder) => Use(repo =>
    {
        DownloadResult result = repo.DownloadInstaller(Query(wingetId), folder);
        string yaml = !string.IsNullOrEmpty(result.ManifestPath) && File.Exists(result.ManifestPath)
            ? File.ReadAllText(result.ManifestPath)
            : "";
        return new DownloadedFile(result.InstallerPath, yaml, yaml.Length > 0 ? result.ManifestPath : "");
    });

    public void Dispose()
    {
        lock (_gate)
        {
            _repository?.Dispose();
            _repository = null;
        }
    }
}
