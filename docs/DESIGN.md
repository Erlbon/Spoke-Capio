# Spoke-Capio: design

Approved by Erlend on 10 Dec 2026. Slices 1 to 4 (section 11) are built in Capio; the rest is the plan.

Spoke-Capio is the programs engine for Roda and W11PPI. It installs programs and keeps the programs already on a PC up to date. *Capio* is Latin for "I take, I get". Like every Roda Spoke it has one repository (`github.com/Erlbon/Spoke-Capio`) and one licence: **Apache 2.0**. Both Roda (Apache 2.0) and W11PPI (GPL-3.0) can use it. No GPL code goes into it.

Decided with Erlend on 10 Dec 2026: the name, the location, the licence, and the calling (an exe for W11PPI, the library for Roda).

## 1. What it is made of

| Part | What | Used by |
|---|---|---|
| `src/Capio.Engine` | .NET 10 class library: the engine | Roda, by project or package reference |
| `src/Capio.Cli` | `capio.exe`, a small command line over the engine. Self-contained (carries its own .NET 10 runtime), so it runs on a fresh Windows 11 PC that has only Windows PowerShell 5.1 | W11PPI; Roda too if it prefers a separate process |
| `tests/Capio.Tests` | xUnit tests (the same test stack as Roda) | |

Why not a PowerShell module: Windows PowerShell 5.1 runs on .NET Framework 4.8 and cannot load a .NET 10 library. A PowerShell 7 module can come later.

## 2. The engine's API

Everything works on a **package key**: manager + source + id, for example `pinget / winget / Mozilla.Firefox`. A program is never found, matched or updated by its name. The name is only shown to the user. This is the lesson of UniGetUI v2026.3.6, where a winget reinstall-update could uninstall an app or swap it for another app with the same name.

```csharp
public interface IProgramsEngine
{
    Task<IReadOnlyList<CatalogPackage>>   SearchAsync(string query, SearchOptions? options, CancellationToken ct);
    Task<ScanResult<InstalledPackage>>    ListInstalledAsync(CancellationToken ct);
    Task<ScanResult<PackageUpdate>>       FindUpdatesAsync(bool includeHeld, CancellationToken ct);   // holds applied
    Task<IReadOnlyList<InstalledPackage>> ConfirmMatchAsync(string source, string id, CancellationToken ct);
    Task<OperationResult> InstallAsync(PackageRequest request, CancellationToken ct);
    Task<OperationResult> UpdateAsync(PackageKey key, string? toVersion, CancellationToken ct);
    Task<OperationResult> UninstallAsync(PackageKey key, CancellationToken ct);
    StateStore State { get; }   // holds (hold, skip a version, pause) and confirmed name-only matches
}
```

- `InstalledPackage`: key, name, installed version, local id (the uninstall-registry key or MSIX family name), scope (user or machine), and **match**: how sure we are that this installed program is that catalogue package (see section 4).
- `PackageUpdate`: an `InstalledPackage` plus the available version.
- `ScanResult<T>`: the items plus warnings (a source that could not be reached) and the managers that could not run at all. A manager that fails does not stop the others.
- `OperationResult`: success, exit code, which manager did the work (after fallback), the version now installed, and log lines.
- Every operation can be cancelled. Progress is reported through `IProgress<OperationProgress>`.

## 3. Managers and the fallback order

One class per manager behind an `IPackageManager` interface, modelled on UniGetUI's `IPackageManager` with one project per manager. In Capio they are folders, not projects:

1. **Pinget** through `Devolutions.Pinget.Core` 0.15.0, in the same process (no exe). It uses the winget community source and winget's ids. Tested on 10 Dec 2026: `Repository.List(new ListQuery { UpgradeOnly = true })` found 29 updates on this PC in 14.5 s. Pinget keeps its state and caches in `%LOCALAPPDATA%\Devolutions\Pinget`, shared with the pinget exe.
2. **winget**, the system's `winget.exe`, as the backup when Pinget fails. Always called with `--id <id> --exact --source <source>`, never by name (as UniGetUI's `WinGetPkgOperationHelper` does).
3. **Chocolatey** (`choco.exe`), where W11PPI uses it today: a program list entry may name a Chocolatey id that is used when both winget routes fail.

The order applies to **installing**. For **updating**, a program is updated by the manager that knows it:
- a winget-catalogue program is updated through Pinget, then system winget, same id and source;
- a program Chocolatey installed (`choco list`) is updated through Chocolatey only;
- an update never crosses from one catalogue to another (a winget program is never "updated" with a Chocolatey package).

