# Publishes a new Namaz version to the PUBLIC releases repo (installer + update files).
# The source code goes to the PRIVATE repo with a normal `git push`; this script checks that
# it has been pushed first so the two repos never disagree.
#
#   1. Raise <Version> in Directory.Build.props
#   2. Commit and `git push origin main`
#   3. .\tools\publish-release.ps1 [-Notes "What changed"]
param([string]$Notes = '')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$gh = if (Get-Command gh -ErrorAction SilentlyContinue) { 'gh' } else { 'C:\Program Files\GitHub CLI\gh.exe' }
$releasesRepo = 'msf1010/Namaz-Releases'
$env:PATH += ";$env:USERPROFILE\.dotnet\tools"

Push-Location $root
try {
    if (git status --porcelain) { throw 'There are uncommitted changes. Commit and push them to the private repo first.' }
    git fetch origin --quiet
    if ((git rev-parse HEAD) -ne (git rev-parse origin/main)) { throw 'Local commits are not pushed to the private repo yet. Run: git push origin main' }

    [xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
    $version = ($props.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
    $tag = "v$version"

    # "release not found" is the expected answer here, so don't let gh's stderr stop the script.
    $ErrorActionPreference = 'Continue'
    & $gh release view $tag --repo $releasesRepo *> $null
    $exists = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = 'Stop'
    if ($exists) { throw "Release $tag already exists. Raise <Version> in Directory.Build.props first." }

    if (Test-Path releases) { Remove-Item releases -Recurse -Force }
    & (Join-Path $PSScriptRoot 'make-installer.ps1') -Version $version

    $files = Get-ChildItem releases -File | ForEach-Object { $_.FullName }
    if (-not $Notes) { $Notes = "Namaz $version. Download NamazTracker-win-Setup.exe and double-click it. Updates install automatically." }
    & $gh release create $tag @files --repo $releasesRepo --title "Namaz $version" --notes $Notes
    if ($LASTEXITCODE -ne 0) { throw 'Creating the release failed.' }
    Write-Host "Published $tag to https://github.com/$releasesRepo/releases/latest" -ForegroundColor Green
}
finally { Pop-Location }
