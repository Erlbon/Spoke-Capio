# Packages Spoke-Capio into release\Spoke-Capio-<version>-win-x64.zip + SHA256SUMS, the files Roda's Spokes page reads.
# -MaxCpu caps the build's threads (0: no cap).
param([int]$MaxCpu = 0)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
$name = "Spoke-Capio-$version-win-x64"
if (Test-Path release) { Remove-Item release -Recurse -Force }
$dir = Join-Path $PSScriptRoot "release\$name"

$cap = if ($MaxCpu -gt 0) { @("-m:$MaxCpu", '-nr:false', '-p:UseSharedCompilation=false') } else { @() }
# One file here only: set in the project, it would leave capio.exe out of Roda's publish.
& dotnet publish src\Capio.Cli\Capio.Cli.csproj -c Release -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $dir @cap
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
Get-ChildItem $dir -Filter *.pdb | Remove-Item
Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, part.json $dir

Compress-Archive -Path "$dir\*" -DestinationPath "release\$name.zip"
Remove-Item $dir -Recurse -Force
Copy-Item part.json release   # Roda reads it from the release before it downloads the zip
$sums = Get-ChildItem release -File | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n" }
[IO.File]::WriteAllText("$PSScriptRoot\release\SHA256SUMS", -join $sums)
Get-ChildItem release