Which programs are Chocolatey's (built in slice 4): Chocolatey keeps a snapshot of the uninstall keys each package made (`C:\ProgramData\chocolatey\.chocolatey\<id>.<version>\.registry`). Capio reads the snapshot of the installed version (else the newest one kept) and leaves the programs it names out of Pinget's list and updates (`ScanResult.Hidden` says which), so a program Chocolatey installed is listed and updated under `chocolatey/<id>` only. On the test PC (10 Dec 2026) this moved Docker Desktop, Firefox, Git, Sigil, SumatraPDF and Transmission Remote GUI to Chocolatey: six of the 13 programs Pinget had linked by name only were Chocolatey installs. Where Chocolatey recorded no key for the installed version (vcredist140: MSI keys change each version), the program shows under both managers. Updating or uninstalling the winget id of a hidden program is refused with a pointer to the Chocolatey package; installing it does nothing. Packages pinned in Chocolatey (`choco pin`) are left out of updates with a warning, as UniGetUI does. Chocolatey's install, update and uninstall need administrator rights: without them Capio does not start choco.exe and says so.

How the fallback works (built in slice 3, `ProgramsEngine.Operations.cs`): a manager that **throws** never started the installer (no applicable installer, needs administrator rights, no winget.exe), so the next manager may try. Once an installer has **run**, its result is final, even a failure: the same installer is never run a second time by another manager. Package agreements not accepted is a refusal, not a failure (winget would refuse the same way). Pinget aims an uninstall at the one installed copy through its uninstall key (Pinget's product-code filter); winget gets `--version <installed version>`.

The after-check: Capio lists the installed programs again. An **update** is done when the same package now reports another version; it **fails** when the package is gone (uninstalled), when the program's uninstall key now belongs to another package (swapped for another program of the same name: the UniGetUI v2026.3.6 bug), or when nothing changed (unless the installer asked for a restart). An MSI update whose product code changed still counts, because the package is checked, not only the key. An **uninstall** is done when the uninstall key is gone. An **install** is done when the package shows up; if it does not show up yet, the result says it could not be checked. Refused before anything runs: updating a held program or one linked by name only (until `capio confirm`); uninstalling a name-only match, a package with two installed copies, or a package that is not installed.

## 4. Matching installed programs: id and source, never the name

Pinget (like winget) links an installed program to a catalogue id in three steps: winget's own installed-programs database, the source index (product codes, upgrade codes, MSIX package family names), and as a last resort the program's normalised **name and publisher**. The third step is where wrong matches come from. Pinget records which step matched, but its `ListMatch` does not pass that on, so Capio checks for itself (`MatchChecker`, built 10 Dec 2026), cheapest first:

1. **The source index** (Pinget's copy of winget's `index.db`, tables `pfns2`, `upgradecodes2`, `productcodes2`). These tables hold the identities of every version of every package. An identity of the installed program confirms the match only if it belongs to **this package and no other**. The uninstall key (the last part of the local id, such as `Greenshot_is1`) counts as a product code, as in winget.
2. **The latest manifest**: its installers' `ProductCode`, `UpgradeCode`, `PackageFamilyName` and `AppsAndFeaturesEntries`.
3. **The manifest of the installed version**, because MSI product codes change with every version.

An identity that several packages share proves nothing, so it is left out of all three steps. On 10 Dec 2026 the index had 622 product codes, 83 upgrade codes and 6 package family names shared by more than one package. One example is uninstall key `qBittorrent`, which belongs to `c0re100.qBittorrent-Enhanced-Edition`, `qBittorrent.qBittorrent`, `.Beta` and `.lt2`.

- **confirmed**: one of the three steps found an identity of this package alone, or the user confirmed the match. `matchedBy` says which: `index:ProductCode`, `index:UpgradeCode`, `index:PackageFamilyName`, `manifest`, `manifest:installed-version`, or `user`.
- **name only**: nothing but the name links them. `matchedBy` is `name`.

Result on the test PC, 10 Dec 2026: of 29 updates, 25 were confirmed by the index and 4 were name-only: Docker Desktop, K-Lite Mega Codec Pack, PowerToys, and qBittorrent because of its shared key. Of 82 installed programs, 13 were name-only. Among them were Git, Firefox and Edge, whose uninstall keys are shared with other channels of the same program. The whole check takes about 1.7 s.

Name-only matches are listed, marked "check", and **never updated by themselves**. The user confirms them once (`capio confirm <id>`). The confirmation is stored in `matches.json` by package key + local id, so it covers that one installed program only.

After an update, Capio lists again and checks that the **same local id** now reports the new version. If the local id is gone or the version did not change, the result is a failure with the details. It is not reported as success.

Portable packages: winget and Pinget name the uninstall key of a portable package they installed `<package id>_<source identifier>` (`jqlang.jq_Microsoft.Winget.Source_8wekyb3d8bbwe`). That key names the id, so the match check confirms it first (`matchedBy: "portable"`), before the index.

## 5. Holding programs back

`holds.json` in `%LOCALAPPDATA%\Spoke-Capio\` (or the folder in `CAPIO_STATE_DIR`). The three kinds follow UniGetUI's `IgnoredUpdatesDatabase`. Holds are keyed by **source + id**, so a hold works whichever manager would do the update. One hold per program:

- `Always`: never offer updates for this program;
- `SkipVersion`: skip one version and offer the next;
- `Until`: pause until a date (updates are offered again from that day).

Capio keeps holds itself instead of using Pinget's pins, so holds work the same for Pinget, winget and Chocolatey. `FindUpdatesAsync` leaves held programs out. `capio updates --include-held` shows them with the reason. Both state files are written whole to a temporary file and then moved into place. A file Capio cannot read is never overwritten: the change is refused with an error.

## 6. The shared program list

One list of recommended programs, used by Roda's "Add recommended programs" and by W11PPI's install step. It is TSV, like Roda's own tables (`programs.tsv`, `categories.tsv`), because it is easy to read, edit by hand and compare in git:

```
# id	source	choco	categories	name	note
Mozilla.Firefox	winget	firefox	Network;WebBrowser	Firefox
7zip.7zip	winget	7zip	Utility;Archiving	7-Zip
```

- `id` + `source`: the package key (winget ids, the same ids Pinget uses).
- `choco`: the Chocolatey id for the last fallback; may be empty.
- `categories`: freedesktop categories as in Roda's `categories.tsv`, main category first. winget and Chocolatey have no category field, only free tags, so the list carries its own.
- `name`: shown to the user only.
- `note`: free text, not used by Capio.

How Capio reads it (built in slice 4, `ProgramList`): lines starting with `#` and blank lines are skipped, and so is a first line whose first column is `id`. Missing columns at the end are empty; an empty `source` is `winget`. A line with neither `id` nor `choco` is an error naming the line, and nothing is installed. A line with only `choco` installs through Chocolatey. Each line is installed in order: nothing is done when the program is installed already by either route (including a winget id whose program Chocolatey installed); else the winget route (Pinget, then system winget); Chocolatey only when neither could start the installer, never after an installer ran.

Capio reads lists. It does not decide what is recommended: Roda and W11PPI each keep their own list file in this format. UniGetUI's bundle format (`SerializableBundle`, `.ubundle` JSON) can be imported and exported later. It is not the main format.

## 7. The command line (`capio.exe`)

```
capio updates   [--json] [--include-held]        programs with updates waiting
capio list      [--json]                         installed programs the catalogues know
capio search    <words> [--source <s>] [--count <n>] [--json]
capio install   <id> [--source winget] [--choco <id>] [--version <v>] [--accept-agreements] [--interactive] [--json]
capio install   --choco <id> [--json]             Chocolatey only
capio install   --list <file.tsv> [--json]       W11PPI: install a whole list
capio update    <id> [--source winget] | --all  [--accept-agreements] [--interactive] [--json]
capio uninstall <id> [--source winget] [--interactive] [--json]
capio hold      <id> [--source winget] [--skip <version> | --until <date>]
capio unhold    <id> [--source winget]
capio holds     [--json]
capio confirm   <id> [--source winget] [--json]  a name-only match is right
```

Built: every command above. Chocolatey's packages use `--source chocolatey`; `search` without `--source` looks in both catalogues (Chocolatey's most popular first). Installers run silently unless `--interactive` is given. The JSON of `install`, `update` and `uninstall` has an `operations` list: kind, source, id, name, outcome (`done`, `nothingToDo`, `refused`, `failed`), ok, doneBy (`pinget` or `winget`), fromVersion, toVersion, exitCode, rebootRequired, message, log. For `update --all` the exit code is 1 only when an update failed.

