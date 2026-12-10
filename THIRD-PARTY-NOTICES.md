# Third-party notices

Spoke-Capio is licensed under the Apache License 2.0 (see `LICENSE`). It adapts code from the projects below and
ships the libraries below inside `capio.exe`. Each entry keeps the notice of its licence and names where it is used.

## UniGetUI (MIT)

Source: https://github.com/Devolutions/UniGetUI, master branch at commit 986b923 (10 Dec 2026).
Spoke-Capio's design follows UniGetUI's package engine (`src/UniGetUI.PackageEngine.*`, see `docs/DESIGN.md`, section 9).
Code adapted from it, each file saying so in its header:

- `src/Capio.Engine/Managers/Pinget/PingetMapper.cs`, from
  `src/UniGetUI.PackageEngine.Managers.WinGet/ClientHelpers/PingetCliHelper.cs` (BuildUpdatePackages,
  BuildInstalledPackages) and `src/UniGetUI.PackageEngine.Managers.WinGet/WinGet.cs` (GetLauncherGameSource).
- `src/Capio.Engine/Managers/WinGet/WingetCli.cs`: the winget command lines follow
  `src/UniGetUI.PackageEngine.Managers.WinGet/Helpers/WinGetPkgOperationHelper.cs` (_getOperationParameters).
- `src/Capio.Engine/Managers/Chocolatey/ChocolateyManager.cs`: parsing and command lines follow
  `src/UniGetUI.PackageEngine.Managers.Chocolatey/Chocolatey.cs` (ParseAvailableUpdates, ParseInstalledPackages,
  ThrowIfListingFailed) and `Helpers/ChocolateyPkgOperationHelper.cs` (_getOperationParameters, _getOperationResult).

Modelled on it, with no code taken: the three kinds of hold in `src/Capio.Engine/Holds/Hold.cs` follow
`src/UniGetUI.PackageEngine.PackageManagerClasses/Packages/Classes/IgnoredUpdatesDatabase.cs`.

Nothing is taken from UniGetUI's telemetry, user interface or `UniGetUI.Core.*` projects.

```
MIT License

Copyright (c) 2025 Martí Climent

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Libraries shipped in capio.exe

### Devolutions.Pinget.Core 0.15.0 (MIT)

Source: https://github.com/Devolutions/pinget. Used by `src/Capio.Engine/Managers/Pinget/PingetManager.cs`.

```
MIT License

Copyright 2021-2026 Devolutions Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Devolutions.Psign.Core 0.10.0 (MIT)

Source: https://github.com/Devolutions/psign. Brought in by Pinget.Core (installer signature checks).

```
MIT License

Copyright 2024-2026 Devolutions Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### YamlDotNet 17.0.1 (MIT)

Source: https://github.com/aaubry/YamlDotNet. Brought in by Pinget.Core (winget manifests).

```
MIT License

Copyright (c) Antoine Aubry and contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Microsoft.Data.Sqlite and Microsoft.Data.Sqlite.Core 10.0.15 (MIT)

Source: https://github.com/dotnet/efcore. Brought in by Pinget.Core (winget source indexes).

```
MIT License

Copyright (c) .NET Foundation and Contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### SQLitePCLRaw 2.1.13 (Apache License 2.0)

Source: https://github.com/ericsink/SQLitePCL.raw. Packages `SQLitePCLRaw.core`, `SQLitePCLRaw.provider.e_sqlite3`,
`SQLitePCLRaw.bundle_e_sqlite3`, `SQLitePCLRaw.lib.e_sqlite3`. Brought in by Microsoft.Data.Sqlite.
Copyright 2014-2024 SourceGear, LLC. Licensed under the Apache License, Version 2.0; the full text is in `LICENSE`.

### SQLite (public domain)

The `e_sqlite3` native library bundled by SQLitePCLRaw is SQLite, which its authors have dedicated to the public
domain: https://www.sqlite.org/copyright.html
