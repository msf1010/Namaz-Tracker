# Namaz - working notes

WPF (.NET 8) prayer tracker. Projects: `src/Namaz.Core`, `src/Namaz.Data`, `src/Namaz.App`; tests in `tests/`.

## Two GitHub repos - always keep both in sync

- **Private `msf1010/Namaz-Tracker`** (this repo, `origin`): the source code. Every change is committed and
  pushed here with `git push origin main`.
- **Public `msf1010/Namaz-Releases`**: installers only, no code. The installed app's auto-updater reads it
  (`Services/AppUpdater.cs`) and friends download from it.

When the user asks to push, ship, release or "push to git" after changes:
1. Commit and push the code to the private repo.
2. If the app changed in a way users should get, ALSO publish a release: bump `<Version>` in
   `Directory.Build.props` (it must be higher than the last release), commit and push, then run
   `.\tools\publish-release.ps1 -Notes "..."`. It builds `Setup.exe` with Velopack and creates the release in
   the public repo. Also add a short entry for the new version to `Services/WhatsNew.cs` first: it is
   the one-time "What's new" popup users see after updating. Never put source code in the public repo, and never publish releases to the private one.

Local install for testing (not the friend installer): `tools\install.ps1`, or `rebuild-and-restart.bat`.
`gh` lives at `C:\Program Files\GitHub CLI\gh.exe` and is logged in as msf1010.