- `--json` writes one JSON document on stdout (versioned: `"schema": 1`). Messages go to stderr.
- Exit codes: 0 done, 1 something failed (details in the JSON), 2 bad command line, 3 no package manager could run.
- W11PPI calls it as `& capio.exe install --list programs.tsv --json | ConvertFrom-Json`. That works in Windows PowerShell 5.1.
- Installing machine-wide needs administrator rights. W11PPI already runs elevated. Roda runs the elevated part on the user's yes (the Windows prompt).

## 8. Roda: showing waiting updates

Roda's code is not changed in this Spoke. How Roda would use it, to be settled in Roda's roadmap:

- Roda checks for updates through the library in the background, for example once at sign-in and then every few hours. When and how often is Roda's decision.
- Waiting updates show in the **action centre** as one entry ("5 programs have updates"), with a list: name, installed → new version, and a "check" mark for name-only matches. Update one, update all, hold.
- Whether updates are applied by themselves (only confirmed matches, never held programs) is Roda's setting. Capio supports both.

## 9. What is taken from UniGetUI (MIT), and what is not

UniGetUI (`github.com/Devolutions/UniGetUI`, MIT, © 2025 Martí Climent) is the template. Code adapted from it keeps its MIT notice in the file header, says which file it comes from, and is listed in `THIRD-PARTY-NOTICES.md`.

