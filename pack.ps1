# Packages Spoke-Capio into release\Spoke-Capio-<version>-win-x64.zip, which has .NET in it, and Spoke-Capio-<version>-win-x64-net10.zip,
# for Roda, which gives its Spokes one .NET 10 to share; + SHA256SUMS. Roda's Spokes page reads these files.
# -MaxCpu caps the build's threads (0: no cap).
param([int]$MaxCpu = 0)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
$name = "Spoke-Capio-$version-win-x64"
if (Test-Path release) { Remove-Item release -Recurse -Force }

$cap = if ($MaxCpu -gt 0) { @("-m:$MaxCpu", '-nr:false', '-p:UseSharedCompilation=false') } else { @() }
foreach ($withDotNet in $true, $false) {
    $zip = if ($withDotNet) { $name } else { "$name-net10" }
    $dir = Join-Path $PSScriptRoot "release\$zip"
    # One file here only: set in the project, it would leave capio.exe out of Roda's publish.
    & dotnet publish src\Capio.Cli\Capio.Cli.csproj -c Release --self-contained $withDotNet.ToString().ToLowerInvariant() -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $dir @cap
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
    Get-ChildItem $dir -Filter *.pdb | Remove-Item
    Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, part.json $dir
    Compress-Archive -Path "$dir\*" -DestinationPath "release\$zip.zip"
    Remove-Item $dir -Recurse -Force
}
Copy-Item part.json release   # Roda reads it from the release before it downloads the zip
$sums = Get-ChildItem release -File | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n" }
[IO.File]::WriteAllText("$PSScriptRoot\release\SHA256SUMS", -join $sums)
Get-ChildItem release
