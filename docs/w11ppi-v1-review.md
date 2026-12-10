# W11PPI as version 1: what to take, and a better W11PPI from Capio's parts

Written 10 Dec 2026 after reading W11PPI's packs, Software page and software engine. W11PPI is version 1 of the same
idea; Spoke-Capio with Roda's "Add recommended programs" window is version 2. Nothing here is decided: it is a list to
choose from.

## 0. W11PPI's aims and limits (Erlend, 10 Dec 2026)

- A reusable tool. "The pre-installer is configurable. And the harddisk phase of a new install. After that, it should automate
  as much as possible." The choices (the bundle of programs among them) are made when the stick is built; the disk is chosen by
  hand at install time; everything after that runs on its own, fire and forget for the person installing.
- It may run with no network; saved installers are the route that always works.
- It never counts on Capio being on the PC. It may offer Capio at the end, as one program of the bundle.
- LTSC has no Store, which is why it uses Pinget; Store-only programs cannot be offered.
- W11PPI has two parts: the pre-installer, which builds the stick, and the post-installer (wizard and engine) on the new
  machine. How the aims above apply to each part is the owner's to say; W11PPI's README is not to be changed from here.

## 1. What version 1 does better (worth taking into Capio and the shared list)

| W11PPI has | Capio and Roda today | Worth taking |
| --- | --- | --- |
| A licence on every program: an SPDX id, `public-domain`, `freeware` or `proprietary`, taken from the project's own LICENSE | nothing; Paid and Shareware say what it costs, not the licence | **Yes.** Cost (free, paid, shareware) and licence are two different facts: Chrome is free but closed, WinRAR is closed and shareware. Keep both |
| `open_alternative` required on every closed program, checked to exist and to be open itself; **Open source only** swaps a ticked closed program for its alternative | nothing | **Yes.** It fits job lines exactly: the alternative is on the same line. The check could even be "a closed program's line has an open program", so the field becomes optional |
| Tiers: `core` (small, useful everywhere), `optional`, `heavy` (big download, long install), with a tick box per tier | Classic and Choice bundles | **Partly.** `heavy` is useful as a fact (a warning, a filter). The tier tick boxes are bundles under another name |
| Profiles: named selections (Workstation, Media/NAS), and a profile built from what an old PC had | Choice and Classic are the only bundles | **Yes, as one idea:** a bundle is a named set. Choice and Classic are bundles computed from stamps; a profile is a bundle written out by hand |
| `depends_on`: installed first, ticked together, the program skipped when its dependency fails | nothing | **Yes**, in the engine (the order) and in the window (tick together) |
| Machine-wide installs (`--scope machine`), a program with only a per-user installer refused with that reason | Capio installs in the program's own scope | **Yes, as an option:** W11PPI needs machine scope (its deploy account is deleted at the end); Roda can keep the default |
| MSIX packages (NanaZip, WinDbg, Claude): downloaded through pinget and **provisioned** for every account | not handled | **Yes**, behind the same machine-scope option |
| A time limit per install (`timeout_minutes`), the installer killed and listed after it | no time limit | **Yes** |
| Installers that need clicks run last, so the silent ones are not held up | one after the other in list order | **Yes**, cheap |
| One log file per install, kept for afterwards | the log is in the result only | **Yes** |
| Saved installers: downloaded before, checked against the manifest's SHA-256, installed with no network | needs the network | **Yes, for W11PPI** (a stick works offline); Roda does not need it |
| `params` for Chocolatey, `args` for local installers, `post` (a command after a good install), `ensure_on_path` | nothing | Later, when a program needs it |
| Programs installed at the first user's first sign-in, for that user only | n/a | Stays in W11PPI; it would call Capio with user scope |
| `tests\check.ps1` checks the catalogue: licence, alternative, genre, ids, profiles | a unit test reads Roda's list | **Yes:** a `capio check-list` command both projects run in their tests |

## 2. What version 2 does better (the parts that would make W11PPI better)

