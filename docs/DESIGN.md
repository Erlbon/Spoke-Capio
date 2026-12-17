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

1. **Pinget** through `Devolutions.Pinget.Core` 0.16.0 (moved from 0.15.0 on 10 Dec 2026), in the same process (no exe). It uses the winget community source and winget's ids. Tested on 10 Dec 2026: `Repository.List(new ListQuery { UpgradeOnly = true })` found 29 updates on this PC in 14.5 s. Pinget keeps its state and caches in `%LOCALAPPDATA%\Devolutions\Pinget`, shared with the pinget exe.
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

Capio keeps holds itself instead of using Pinget's pins, so holds work the same for Pinget, winget and Chocolatey. `FindUpdatesAsync` leaves held programs out. `capio updates --include-held` shows them with the reason. Both state files are written whole to a temporary file and then moved into place. A file Capio cannot read is never overwritten: the change is refused with an error. An unreadable `matches.json` does not stop listing, updating or installing: it gives a warning and no match counts as confirmed until the file is fixed.

## 6. The shared program list

One list of recommended programs, used by Roda's "Add recommended programs" and by W11PPI's install step. It is TSV, like Roda's own tables (`programs.tsv`, `categories.tsv`), because it is easy to read, edit by hand and compare in git:

```
# id	source	choco	categories	name	note	stamps
Mozilla.Firefox	winget	firefox	Network;WebBrowser	Firefox		choice;classic
7zip.7zip	winget	7zip	Utility;Archiving	7-Zip
```

