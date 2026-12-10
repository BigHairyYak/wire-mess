# App updates

Wire Mess updates itself from this repository's GitHub Releases on Windows, macOS and Linux. Each build downloads the release asset that matches its OS and CPU architecture and swaps it in for the running binary: on Windows the single exe, on macOS the `Wire Mess.app` zip (whole bundle replaced), on Linux the single-binary tar.gz.

## Where the version comes from

The assembly version is injected at build time. `build.ps1 -Version <tag>` passes `-p:InformationalVersion=<tag>`, and the release workflow takes the version from the `vMAJOR.MINOR.PATCH` tag that triggered it and passes it in. A dev build (`dotnet build`, plain `.\build.ps1`) keeps the default `0.0.0`. `build.ps1 -Version v0.2.0 -Prerelease beta.1` stamps a pre-release (`0.2.0-beta.1`) for local testing; the updater only tracks stable releases, so prerelease builds still offer the latest stable update.

## How release versions get chosen

Tags can be made by hand, but merging a PR into `master` normally tags itself: `auto-version.yml` classifies the commits since the last tag — `BREAKING CHANGE:` or `type!:` bumps MAJOR, `feat:` bumps MINOR, everything else (including `fix:`) bumps PATCH — and pushes the resulting `vX.Y.Z` tag, which triggers the release. To force an exact version, push your own tag before the auto-increment runs. Full logic and the required `AUTO_VERSION_TOKEN` secret: [ci-cd.md](ci-cd.md).

`Updater.Version` reads the assembly's `InformationalVersion` (anything after a `+` is stripped).

## The check

- Endpoint: `GET https://api.github.com/repos/BigHairyYak/wire-mess/releases/latest` (no auth; requests carry a `wire-mess` user agent). Unauthenticated GitHub allows 60 requests/hour per IP, so the app only checks on startup and then every 12 hours.
- The update is considered available when the release tag parses as a version and is newer than the running one. A `0.0.0` dev build always treats itself as behind — it can't know where it sits relative to releases — so a packaged dev build will keep offering the latest release.
- The asset must match this machine (`UpdateRules.AssetFor`): `Wire Mess.exe` (Windows), `WireMess-macos-arm64.zip` / `WireMess-macos-x64.zip`, `WireMess-linux-x64.tar.gz`. Releases without a matching asset are ignored.
- Results and settings are kept in `update.json` in the app data folder (Windows `%APPDATA%\Wire Mess`, macOS `~/Library/Application Support/Wire Mess`, Linux `~/.config/Wire Mess`; `WIREMESS_DATA` overrides): `lastCheck`, `dismissed` (the tag the user said "Later" to), `disabled`.

## The UI

- When a check finds a newer release the user hasn't dismissed, a button appears in the top bar ("Update to vX…") and a toast mentions it once.
- Clicking it opens a dialog: current version → new version, the release notes, a progress bar, and Later / Download-and-update buttons. "Later" stores the tag as dismissed; a newer tag shows up again.
- The Hardware tab has an **Updates** section: current version, last check, a "Check now" button and an automatic-check on/off box.

## Installing

The asset downloads to `update\` in the data folder and is sanity-checked by format: ≥ 1 MB, and a PE `MZ` header (exe), a `PK` zip containing `Wire Mess.app/Contents/MacOS/Wire Mess`, or a gzip tar holding the `Wire Mess` binary. Then `Updater.InstallAndRestart` swaps and relaunches per OS:

- **Windows:** won't let a running exe be overwritten, but will let it be renamed — the same trick `build.ps1` uses. `Wire Mess.exe` becomes `Wire Mess.old-<timestamp>.exe`, the download moves into its place, the old copy is deleted, the new exe starts and this one exits. If the second move fails, the first is undone.
- **Linux:** same rename-move, then `File.SetUnixFileMode` restores `rwxr-xr-x` on the new binary (the download lost the bit), delete old, relaunch.
- **macOS:** the whole `Wire Mess.app` is the unit. The running bundle is renamed to `Wire Mess.old-<timestamp>.app`, the zip is unpacked and copied back to the original path, the inner binary is chmod'ed, the new bundle starts, and this one exits. The old bundle can't be deleted while it's the running app's, so it stays until the next launch, when `CleanOld` removes every `Wire Mess.old-*` left behind.

If the download or swap fails, the update dialog keeps itself open, says why, and points at the release page (`…/releases/tag/<tag>`) for a manual download.

## When updates are off

Updates only make sense for the packaged single file, so the whole feature is inactive when:

- the running file isn't the installed binary (`Wire Mess.exe` / `Wire Mess`) or sits under a `bin\Release`/`bin\Debug` dir (a `dotnet run` apphost carries the same name, so the directory decides),
- there is no asset for this OS/architecture in `UpdateRules.AssetFor`,
- `--generic` (the demo mode that saves nothing),
- `--noupdate` was passed on the command line,
- the box on the Hardware tab unchecked automatic checks (manual "Check now" still works),
- or GitHub can't be reached (the check fails silently; the dialog says so when asked).

## Changing any of this

The release workflow publishes all four assets; the names in `UpdateRules.AssetFor` are the contract between it and `Updater.Check` — change one, change the other (and `docs/updates.md` stays the place where both are written down). Matching goes through `UpdateRules.AssetMatches`, which compares dot- and space-normalized names because GitHub rewrites spaces in uploaded asset names to dots (`Wire Mess.exe` → `Wire.Mess.exe`). If the repo moves, update `Updater.Repo`. The pure rules (asset table, version ordering, build-output detection) live in `WireMess.Core/UpdateRules.cs` and are covered by `app/tests/WireMess.Core.Tests`.