| Capio and Roda have | W11PPI today |
| --- | --- |
| **The after-check:** the installed programs are listed again; an install is done only when the package shows up, an update only when the version changed and the uninstall key still belongs to the same package | an exit code of 0 (or 3010) counts as installed |
| **Never a second installer run:** a manager that threw never started the installer, so the next may try; once an installer ran, its result is final | Chocolatey is tried after any pinget failure or time-out, so the same program can be run twice |
| **Matching by id and source, never by name**, with Chocolatey's `.registry` snapshots so a program Chocolatey installed is not also claimed by winget | `Get-ThisPcPingetMap` takes pinget's own match, name matches included |
| **Updates and holds** (skip a version, hold until a date, hold always), and an update check | installs once at deploy; nothing keeps the programs current afterwards |
| **Pinget inside the process** (the library, pinned by NuGet) | pinget.exe downloaded, its SHA-256 and signature checked, called per program |
| **Job lines:** programs that do the same job sit together, so alternatives are visible | genres are free text ("Images", "Browsers"): close to job lines, but coarser and not shared with anything |
| **Stamps** (Choice, Classic, New, Paid, Shareware) and bundles that take one program per line | tiers and profiles only |
| **The window:** groups on the left with how many are ticked, job lines on the right, filters that hide without unticking | cards grouped by genre, licence, pack or tier; "Open source only" unticks |

## 3. A better W11PPI built from Capio's parts

Erlend, 10 Dec 2026: "W11ppi is not going to be used on machines with capio. It is a pre-installer for machines that should
get a new windows install." So W11PPI does not lean on Capio being on the PC, before or after: what it shares with version 2
is the data and the design.

1. **One shared catalogue** in Spoke-Capio, read by Roda and by W11PPI's build (it copies the catalogue onto the stick, as it
   copies its packs today). It needs W11PPI's fields (licence, alternative, tier or heavy, depends_on, params, args, first
   sign-in) as well as Roda's (categories, stamps), so it outgrows the seven-column TSV: a JSON file per group, much like
   W11PPI's packs, is the likely shape. A project may add its own entries (W11PPI's Roda, Dossier, Claude).
2. **The picker's rules** (job lines, stamp order, one program per line for a bundle, filters) written down once in the
   catalogue's documentation and checked by tests in both projects, so W11PPI's PowerShell page and Roda's window behave alike.
3. **W11PPI's Software page gets layout A:** groups on the left, job lines, stamps, bundles. Its tiers and profiles become bundles,
   and "Open source only" becomes a fourth filter. A mockup first.
4. **W11PPI's engine takes version 2's rules** in its own PowerShell: an installer that has run is never run again by another
   route (Chocolatey only when pinget never started the installer), and the after-check (installed only when the program shows
   up in the list). W11PPI does not carry `capio.exe` (Erlend, 10 Dec 2026).
6. **Capio may be offered at the end** of W11PPI, as one more program the new PC can get (Erlend, 10 Dec 2026: "We can perhaps
   offer it at the end of w11ppi. But we cannot plan that it is at the pre-installation"). Nothing in the deploy may count on it.
7. **The pre-installation may run with no network** (Erlend, 10 Dec 2026). So the shared catalogue has to be complete on the stick
   (no lookups while picking), W11PPI's saved installers (checked against SHA-256) are the route that always works, and Pinget and
   Chocolatey are used only when there is a network. The picker must not need the network either: no live versions, no
   download counts, no "installed" check against a catalogue online. Stamps, licences and job lines are all in the file, so this
   holds.
5. **Capio takes from W11PPI** what helps Roda: the licence and alternative, depends_on, the time limit, click-needing installers
   last, a log per install, `check-list`. Machine scope, MSIX provisioning and saved installers matter only for W11PPI and stay
   there.

Dropped after Erlend's notes: W11PPI calling or carrying `capio.exe` (slice 4's planned switch of W11PPI's engine), reading the old PC with `capio list`, and counting on Capio for anything in the deploy.

## 3b. A small offline Capio: dropped

Written up as "the full Capio saves installers on the build PC, a small offline core installs them on the stick"; Erlend,
10 Dec 2026: "No, that is just a shittier capio. W11ppi does that already". W11PPI's saved installers already do this.

## 3a. The best use: Capio fills the stick (Erlend, 10 Dec 2026)

"The best user case for capio is perhaps to download the software that w11ppi can install during the boot." Capio runs on
the PC that builds the stick (which has a network, and may have Capio already), never on the machine being installed:

- A new command, something like `capio download --list <bundle> --to <Deploy\Installers>`: each program's installer
  through Pinget.Core's download (it has one: `DownloadResult`, the same as `winget download`, with the manifest's SHA-256
  checked), so no winget is needed on the build PC. Programs whose manifest forbids downloading are skipped and listed.