| Capio | Modelled on (UniGetUI `src/`) |
|---|---|
| `IPackageManager`, `PackageKey`, package records | `UniGetUI.PackageEngine.Interfaces` (`IPackageManager`, `IPackage`), `PackageLoader/PackageIdentity.cs` |
| update list | `PackageLoader/UpgradablePackagesLoader.cs`, `Managers.WinGet/ClientHelpers/PingetCliHelper.cs` (`BuildUpdatePackages`) |
| winget command lines by id + source | `Managers.WinGet/Helpers/WinGetPkgOperationHelper.cs` |
| Chocolatey manager | `Managers.Chocolatey/` |
| install / update / uninstall jobs | `Operations/AbstractOperation.cs`, `PackageOperations.cs` |
| holds | `PackageManagerClasses/Packages/Classes/IgnoredUpdatesDatabase.cs` |
| bundle import/export (later) | `Serializable/SerializableBundle.cs`, `SerializablePackage.cs` |

Left out: telemetry (`UniGetUI.Interface.Telemetry`, nothing of it at all), the Avalonia UI, the `UniGetUI.Core.*` projects (settings, logging, translations), icons (PhotoSauce.MagicScaler), and the managers Capio does not need (Scoop, npm, pip and the rest).

## 10. Libraries and their licences (checked 10 Dec 2026)

| Package | Version | Licence |
|---|---|---|
| Devolutions.Pinget.Core | 0.15.0 | MIT |
| Devolutions.Psign.Core | 0.10.0 | MIT (managed only, no further dependencies) |
| Microsoft.Data.Sqlite, .Core | 10.0.15 | MIT |
| SQLitePCLRaw.* | 2.1.13 | Apache-2.0; bundles SQLite (public domain). 2.1.13 is already patched for CVE-2025-6965 |
| YamlDotNet | 17.0.1 | MIT |

Nothing is outside MIT, Apache-2.0 or public domain.

## 11. Slices

1. **Done 10 Dec 2026**: engine + `capio updates` and `capio list` through Pinget.Core, with tests; THIRD-PARTY-NOTICES.md. Games installed by Steam, Ubisoft Connect or GOG are left out of updates, because their launchers update them (as UniGetUI does).
2. **Done 10 Dec 2026**: the match check (index, then manifests; shared identities do not count), holds, `capio confirm`, `capio search`.
3. **Done 10 Dec 2026**, tried live on the test PC with jq (`jqlang.jq`): install through Pinget in 2.8 s, install again and update reported nothing to do, uninstall removed it and the check afterwards found it gone. Pinget could not create jq's command link in `%LOCALAPPDATA%\Microsoft\WinGet\Links` without Developer Mode or administrator rights (a warning, shown with `--verbose`). The test also showed that a portable package's own uninstall key, `<id>_<source identifier>`, has to count as a firm link (now the first step of the match check, section 4). Install, update and uninstall through Pinget, with the after-check; system winget as backup (section 3).
4. **Done in Capio 10 Dec 2026**: Chocolatey (list, updates, search, install, update, uninstall; its programs leave Pinget's list), `install --choco`, `install --list`. Tried read-only on the test PC (list, updates, search); no Chocolatey install was run, because it needs an elevated prompt. Still to do: W11PPI switches `Deploy\Engine\Software.ps1` to `capio.exe`. That change is made in W11PPI's repository, which was not on the test PC.
5. Roda: the action-centre entry and "Add recommended programs". That change is made in Roda's repository.

## Open questions (to be settled later, not now)

- Where `capio.exe` is shipped: inside Roda's install, in W11PPI's kit, or both. It is self-contained, 78 MB as a single file (measured 10 Dec 2026) unless it is trimmed.
- Whether Roda's recommended list lives in Roda's repository or in this one as a shared default.
