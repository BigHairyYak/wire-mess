# Build and run

## Requirements

You need Windows 10 or 11 (x64) and the .NET 10 SDK (`dotnet --list-sdks` should list a 10.x SDK). Nothing else is needed to build or run the app. Python 3 with Pillow is only needed to redraw the icon or to build the legacy web version.

## Everyday commands

| Task | Command |
| --- | --- |
| Debug build | `dotnet build app` |
| Run from source | `dotnet run --project app/src/WireMess` |
| Publish the single exe | `.\build.ps1` (output: `dist\Wire Mess.exe`) |
| Publish, then start it | `.\build.ps1 -Run` |
| Publish as a release build | `.\build.ps1 -Version v0.1.0` (stamps the version the updater compares against; the workflow does this from the release tag) |
| Publish a prerelease build | `.\build.ps1 -Version v0.2.0 -Prerelease beta.1` (stamps `0.2.0-beta.1`; local testing only — the updater tracks stable releases only) |
| Redraw the icon | `python tools/make_icon.py assets/wire-mess.ico` |
| Build the legacy web version | `legacy\web\build.ps1` |

`build.ps1` runs `dotnet publish` for `win-x64` as a self-contained single file with native libraries embedded and compression on, then removes the native `.pdb` files that Avalonia's Skia packages drop beside it. The result is about 48 MB.

If `dist\Wire Mess.exe` is running, Windows won't let the build overwrite it. It will let the file be renamed, though, so the script renames the running copy to `Wire Mess.old-<timestamp>.exe` and writes the new one in its place. Old copies are deleted on the next build once they're no longer running. A taskbar pin on `dist\Wire Mess.exe` keeps pointing at the newest build.

Trimming is off. Avalonia, System.Management and the reflection-based JSON used for the layout file all need code the trimmer would remove.

## Developer flags

`Wire Mess.exe` is a GUI-subsystem program, so nothing prints to a console. Each flag writes to a file instead; start it with `Start-Process -Wait` when scripting.

| Flag | What it does |
| --- | --- |
| `--dump FILE` | Takes one hardware reading and writes it to `FILE` as JSON (`HwState`, see [hardware-reader.md](hardware-reader.md)). No window opens. |
| `--selftest FILE` | Reads the hardware and the saved layout, then writes a report: the profiles chosen and how each USB controller was resolved, placed devices, current warnings, a mapping swap on profile defaults, and the result of a fixed set of proposed changes (USB-B to USB-B, a device on an upstream port, DP to HDMI, and so on). Use it after changing the checks. |
| `--export-profile SLOT FILE` | Exports `board`, `gpu` or a monitor (by node id, e.g. `dell`) as a profile to `FILE`, the same as the Hardware tab's export, and writes what went into it to `FILE.txt`. |
| `--shot FILE [WxH] [TAB]` | Opens the window (optionally at a size such as `1100x800`, and on a tab: 0 Map, 1 Checks, 2 Power, 3 Cables, 4 Hardware), waits for the first reading, saves a PNG of the window and exits. Use it to check layout at different sizes. |

Add `--generic` to any of these (or to a normal start) to see what a machine without profiles gets: the built-in board, GPU and monitor profiles are hidden, the layout starts blank, and nothing is saved.

Add `--noupdate` to a normal start to skip the GitHub release check (only a packaged, versioned build ever checks anyway — see [updates.md](updates.md)).

Set the environment variable `WIREMESS_DATA` to a folder to use it instead of `%APPDATA%\Wire Mess` (layout and user profiles). Combined with `--generic`, that tests a fresh install end to end: export profiles into the test folder, then run again and check they're picked up.

## Files the app writes

| Path | Content |
| --- | --- |
| `%APPDATA%\Wire Mess\layout.json` | The user's cable layout and profile selection ([layout-file.md](layout-file.md)). |
| `%APPDATA%\Wire Mess\profiles\` | The user's own profiles, loaded on top of the built-in ones |
| `%APPDATA%\Wire Mess\update.json` | Update bookkeeping: last check, dismissed release, auto-check off ([updates.md](updates.md)). |
| `%APPDATA%\Wire Mess\update\` | The downloaded new `Wire Mess.exe`, waiting to be swapped in |

## Packages

| Package | Why |
| --- | --- |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent | The UI toolkit. Renders with Skia, no browser. |
| Avalonia.Fonts.Inter | Bundles the Inter font so text looks the same everywhere. |
| System.Management | WMI queries for monitors and the device-change event that triggers a rescan. |
