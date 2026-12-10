# Spoke-Capio

The programs engine for [Roda](https://github.com/Erlbon/Roda) and W11PPI: it installs programs and keeps the programs on a PC up to date. *Capio* is Latin for "I take, I get". Like every Roda Spoke, it has a repository and a licence of its own: Apache 2.0.

- **Pinget first** (Devolutions.Pinget.Core, in the same process), then the system's **winget**, then **Chocolatey**.
- Programs are matched and updated by **package id + source**, never by their name.
- `Capio.Engine` is a .NET 10 library for Roda. `capio.exe` is a self-contained command line with JSON output for W11PPI. It also works from Windows PowerShell 5.1.

The design is in [docs/DESIGN.md](docs/DESIGN.md).

## State (10 Dec 2026)

Slices 1 to 4 are done in Capio. Through Pinget.Core, capio lists programs with updates and installed programs, and searches the catalogues. It checks that each installed program really is its package: winget's index first, then the manifests; an identity shared by several packages does not count. Programs can be held back, and name-only matches can be confirmed. It installs, updates and uninstalls through Pinget, with the system's winget as backup, and lists the programs again afterwards to check the result. Chocolatey is the third manager: programs it installed are listed and updated under `--source chocolatey` only, and a program list (`install --list programs.tsv`) can name a Chocolatey package as the last route. `capio download --w11ppi <Deploy folder>` fills a W11PPI stick: it saves the installers of W11PPI's programs and writes the same `Installers\manifest.json` as W11PPI's `Tools\Save-Installers.ps1`, through Pinget, so the PC that builds the stick needs no winget. Roda's screens come next (DESIGN.md, section 11).

```
capio updates [--include-held]      capio hold    <id> [--skip <version> | --until <yyyy-mm-dd>]
capio list                          capio unhold  <id>
capio search  <words> [--count n]   capio holds
capio confirm <id>                  capio install   <id> [--version <v>] [--accept-agreements] [--interactive]
                                    capio install   --list <programs.tsv> | --choco <id>
                                    capio update    <id> | --all
                                    capio uninstall <id>
capio download --w11ppi <Deploy folder> [--chosen <config.chosen.json> | --id <a,b> | --all] [--plan] [--no-update] [--force]
(every command: --json, --verbose; --source is winget unless given)
```

A "check" in the Match column means only the name links the installed program to that package. Capio does not update it until you run `capio confirm <id>`. Holds and confirmations are kept in `%LOCALAPPDATA%\Spoke-Capio\` (`holds.json`, `matches.json`), or in the folder named by `CAPIO_STATE_DIR`.

## Build and run

```powershell
dotnet build Spoke-Capio.slnx -c Release
dotnet test Spoke-Capio.slnx -c Release
.\src\Capio.Cli\bin\Release\net10.0\win-x64\capio.exe updates
.\src\Capio.Cli\bin\Release\net10.0\win-x64\capio.exe updates --json
```

A self-contained single `capio.exe` (about 78 MB, no .NET install needed):

```powershell
dotnet publish src\Capio.Cli\Capio.Cli.csproj -c Release -o publish
```

The tests make no network calls, except `LiveTests`, which runs only with `CAPIO_LIVE_TESTS=1` and lists this PC's real updates.

The repository has its own `nuget.config` (nuget.org), so it builds even where the user-wide NuGet config has no sources.

## From W11PPI (PowerShell)

```powershell
$updates = & capio.exe updates --json | Out-String | ConvertFrom-Json
$updates.items | Select-Object name, id, installedVersion, availableVersion
```

Exit codes: 0 done, 1 failed, 2 bad command line, 3 no package manager could run.

## Licence

Apache License 2.0, see [LICENSE](LICENSE). Code adapted from UniGetUI (MIT) and the libraries in `capio.exe` are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
