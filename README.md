# Wire Mess

A live map of what's plugged into what on a desk: the PC's back panel, GPU, case front, two monitors' port panels and a MacBook, with the cables between them. Native app (C# / Avalonia) for Windows, macOS (Apple Silicon and Intel) and Linux, one self-contained file per platform, no browser engine.

- **Live USB tree:** which device sits on which hub port, its speed and declared power draw. Updates within about a second of a plug or unplug.
- **Checks:** per-port power against USB limits, monitor-hub totals, shared USB 2 links, wireless-receiver neighbours, loops, hub depth, video cable mismatches.
- **Direction markings:** ▲ upstream ports (cable to a computer) and ▼ downstream ports (plug devices in); arrows on cables point from the computer toward the device.
- **Drag to re-cable:** move a cable end, place a device on the socket it's really in, or start a new cable from an empty socket. Every change shows its warnings before it's saved; Undo is there.

Hardware is described by **profiles** in [`profiles/`](profiles/README.md): one data file per motherboard, graphics card, case, monitor and computer (laptop, mini-PC), matched automatically to what the PC reports where possible. The built-in set covers the original desk: Gigabyte B650I AORUS ULTRA, RTX 5070 Ti, Fractal Terra, Dell U4919DW, MSI MPG 491CQP, MacBook Pro and Air. Adding hardware means adding a profile, not changing code.

Planned work is in [TODO.md](TODO.md): daisy-chain planning, and power, bandwidth and hub optimisation.

## Use

Grab the build for your machine from the [latest release](releases/latest): `Wire Mess.exe` (Windows x64), `WireMess-macos-arm64.zip` / `WireMess-macos-x64.zip` (drop `Wire Mess.app` into Applications), or `WireMess-linux-x64.tar.gz` (unpack, it keeps the executable bit). Right-click → **Pin to taskbar** (Windows) or **Options → Dock** (macOS). The layout is saved per user: `%APPDATA%\Wire Mess\layout.json` on Windows, `~/Library/Application Support/Wire Mess` on macOS, `~/.config/Wire Mess` on Linux.

Each device pill carries a small type icon; if the automatic guess is wrong, change it in the inspector ([docs/icons.md](docs/icons.md)). Release builds check GitHub for a newer version now and then and offer an **Update** button in the top bar; the Hardware tab controls this ([docs/updates.md](updates.md)).

### Sharing

The build for your platform runs on any 64-bit Windows 10/11, Apple Silicon or Intel macOS 12+, or x64 Linux machine with nothing installed. Copy it over and run it. Each person's layout lives in their own data folder, so nothing about your desk travels with the binary. On their machine, hardware with a profile is drawn from it, and anything else gets the generic view built from what the OS reports. Windows SmartScreen may warn ("Windows protected your PC": **More info → Run anyway**), and some antivirus tools may be wary of an unsigned, newly built exe; on macOS, releases made without the Developer ID secrets are ad-hoc signed, so the first open needs right-click → **Open** (or `xattr -d com.apple.quarantine`) ([docs/build.md](docs/build.md)).

## Build

```powershell
.\build.ps1                          # Windows x64 → dist\Wire Mess.exe
.\build.ps1 -Rid osx-arm64           # macOS Apple Silicon → dist\osx-arm64\WireMess-macos-arm64.zip
.\build.ps1 -Rid linux-x64           # Linux x64 → dist\linux-x64\WireMess-linux-x64.tar.gz
```

Needs the .NET 10 SDK. See [docs/build.md](docs/build.md) for flags (`--dump`, `--selftest`, `--shot`) and [docs/](docs/README.md) for how it works.

## Branches

`master` is the release branch: builds that get shared are made from it, and it's the branch to fork from. Day-to-day work happens on other branches and is merged into `master` when it's ready to ship.

`legacy/web/` holds the previous Python + HTML version (Edge app window), kept for reference.

## License

MIT: see [LICENSE](LICENSE). You're free to use, change and share Wire Mess, including in your own projects, as long as the copyright notice comes along.