- `id` + `source`: the package key (winget ids, the same ids Pinget uses).
- `choco`: the Chocolatey id for the last fallback; may be empty.
- `categories`: freedesktop categories as in Roda's `categories.tsv`, main category first. winget and Chocolatey have no category field, only free tags, so the list carries its own.
- `name`: shown to the user only.
- `note`: free text, not used by Capio.
- `stamps`: any of `classic` (what most people use), `choice` (the list maker's pick) and `new` (an early version, not yet widely used: possibly untested), `paid` (needs a licence or subscription) and `shareware` (free to try, then asks to be paid for), separated by `;`, or empty. Capio reads them (`ProgramEntry.Stamps`, lowercase; any other word is an error naming the line) and does nothing else with them: `install --list` installs every line. How they are shown, sorted and used for "tick a whole bundle" is up to Roda and W11PPI. Added 10 Dec 2026, last, so older lists stay valid.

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
capio download  --w11ppi <Deploy folder> [--chosen <config.chosen.json> | --id <a,b> | --all] [--plan] [--no-update] [--force] [--json]
```

`download` fills a W11PPI stick on the PC that builds it (w11ppi-v1-review.md, section 3a). It does what W11PPI's
`Tools\Save-Installers.ps1` does, rule for rule, so W11PPI's engine reads the result unchanged, but through Pinget.Core's
download instead of `winget download`:
- It reads W11PPI's catalogue from the Deploy folder as W11PPI's `Import-Catalog` does (the config's `software`, then
  `Packs\*.json` in name order, `_` files left out) and only reads it. The default is every open-source program (an SPDX licence
  or `public-domain`); `--chosen` takes the programs a wizard-made config ticked, `--id` the keys given, `--all` every one. A
  program's `depends_on` come along. The winget id is the pack's `sources.winget`, else `sources.pinget`, else its own id.
- For each program it asks Pinget what the newest version and its installer are, then decides as `Get-InstallerAction` does:
  `download`, `update` (newer version, or `--force`), `repair` (saved file missing or changed), `current`, `kept`
  (`--no-update`), `unsupported` (zip, portable, pwa, msstore), `notfound`. Two more: `no winget id`, and `prohibited` (the
  package's manifest forbids downloading).
- A download goes into `Installers\<key>.new\`. The installer is renamed after its manifest, as winget names it
  (`WinSCP_6.7.2_User_X86_inno.exe`), and checked: it must run silently (`Get-InstallerSupport`'s rules), and its SHA-256 must
  match the manifest's. A manifest with no SHA-256 is refused (W11PPI accepts it). Only then does the folder replace
  `Installers\<key>\`, and the entry in `manifest.json` (key, winget, version, file, sha256, size, license, winget_license,
  installer_type, args, saved) is replaced. Entries Capio did not write are kept as they are. The manifest is written after
  every program, UTF-8 without BOM.
- When the package gives no silent switch for an Inno installer, Capio uses the one `winget download` writes into the manifest
  (`/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`); Pinget keeps the manifest as published.
- `--plan` downloads and changes nothing. Exit code 1 when a download, its check or a program's lookup failed, when a key given with `--id` or `--chosen` is not in the catalogue (the other programs are still saved), or when an existing `manifest.json` cannot be read (nothing is changed); programs left on their online
  method are listed, as Save-Installers does.

Compared with Save-Installers on 10 Dec 2026 (W11PPI's catalogue, copies of its Deploy folder): the plans for all 48 open-source
programs gave the same action and version for each; five downloads (putty, winscp, sumatrapdf, nanazip, git) gave the same
SHA-256, size, version, licence, installer type and switches. The file names differ only in winget's locale suffix (`_en-US`)
and in NanaZip keeping its real ending, `.msixbundle` (W11PPI's engine takes both).

Built: every command above. Chocolatey's packages use `--source chocolatey`; `search` without `--source` looks in both catalogues (Chocolatey's most popular first). Installers run silently unless `--interactive` is given. The JSON of `install`, `update` and `uninstall` has an `operations` list: kind, source, id, name, outcome (`done`, `nothingToDo`, `refused`, `failed`), ok, doneBy (`pinget` or `winget`), fromVersion, toVersion, exitCode, rebootRequired, message, log. For `update --all` the exit code is 1 only when an update failed. For `install --list` it is also 1 when a program is refused (for example because its agreements were not accepted), since the install did not happen.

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

Left out: telemetry (`UniGetUI.Interface.Telemetry`, nothing of it at all), the Avalonia UI, the `UniGetUI.Core.*` projects (settings, logging, translations), icons (PhotoSauce.MagicScaler), and the managers for other systems (Linux and macOS). Scoop is planned, and npm, pip and the other developer managers may come as read-only lists (section 11).

## 10. Libraries and their licences (checked 10 Dec 2026)

| Package | Version | Licence |
|---|---|---|
| Devolutions.Pinget.Core | 0.16.0 | MIT |
| Devolutions.Psign.Core | 0.11.0 | MIT (managed only, no further dependencies) |
| Microsoft.Data.Sqlite, .Core | 10.0.15 | MIT |
| SQLitePCLRaw.* | 2.1.13 | Apache-2.0; bundles SQLite (public domain). 2.1.13 is already patched for CVE-2025-6965 |
| YamlDotNet | 17.0.1 | MIT |

Nothing is outside MIT, Apache-2.0 or public domain.

## 11. Slices

1. **Done 10 Dec 2026**: engine + `capio updates` and `capio list` through Pinget.Core, with tests; THIRD-PARTY-NOTICES.md. Games installed by Steam, Ubisoft Connect or GOG are left out of updates, because their launchers update them (as UniGetUI does).
2. **Done 10 Dec 2026**: the match check (index, then manifests; shared identities do not count), holds, `capio confirm`, `capio search`.
3. **Done 10 Dec 2026**, tried live on the test PC with jq (`jqlang.jq`): install through Pinget in 2.8 s, install again and update reported nothing to do, uninstall removed it and the check afterwards found it gone. Pinget could not create jq's command link in `%LOCALAPPDATA%\Microsoft\WinGet\Links` without Developer Mode or administrator rights (a warning, shown with `--verbose`). The test also showed that a portable package's own uninstall key, `<id>_<source identifier>`, has to count as a firm link (now the first step of the match check, section 4). Install, update and uninstall through Pinget, with the after-check; system winget as backup (section 3).
4. **Done in Capio 10 Dec 2026**: Chocolatey (list, updates, search, install, update, uninstall; its programs leave Pinget's list), `install --choco`, `install --list`. Tried read-only on the test PC (list, updates, search); no Chocolatey install was run, because it needs an elevated prompt. W11PPI switching its engine to `capio.exe` was dropped on 10 Dec 2026: W11PPI does not carry Capio (w11ppi-v1-review.md, section 3).
5. Roda: the action-centre entry and "Add recommended programs". That change is made in Roda's repository.
6. **Done 10 Dec 2026**: `capio download --w11ppi`, Capio fills a W11PPI stick (section 7). Next for W11PPI: Capio's own
   installer on the stick, importing the stick's manifest and an App Transfer hand-off, and installs that wait for the network
   (w11ppi-v1-review.md, sections 3a to 3c).

Planned, not scheduled:

- **Scoop** as a fourth manager (Erlend, 10 Dec 2026: "Add scoop to the road map for capio"), modelled on UniGetUI's Scoop
  manager (MIT). To work out: Scoop's programs mostly leave no uninstall key, so its list, updates and after-check come from
  `scoop list` (as Chocolatey's come from its own records); Scoop installs for one user unless `--global`, which needs
  administrator rights; where it goes in the fallback order; and the program list's column for a Scoop id. Until then a Scoop
  program in an imported list is ignored and named in the result.
- **Take out the system-winget backup** (Erlend, 10 Dec 2026: "Put it on the road map. Not now"). The rule is Pinget, then
  Chocolatey ("we do not use winget as a rule. pinget"; W11PPI dropped winget on 6 Dec 2026). The backup has not been needed in
  any test, uses the same catalogue and installers as Pinget, and is missing on LTSC. Before removing it: install one Store-only
  program through Pinget (for example PaintFE, `9P51WXFXGD54`, source msstore), with Erlend's OK, to confirm Pinget covers the
  Store. Then remove `WingetCli`, its tests and section 3's step 2.
- **Maybe: developer and other special managers, read only** (Erlend, 10 Dec 2026: "We might need capio - code in regards to
  npm and the other special cases", and "that is rather just collecting information on installed packs, not installing them
  self"). They would list what is installed (npm and Bun globals, Pip and uv packages, Cargo, vcpkg, `dotnet tool`, PowerShell 5
  and 7 modules), so a PC's inventory is complete, for example when reading an old PC. No install, update or uninstall through
  them. UniGetUI's managers (MIT) are the templates for the listing. Each would have its own key (`npm/<registry>/<name>` and so
  on). WinInstaller / Generic.InstallerFeeds (Windows programs from their makers' own feeds) are not read yet. Only when needed.
- **A folder-of-installers manager** (Erlend, 10 Dec 2026: "Sure"), modelled on UniGetUI's "Installer packages" manager and
  its installer feeds (MIT; discovery in `docs/uniget-installer-feeds.md`). A folder, a share or a web folder of vendors' `.exe`
  and `.msi` files as a source, key `installer/<feed>/<id>`: identity, version and silent switches read from the file (MSI
  tables; the PE version resource; Inno Setup, NSIS and WiX bundles recognised), a `.json` beside the file for the rest,
  Authenticode checked before running, SHA-256 from the feed's index, receipts of the version an installer left. An `.exe`
  matched only by its Apps and Features name counts as linked by name only (section 4) until `capio confirm`. Uses: programs
  no catalogue carries (a share on the home NAS), W11PPI's stick folder, and reading App Transfer's picked installers.
- **`capio.exe` without its own .NET runtime** (Erlend, 10 Dec 2026: "We are using net 10 on ianitor already. Seems silly to
  bundle it everywhere"; "Road map. We need to scope it."). Today `capio.exe` is self-contained, one 78 MB file, nearly all of it
  the .NET 10 runtime; built framework-dependent it would be a few MB (Capio, Pinget.Core, SQLite, YamlDotNet, Psign: about
  4 MB of libraries). Inside Roda nothing changes: Roda's own runtime is used already. To scope:
  - where `capio.exe` runs, and whether .NET 10 is already there: Ianitor (has it, how it carries it to be checked in Ianitor),
    a PC W11PPI sets up (the .NET 10 runtime as a saved installer in the bundle, before Capio), any other PC;
  - which runtime: the .NET Runtime is enough for the command line (no WPF);
  - what happens without it: Windows' own "install .NET" message, or a small check that says so in Capio's words;
  - whether a self-contained build is still offered beside it, for a PC with no .NET;
  - trimming or Native AOT as other ways down in size (Pinget.Core, SQLite and JSON need checking for both);
  - **Pinget without .NET 10** (checked 10 Dec 2026 on github.com/Devolutions/pinget, MIT, release 0.16.0): Pinget.Core (C#)
    targets only net8.0 and net10.0, and porting it to .NET Framework would be no light surgery (about 800 KB of C#; Repository.cs
    alone is 293 KB; SQLite, YamlDotNet and Psign under it). But Pinget also has a native Rust implementation: `pinget.exe`
    (7.4 MB zipped for Windows x64, what W11PPI and Ianitor use) and a registration-free COM DLL with a .NET Framework 4.8 bridge
    (`Devolutions.Pinget.ComInterop.Net48`: Search, Show, List, Install, Uninstall, Repair, DownloadInstaller, pins, sources,
    JSON in and out), used by the `Devolutions.Pinget.Client` PowerShell module on Windows PowerShell 5.1. So a Capio built for
    .NET Framework 4.8 could reach Pinget through that DLL, on any Windows 10 or 11 with no runtime to bring. To check: whether
    the COM DLL's JSON carries what Capio's matching needs (local ids, product codes, the installed scope), the DLL's size, and
    what else in Capio needs newer .NET;
    Erlend, 10 Dec 2026: "For roda capio, net10 is probably better. For the stick, who know": Roda keeps Pinget.Core on .NET 10;
    the Rust route (`pinget.exe` or its COM DLL) stays open for the stick and PCs without .NET 10;
    and: "I would say we use the pinget already there. Just update it": where `pinget.exe` is already on the PC (W11PPI leaves
    it in `C:\Program Files\pinget`, on every account's PATH; Ianitor carries it), Capio uses that one rather than bringing its
    own, and keeps it up to date;
 a framework-dependent `capio.exe` follows the installed runtime's security updates, a
    self-contained one only when it is rebuilt.

## Open questions (to be settled later, not now)

- Where `capio.exe` is shipped: inside Roda's install, in W11PPI's kit, or both. It is self-contained, 78 MB as a single file (measured 10 Dec 2026) unless it is trimmed.
- Whether Roda's recommended list lives in Roda's repository or in this one as a shared default.
