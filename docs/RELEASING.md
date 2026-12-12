# Releasing AgentNet

Each platform has its own version, its own Git tags and its own GitHub Releases. A Windows release never waits for a macOS or iOS release.

## Tag names

Tags are `<platform>/v<MAJOR>.<MINOR>.<PATCH>`:

| Platform | Folder    | Example tag          | Release artifacts                          |
|----------|-----------|----------------------|--------------------------------------------|
| Windows  | `windows/`| `windows/v1.1.0`     | `AgentNet-Setup-1.1.0.exe`                 |
| macOS    | `macos/`  | `macos/v0.1.0`       | `AgentNet-0.1.0.dmg` (planned)             |
| iOS      | `ios/`    | `ios/v0.1.0`         | TestFlight / App Store (planned)           |

- Use [Semantic Versioning](https://semver.org/). Pre-releases use a suffix: `windows/v1.2.0-rc.1`.
- Shared code and assets in `shared/` are versioned through the platform that uses them. A change there is released as a new tag for each affected platform.
- Create tags only from `main` after the changes are merged.

## Release steps

1. Update the version in the platform code (Windows: `Version` in `windows/app/src/Ui.cs`, the `AssemblyVersion` attributes, and the shortcut description in `windows/app/install.ps1`).
2. Add release notes from `shared/design/docs/release-notes-template.md`.
3. Commit, then tag:
   ```powershell
   git tag -a windows/v1.2.0 -m "Windows 1.2.0"
   git push origin windows/v1.2.0
   ```
4. Build the artifacts, then create the GitHub Release for that tag and attach them. Binaries are never committed to the repository.

## Repository rules

- No personal paths, IP addresses, server names, keys or tokens in code, docs or commits. `proxy.json` uses environment variables such as `%LOCALAPPDATA%`.
- Build outputs (`*.exe`, `build/`, `bin/`, `obj/`) are ignored by `.gitignore`.
- Runtime state (`settings.ini`, `paused`, logs) belongs in `%ProgramData%\AgentNetGuard` on the user's machine, never in the repo.

## Not done yet

- The release pipeline (build scripts and CI for Windows, then macOS and iOS) is not in the repo yet.
- The installer build (`Setup.exe`) needs a script that resolves the duplicate assembly attributes between `Setup.cs` and `Core.cs`.
