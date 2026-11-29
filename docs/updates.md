# App updates

Wire Mess updates itself from this repository's GitHub Releases. The app is a single self-contained exe, so "installing an update" is "download the new exe and swap it for the one that's running".

## Where the version comes from

The assembly version is injected at build time. `build.ps1 -Version <tag>` passes `-p:InformationalVersion=<tag>`, and the release workflow takes the version from the `vMAJOR.MINOR.PATCH` tag that triggered it and passes it in. A dev build (`dotnet build`, plain `.\build.ps1`) keeps the default `0.0.0`. `build.ps1 -Version v0.2.0 -Prerelease beta.1` stamps a pre-release (`0.2.0-beta.1`) for local testing; the updater only tracks stable releases, so prerelease builds still offer the latest stable update.

## How release versions get chosen

Tags can be made by hand, but merging a PR into `master` normally tags itself: `auto-version.yml` classifies the commits since the last tag — `BREAKING CHANGE:` or `type!:` bumps MAJOR, `feat:` bumps MINOR, everything else (including `fix:`) bumps PATCH — and pushes the resulting `vX.Y.Z` tag, which triggers the release. To force an exact version, push your own tag before the auto-increment runs. Full logic and the required `AUTO_VERSION_TOKEN` secret: [ci-cd.md](ci-cd.md).

`Updater.Version` reads the assembly's `InformationalVersion` (anything after a `+` is stripped).

## The check

- Endpoint: `GET https://api.github.com/repos/BigHairyYak/wire-mess/releases/latest` (no auth; requests carry a `wire-mess` user agent). Unauthenticated GitHub allows 60 requests/hour per IP, so the app only checks on startup and then every 12 hours.
- The update is considered available when the release tag parses as a version and is newer than the running one. A `0.0.0` dev build always treats itself as behind — it can't know where it sits relative to releases — so a packaged dev build will keep offering the latest release.
- Results and settings are kept in `%APPDATA%\Wire Mess\update.json`: `lastCheck`, `dismissed` (the tag the user said "Later" to), `disabled`.

## The UI

- When a check finds a newer release the user hasn't dismissed, a button appears in the top bar ("Update to vX…") and a toast mentions it once.
- Clicking it opens a dialog: current version → new version, the release notes, a progress bar, and Later / Download-and-update buttons. "Later" stores the tag as dismissed; a newer tag shows up again.
- The Hardware tab has an **Updates** section: current version, last check, a "Check now" button and an automatic-check on/off box.

## Installing

1. The new exe downloads to `%APPDATA%\Wire Mess\update\Wire Mess.exe` and is sanity-checked (≥ 1 MB, starts with `MZ`).
2. Windows won't let a running exe be overwritten, but it will let it be renamed — the same trick `build.ps1` uses. `Wire Mess.exe` becomes `Wire Mess.old-<timestamp>.exe`, the download is moved into its place, the new exe is started and this one exits. If the second move fails, the first is undone.

## When updates are off

Updates only make sense for the packaged single file, so the whole feature is inactive when:

- the running exe isn't named `Wire Mess.exe` (a `dotnet run` build),
- `--generic` (the demo mode that saves nothing),
- `--noupdate` was passed on the command line,
- the box on the Hardware tab unchecked automatic checks (manual "Check now" still works),
- or GitHub can't be reached (the check fails silently; the dialog says so when asked).

## Changing any of this

The release workflow already publishes the exe as a release asset; nothing about the release format changes. If the repo moves, update `Updater.Repo`. If the asset stops being a single exe, `Updater.CheckAsync`'s asset pick and `Install` need to match whatever ships instead.