- W11PPI does this today with `Tools\Save-Installers.ps1`, which calls `winget download` and writes
  `Deploy\Installers\manifest.json` (version, SHA-256, size, licence, installer type, silent switches). To keep W11PPI's
  engine as it is, Capio would write that same manifest, so W11PPI needs no change. Decided by Erlend and built on 10 Dec 2026
  as `capio download --w11ppi <Deploy folder>` (DESIGN.md, section 7): the same manifest, compared with Save-Installers.
- Run again, it updates: a newer version is downloaded, checked, and replaces the old file.
- Gains over today: no winget on the build PC, ids matched by id and source, the same catalogue Roda uses.
- "And then capio can come along to manage it." Capio's own installer is saved onto the stick with the rest, and when the
  bundle includes it, W11PPI installs it like any other program at the end. From then on Capio manages the programs on the new
  PC: updates, holds, and the waiting installs of section 3c. W11PPI's deploy never uses it; it is only a passenger.
- "If we have net access. If not, we have to run capio at the end after install." With a network during the install, W11PPI
  installs the whole bundle itself (saved files, then Pinget and Chocolatey). Without one, it installs what the stick holds, and
  Capio, installed at the end, gets the rest afterwards (section 3c).

## 3b. App Transfer: the other thing on the stick (Erlend, 10 Dec 2026)

