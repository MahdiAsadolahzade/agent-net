# Releasing AgentNet

AgentNet has **one version and one release** for all platforms. The version is in the `VERSION` file at the repository root. A release builds Windows, Linux and macOS artifacts from the same commit.

## Version and tags

- `VERSION` holds `MAJOR.MINOR.PATCH` (for example `1.2.0`). It is the only place you change the version. `windows/build.ps1`, `linux/packaging/build.sh` and `macos/packaging/build.sh` read it.
- Tags are `v<VERSION>`, for example `v1.2.0`. The release workflow fails if the tag and `VERSION` do not match.
- Pre-releases use a suffix in `VERSION` and the tag, for example `1.3.0-rc.1` and `v1.3.0-rc.1`. The workflow marks them as pre-releases.
- Use [Semantic Versioning](https://semver.org/).

## Release steps

1. Set `VERSION` (for example `1.2.0`). Commit it with the changes.
2. Write the release notes in `docs/release-notes/v<VERSION>.md` (start from `shared/design/docs/release-notes-template.md`). Include the checksums section only after the build.
3. Make sure CI on `main` is green (`.github/workflows/ci.yml`). It runs the Linux and macOS unit tests and builds all three platforms.
4. Create and push the tag from `main`:
   ```bash
   git tag -a v1.2.0 -m "AgentNet 1.2.0"
   git push origin v1.2.0
   ```
5. The `Release` workflow (`.github/workflows/release.yml`) builds:
   - Windows: `AgentNet-Setup-<version>.exe` (`windows/build.ps1`)
   - Linux: `agentnet_<version>_all.deb`, `agentnet-linux-<version>.tar.gz` (`linux/packaging/build.sh`)
   - macOS: `AgentNet-<version>.dmg`, `AgentNet-<version>-macos.zip` (`macos/packaging/build.sh`)
   
   It then creates a **draft** GitHub Release with every file and `SHA256SUMS.txt`.
6. Open the draft, check the assets and checksums, add any missing notes, and publish it. Publishing is a manual step.

## Build locally

| Platform | Command | Output |
|----------|---------|--------|
| Windows | `powershell -File windows\build.ps1` | `windows\build\dist\AgentNet-Setup-<version>.exe` |
| Linux | `bash linux/packaging/build.sh` | `linux/dist/` |
| macOS | `bash macos/packaging/build.sh` | `macos/dist/` |

Build outputs are ignored by Git (see `.gitignore`). Binaries are never committed; they are attached to the release.

## Repository rules

- No personal paths, IP addresses, server names, keys or tokens in code, docs or commits. `proxy.json` and `agentnet.json` use environment variables (Windows) or generic defaults such as `127.0.0.1:10808`.
- Runtime state (pause file, status, logs) belongs on the user's machine: `%ProgramData%\AgentNetGuard` (Windows), `/var/lib/agentnet` (Linux), `/Library/Application Support/AgentNet` (macOS). Never in the repository.
- Legacy scripts live in `windows/legacy/`. Do not add new scripts there.

## Not in this release

- iOS (`ios/`): not started.
- Linux AppImage and tray icon: not started.
