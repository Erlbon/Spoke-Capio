# UniGetUI's Windows installer managers: what they are and what Capio could use

Discovery of 10 Dec 2026, read from UniGetUI's main branch on GitHub (MIT): `src/UniGetUI.PackageEngine.Managers.WinInstaller`
(16 files) and `src/UniGetUI.PackageEngine.Managers.Generic.InstallerFeeds` (11 files), with its guide
`docs/WINDOWS_INSTALLER_FEEDS.md`. Both are new and still moving (commits from 6 Nov to 9 Dec 2026). Nothing here is decided.

## What they are

One manager, **"Installer packages"** (id `installer`): apps that no package manager carries, published as the vendor's own
`.exe` or `.msi`, unchanged, in a **feed**. A feed is a folder, a share, or a web folder with an `index.json`. Users install,
update and uninstall from it. `Generic.InstallerFeeds` is the shared part (also used for macOS `.pkg` feeds): where feeds are
declared, listing them, the web index, copying or downloading a file and checking its hash.

For most installers nothing is written by hand. UniGetUI reads from the file itself:

- **`.msi`** (through `msi.dll`): UpgradeCode, ProductCode, ProductVersion, and whether it is per-user (`ALLUSERS`,
  `MSIINSTALLPERUSER`). Installed with `msiexec /i <file> /qn /norestart`.
- **`.exe`** (its own PE reader, no library): product name, version and publisher from the version resource, and the installer
  technology with its silent switches:

  | Technology | Recognised by | Install | Uninstall |
  | --- | --- | --- | --- |
  | Inno Setup | its setup data or version comment | `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-` | `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` |
  | NSIS | the header of its appended data | `/S` | `/S` |
  | WiX bundle (Burn) | its `.wixburn` section | `/quiet /norestart` | `/quiet /norestart` |

  Any other `.exe` (InstallShield, Advanced Installer, a vendor's own) needs a manifest.
- **A manifest** beside the file (`Vendor.exe` + `Vendor.json`) fills in or overrides anything: id, name, version, install and
  uninstall switches, `uninstallKey`, `displayName`, `upgradeCode`, publisher, architectures, scope.

Other behaviour:
- **Signatures:** before running, the Authenticode signature is checked as Windows checks a download (`WinVerifyTrust`, with
  revocation). Unsigned or untrusted files are refused, unless the catalogue says `allowUnsignedPackages`.
- **Hash:** a web feed's `index.json` (written by `UniGetUI.exe pkg-index <folder>`) carries each file's SHA-256; the copied or
  downloaded file is refused when it differs.
- **Is it installed?** (`InstalledMatcher`), in this order: the manifest's `uninstallKey`; for an `.msi` its UpgradeCode (the
  related products Windows Installer lists) or ProductCode; for a WiX bundle its upgrade code; and **for any other `.exe`, by
  name**: the Apps and Features name, normalised, from the same publisher, with the same major version.
- **Receipts:** after an install, UniGetUI remembers which version the installer actually left in Apps and Features, so an
  installer that registers a slightly different version is not offered as an update again.
- **Several versions in a feed:** the newest that runs on the PC; a native build wins (arm64 over x64 over x86).
- **Skipped:** files with `uninst` in the name; an `.msi` that needs a cabinet beside it.
- **Elevation:** an installer for every user asks through UAC; a per-user one does not; an `.exe` that fails with "elevation
  required" is started again elevated.
- **Uninstall:** what the app registered, made silent: `msiexec /x`, the app's quiet uninstall command, or its uninstaller with
  the technology's or the manifest's switches. One that cannot be made silent is refused.

## Where it meets Roda, W11PPI and App Transfer

This is the same idea as W11PPI's saved installers and App Transfer's picked installers, done in C# with tests:

| Need | Today | What UniGetUI's code gives |
| --- | --- | --- |
| Silent switches for a saved file | W11PPI: from winget's manifest, or the usual switches for NSIS, Inno and Burn (`Get-InstallerSupport`) | read from the file itself; manifest for the rest |
| A file a technician picked on the old PC (App Transfer) | `args` and `interactive` written by hand | the same reading, so most picked files need nothing written |
| Is the file the publisher's? | W11PPI: SHA-256 against winget's manifest; hand-picked files: nothing | Authenticode check on every file, plus SHA-256 from an index |
| Is it installed, and which version? | Capio: Pinget's and Chocolatey's lists | `uninstallKey`, UpgradeCode, ProductCode, receipts |
| A folder of installers to update from | W11PPI: the stick's `Deploy\Installers` | a feed: a folder, a share (a NAS), or a web folder |

Possible uses:
1. **A Capio "folder" manager**, key `installer/<feed>/<id>`: a share on the home NAS, or the stick's own folder, as a source of
   programs no catalogue has, installed and updated like the rest.
2. **Reading any installer file**: the stick's saved installers and App Transfer's picked files get their identity, version,
   switches and signature from the file. W11PPI cannot call C# (PowerShell 5.1), so this would serve Capio and Roda; W11PPI keeps
   its own switch table unless that changes.
3. **The `index.json` shape** for a stick or share written by Capio (section 3a of `w11ppi-v1-review.md`), so the same folder
   is readable by UniGetUI too.

## What clashes with Capio's rules

- **Matching an `.exe` by name.** Capio never matches by name. An `.exe` without an `uninstallKey` in its manifest (and not an
  MSI or WiX bundle) would count as **linked by name only**: listed, never updated or uninstalled until `capio confirm`, as for
  Pinget's name-only matches today.
- **Running a second time after a failure:** fine as it is: UniGetUI retries elevated only when the first start was refused
  (error 740), so the installer never ran.

## What taking it would cost

- The `Internal` classes are small and mostly self-contained: PE reader 16 KB, installer metadata 13 KB, runner 12 KB, MSI
  database 10 KB, matcher 4 KB, Apps and Features reader 5 KB, receipts 3 KB. They lean on UniGetUI's core for logging, settings,
  version comparison and the Authenticode wrapper (`AuthenticodeSignature`, in `UniGetUI.Core.Tools`), which would be copied or
  replaced. No NuGet packages beyond .NET; `msi.dll` and `wintrust.dll` are part of Windows.
- MIT, as the rest taken from UniGetUI: the notice in `THIRD-PARTY-NOTICES.md` already covers it; a note of what was taken.
- The Devolutions Agent and catalogue-file parts (`CatalogFeeds`, `%ProgramData%\Devolutions\UniGetUI\SoftwareCatalog.json`)
  are UniGetUI's own setup and would be left out.