"We are amenable to change, but keep in mind the app transfer in ianitor which also delivers data." The stick already carries a
second delivery besides W11PPI's own installers: an App Transfer hand-off (W11PPI's `docs\app-transfer-handoff.md`, format 1,
written by IanitorPE's App Transfer and by W11PPI's "Read this PC", read by W11PPI), one folder per old PC under
`\w11ppi\app-transfer\<PC>-<date>\`: the old PC's programs (`manager` choco/winget/pinget/scoop/local, `id`, `sources`,
`ticked`, `user`), installer files, the old users, and the users' copied files (`.data.json`, `data\<user>\<key>\`).

What that means for Capio:
- **Capio never touches the data** (files, users, settings): that is App Transfer's and W11PPI's. Capio only deals with programs.
- **The hand-off's programs are a program list too.** Their ids are winget ids (installed through Pinget) or Chocolatey ids,
  never names, so Capio can read them as they are: download their installers onto the stick like the bundle's, and take the
  ones still missing after an offline install as waiting installs (section 3c).
- **Any change to the hand-off format is agreed with Ianitor's side**, since IanitorPE writes it; it is "the one place IanitorPE's
  App Transfer and W11PPI must agree". Readers ignore unknown fields, so Capio's additions (say, a saved file's SHA-256 for a
  downloaded installer) can be added without breaking format 1.
- **The two manifests:** W11PPI's `Deploy\Installers\manifest.json` (the bundle's installers) and the hand-off's `installers\`
  (the old PC's). If Capio fills both, one manifest shape for both would be simpler; the hand-off's `local` entries already
  carry `args` and `interactive`.

### 3b.1 One manifest for both, or two? A critical look (10 Dec 2026, for Erlend to decide)

What the two are today:

| | `Deploy\Installers\manifest.json` | the hand-off's `installers\` |
| --- | --- | --- |
| what | the catalogue's installers, downloaded from winget's catalogue | files a technician picked on the old PC (1381C), or none |
| written by | `Tools\Save-Installers.ps1` on the build PC, online | IanitorPE (Windows PE) or W11PPI's Read this PC, on the old PC |
| trust | SHA-256 checked against winget's manifest: the file is the publisher's | no upstream hash: only "the file the technician picked" |
| silent | required (a non-silent installer is not saved) | may be interactive ("needs you", run last) |
| lifetime | kept and refreshed for every stick | one old PC, used once (`used_on`), then done |
| owner | W11PPI alone | agreed with Ianitor (format 1) |

For one shape:
- One "install a saved file" routine (hash check, switches, interactive last, time limit) instead of two descriptions of the
  same thing.
- A program in both (Chrome in the bundle and on the old PC) would be saved once.

Against:
- They differ in trust, lifetime and owner. Merging them puts a hand-picked file and a hash-verified catalogue download in one
  list, where the difference is easy to lose.
- Changing the hand-off costs an agreement with Ianitor, for a gain that is mostly tidiness.
- **The case is rarer than it looks.** Capio would fill the hand-off only on a PC with a network and Capio, between reading the
  old PC and installing the new one. IanitorPE runs in Windows PE, where Capio (.NET 10) is not there, and "Read this PC" runs on
  the old PC, which cannot be counted on to have Capio either. So the hand-off's programs would rarely be downloaded ahead.
- The overlap is already handled: a hand-off program that is in the catalogue is written with the catalogue's own id (1372B), so
  it can use the catalogue's saved file. Only the hand-off programs outside the catalogue are left.

A middle way, if wanted: keep both files where they are, and share only the **shape of one saved-installer entry** (file,
SHA-256, size, version, installer type, switches, interactive, and where it came from: a winget id, a Chocolatey id, or picked
by hand). The hand-off could carry it as an optional field on a package, which format 1's readers ignore. Hand-off programs
outside the catalogue that need the network become Capio's waiting installs (3c) rather than downloads.

My reading: **keep two manifests**; take the shared entry shape only when a second routine to install saved files actually
appears.

Erlend, 10 Dec 2026: "A common stick would be reused often. The app transfer are unique cases." So: **two manifests.** The
stick's manifest is the one Capio writes and keeps up to date, built for reuse; the hand-off stays as it is, agreed with
Ianitor, and its programs outside the catalogue become waiting installs.
Capio still **reads** the hand-off (Erlend: "There is no reason why capio can't read the other manifest"): it imports a format-1
hand-off's programs as they are, without changing the format, the same way it imports the stick's manifest. It reads only the
program list, never the data.
"We flag the apps we can, we ignore the ones we have to" (Erlend, 10 Dec 2026). From either file, Capio takes:
- **flagged** (Capio knows and keeps them): programs with a winget id (`winget` or `pinget`, through Pinget) or a Chocolatey id
  (`choco`), also through `sources`;
- **ignored**: `local` files picked by hand (no id, nothing to update from), `scoop` (until Capio's Scoop manager, on its roadmap, is built), and the hand-off's
  `organisation`, `not_matched` and `not_moved` lists. Ignored ones are counted and named in the import's result, not dropped
  silently.

If a common format is chosen, Capio must also **import** it (Erlend, 10 Dec 2026: "we should also allow importing that Into
capio"): reading a hand-off or a manifest in that format into Capio's own state, so its programs become waiting installs, or
programs Capio knows and keeps up to date, without being entered again.

## 3c. Idea: installs that wait for the network (Erlend, 10 Dec 2026)

"We can give it an install list that it will trigger when the network is there again." And: "W11ppi is a reusable tool. So we
set a certain bundle of programs, and it is fire and forget for the installer." Not built; the shape so far:

- **Everything is chosen beforehand**, in the bundle W11PPI is set up with (a profile), not during the run: which programs, and
  whether Capio is one of them. Licence terms are accepted when the bundle is made. The person who runs the installer is never
  asked anything.
- W11PPI's run installs what it can from saved installers. When the bundle includes Capio, Capio is installed from its saved
  installer like any other program, and the programs that need the network are handed to it as an install list in the shared
  catalogue's format (ids and sources, never names). Without Capio in the bundle, they are listed in W11PPI's report, as
  "install by hand" is today.
- Capio keeps the list as **waiting installs** in its state. Capio already has `install --list`; new are the waiting list, the
  trigger, and taking each program off the list once the after-check finds it installed, with a failed one retried a few times,
  then reported.
- **The trigger follows from fire and forget:** a scheduled task that Windows starts when a network connects (an event
  trigger), running as SYSTEM so machine-wide installs need no prompt and nobody has to sign in. It removes itself when the list
  is empty. It does not need Roda.
- Roda, if the bundle includes it, shows the result in its action centre afterwards; the installs never wait for it.

## 4. Things to settle first

- **The catalogue's format and home** (point 1): this decides everything after it.
- **LTSC has no Microsoft Store**, which is why W11PPI uses Pinget: Pinget reads winget's catalogue without the Store or App
  Installer. What it does not fix is a program that exists *only* in the Store's own catalogue (source `msstore`, for example
  PaintFE): W11PPI's engine always passes `--source winget`, because "the Microsoft Store source (msstore) does not work on LTSC"
  (its own note in `Deploy\Engine\Software.ps1`). The catalogue needs to mark such programs, and W11PPI hides them. Whether Pinget
  can install an msstore program at all, even on Windows with the Store, has not been tried yet.
- **Python never from Chocolatey** (W11PPI, 6 Dec 2026): today this is simply "no Chocolatey id" in the data; the shared
  catalogue keeps it that way.
