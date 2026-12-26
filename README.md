# Spoke-Capio

Capio installs Windows programs and keeps them up to date. It is the programs engine of [Roda](https://github.com/Erlbon/Roda), and it also works alone as a command, `capio.exe`. *Capio* is Latin for "I take, I get".

With Capio you can:

- see which programs have an update, and install the updates
- find, install and uninstall programs
- hold a program back, so that Capio does not update it
- save the installers for a W11PPI stick

Capio gets programs from winget's catalogue and from Chocolatey. It names a program by its package id, for example `Mozilla.Firefox`, and not by its name.

## Install

Roda has Capio built in: you do not need to install it. To use the command alone:

1. Download `Spoke-Capio-<version>-win-x64.zip` from [the releases](https://github.com/Erlbon/Spoke-Capio/releases).
2. Unpack the zip file in a folder.
3. Open PowerShell in that folder and run `.\capio.exe --help`.

You do not need to install .NET. The smaller zip, whose name ends in `-net10`, is for Roda, which has .NET 10 for it.

## Commands

> [!WARNING]
> Capio asks no question before it installs, updates or uninstalls a program. The uninstaller of a program runs silently, and it can delete the program's settings. Check the package id first with `capio list`.

| Command | What it does |
|---|---|
| `capio updates` | Lists the programs that have an update |
| `capio list` | Lists the installed programs that Capio knows |
| `capio search <words>` | Finds programs that you can install |
| `capio install <id>` | Installs a program |
| `capio update <id>` | Updates one program |
| `capio update --all` | Updates every program that has an update |
| `capio uninstall <id>` | Uninstalls a program |
| `capio hold <id>` | Holds a program back |
| `capio unhold <id>` | Lets Capio update the program again |
| `capio holds` | Lists the programs that are held back |
| `capio confirm <id>` | Says that a match by name is right |
| `capio download --w11ppi <Deploy folder>` | Saves the installers for a W11PPI stick |

`capio --help` shows every option. These are the most used:

- `--interactive` shows the windows of the installer.
- `--accept-agreements` accepts the licence agreements of the package.
- `--source chocolatey` is necessary for the programs that Chocolatey installed. Run Capio as administrator for these.
- `--skip <version>` holds back one version only, and `--until <yyyy-mm-dd>` holds back until a date. Use them with `capio hold`.

## Programs marked "check"

Sometimes only the name links an installed program to a package. The Match column then shows "check". Capio does not update or uninstall that program, because it could be a different one with the same name.

If the match is right, run `capio confirm <id>`.

## What Capio keeps on your PC

Capio keeps two files in `%LOCALAPPDATA%\Spoke-Capio\`:

- `holds.json`: the programs that you hold back
- `matches.json`: the matches that you confirmed

## For developers

[docs/DEVELOPING.md](https://github.com/Erlbon/Spoke-Capio/blob/main/docs/DEVELOPING.md) tells how to build Capio and how to call it from another program. The design is in [docs/DESIGN.md](https://github.com/Erlbon/Spoke-Capio/blob/main/docs/DESIGN.md).

## Licence

Apache License 2.0, see [LICENSE](LICENSE). [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists the code adapted from UniGetUI (MIT) and the libraries in `capio.exe`.
