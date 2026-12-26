# Developing Spoke-Capio

For users, see the [README](../README.md). The design is in [DESIGN.md](DESIGN.md).

## How it works

- `Capio.Engine` is a .NET 10 library. `capio.exe` is a self-contained command line over it, with JSON output. It also works from Windows PowerShell 5.1.
- Capio uses **Pinget** first (Devolutions.Pinget.Core, in the same process), then the system's **winget**, then **Chocolatey**.
- It matches and updates programs by package id and source, never by name.
- To match an installed program, it looks in winget's index first, then in the manifests. An identity that several packages share does not count.
- After each install, update and uninstall, it lists the programs again to check the result.
- The environment variable `CAPIO_STATE_DIR` names another folder for `holds.json` and `matches.json`.

## Build and run

```powershell
dotnet build Spoke-Capio.slnx -c Release
dotnet test Spoke-Capio.slnx -c Release
.\src\Capio.Cli\bin\Release\net10.0\win-x64\capio.exe updates
.\src\Capio.Cli\bin\Release\net10.0\win-x64\capio.exe updates --json
```

A self-contained single `capio.exe` (about 78 MB, no .NET install needed):

```powershell
dotnet publish src\Capio.Cli\Capio.Cli.csproj -c Release -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The tests make no network calls, except `LiveTests`, which runs only with `CAPIO_LIVE_TESTS=1` and lists this PC's real updates.

The repository has its own `nuget.config` (nuget.org), so it builds even where the user-wide NuGet config has no sources.

## From PowerShell

```powershell
$updates = & capio.exe updates --json | Out-String | ConvertFrom-Json
$updates.items | Select-Object name, id, installedVersion, availableVersion
```

Exit codes: 0 done, 1 failed, 2 bad command line, 3 no package manager could run.

## From Roda

Roda starts `capio.exe` once for each thing it asks, always with `--json`, and loads none of Capio's code. Fields are only
added, never renamed or removed; a field without a value is left out.

| Command | Answer |
|---|---|
| `updates --include-held` | `items` (`source`, `id`, `name`, `installedVersion`, `availableVersion`, `localId`, `match`: `confirmed`, `nameOnly` or `unchecked`, and `hold` with its `text`), `warnings` |
| `list` | `items`, `hidden` (programs another manager installed: `source`, `id`, `claimedBySource`, `claimedById`), `warnings` |
| `install`, `update`, `uninstall` | one entry in `operations` (`kind`, `source`, `id`, `name`, `outcome`: `done`, `nothingToDo`, `refused` or `failed`, `rebootRequired`, `needsAdministrator`, `message`, `log`) |
| `hold`, `unhold`, `confirm` | `error` when it did not work. With `--json`, `hold` does not look whether the program is installed, so it answers at once |

`error` alone means the command did not work. Chocolatey's packages need administrator rights: `needsAdministrator` says so,
and Roda then runs the copy of `capio.exe` that came with its own release, from a folder only administrators can change. The
single-file `capio.exe` in Capio's releases unpacks its libraries in the user's temporary folder, so Roda never gives that
one administrator rights.

## Release files

`pack.ps1` makes the release files that Roda reads. `part.json` says which Roda they fit. The zip whose name ends in `-net10`
is small and has no .NET in it: it runs on the .NET that Roda's Spokes share.

GitHub makes the releases (`.github/workflows/release.yml`). To release a new version:

1. In a pull request, change the version in `Directory.Build.props`.
2. In the same pull request, write the release notes in `docs/release-notes/<version>.md`.
3. Merge the pull request when its check passes.

After the merge, GitHub runs the tests again on Windows, starts the packed `capio.exe`, and publishes the release. If a step fails, it publishes nothing. A version that already has a tag is not published again.

## Messages

Roda shows Capio's messages in its windows, and the command line shows the same text. Write each message so that it is correct in both places. Roda can show a translation only if the English text is in Roda's `texts.json`: when you change a message, look there too.
