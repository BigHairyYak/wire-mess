# Wire Mess developer docs

Wire Mess is a desktop app that draws the physical wiring of a desk — the PC's back panel, the GPU, the case front, the monitors and a computer (laptop, mini-PC) — and keeps it in sync with what Windows reports as devices are plugged in and unplugged. The hardware comes from profiles (one data file per board, GPU, case, monitor or computer), matched automatically to what the PC reports where possible. On top of the drawing it runs a set of checks (power, bandwidth, cable compatibility, loops) and explains what each cable can carry.

The app is a single self-contained executable built with .NET 10 and Avalonia. There is no browser engine, no Python and no PowerShell at runtime.

## Where to start

| If you want to… | Read |
| --- | --- |
| Build it, run it, or use the developer flags | [build.md](build.md) |
| Understand how the pieces fit together | [architecture.md](architecture.md) |
| Add or edit hardware (a board, monitor, GPU, case, computer) | [profiles/README.md](../profiles/README.md) |
| Understand how profiles become the map, and USB position keys | [hardware-model.md](hardware-model.md) |
| Know exactly what is read from Windows and how | [hardware-reader.md](hardware-reader.md) |
| Edit or migrate the saved layout | [layout-file.md](layout-file.md) |
| Add or change a warning or a cable rule | [checks.md](checks.md) |
| Change what the app says a cable can carry | [cables.md](cables.md) |
| Work on the window, the map drawing or interactions | [ui.md](ui.md) |
| Make it work on other people's machines | [portability.md](portability.md) |
| See what's planned | [TODO.md](../TODO.md) |

## Repo layout

```
app/                    .NET solution
  src/WireMess.Core/    platform-independent: hardware model, world, checks, capabilities, routing
  src/WireMess/         Avalonia desktop app and the Windows hardware reader
assets/wire-mess.ico    app icon (drawn by tools/make_icon.py)
profiles/               hardware profiles (built into the app), format in profiles/README.md
build.ps1               publishes dist\Wire Mess.exe
docs/                   these docs
legacy/web/             the previous Python + HTML version (Edge app window), kept for reference
tools/make_icon.py      draws the icon (Python + Pillow)
```
