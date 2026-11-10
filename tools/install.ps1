# Publishes a self-contained build, installs it per-user, and creates shortcuts.
# Prayer data in %LOCALAPPDATA%\Namaz is never touched.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/Namaz.App/Namaz.App.csproj'
$publishDir = Join-Path $root 'dist/Namaz'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs/Namaz'

Write-Host "Publishing to $publishDir ..."
dotnet publish $project -c Release -r win-x64 --self-contained true -o $publishDir -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Write-Host "Installing to $installDir ..."
New-Item -ItemType Directory -Path $installDir -Force | Out-Null
Copy-Item -Path (Join-Path $publishDir '*') -Destination $installDir -Recurse -Force

$exe = Join-Path $installDir 'Namaz.exe'
$shell = New-Object -ComObject WScript.Shell
foreach ($dir in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {
    $linkPath = Join-Path $dir 'Namaz.lnk'
    $link = $shell.CreateShortcut($linkPath)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $installDir
    $link.IconLocation = "$exe,0"
    $link.Description = 'Namaz - Prayer Tracker'
    $link.Save()
    Write-Host "Shortcut: $linkPath"
}

Write-Host "Installed. Run $exe"
