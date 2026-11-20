# Builds the one-click installer (Namaz-Setup.exe) and the update packages.
#
#   .\tools\make-installer.ps1                 # uses <Version> from Directory.Build.props
#   .\tools\make-installer.ps1 -Version 1.2.0  # explicit version (must be higher than the last release)
#
# Output goes to releases\. Upload EVERYTHING in that folder to a GitHub release (tag v<version>);
# installed copies find updates from it automatically.
param([string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not $Version) {
    [xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
    $Version = ($props.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
}

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
    throw "The 'vpk' packaging tool is missing. Install it once with: dotnet tool install -g vpk"
}

$project = Join-Path $root 'src/Namaz.App/Namaz.App.csproj'
$publishDir = Join-Path $root 'dist/installer-build'
$outDir = Join-Path $root 'releases'

if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

Write-Host "Publishing Namaz $Version ..."
dotnet publish $project -c Release -r win-x64 --self-contained true -o $publishDir -v q -nologo "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Keep earlier releases in the folder so vpk can build small delta updates.
Write-Host "Packaging installer ..."
vpk pack --packId NamazTracker --packTitle Namaz --packAuthors Namaz --packVersion $Version `
    --packDir $publishDir --mainExe Namaz.exe --runtime win-x64 `
    --icon (Join-Path $root 'src/Namaz.App/Assets/namaz.ico') `
    --outputDir $outDir
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed ($LASTEXITCODE)" }

Write-Host ""
Write-Host "Done. Send your friend: $outDir\NamazTracker-win-Setup.exe" -ForegroundColor Green
Write-Host "For automatic updates, upload everything in $outDir to a GitHub release tagged v$Version."
