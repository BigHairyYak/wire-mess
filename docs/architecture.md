# Architecture

The code is split so that everything about the desk and its rules lives in a library with no UI and no operating-system calls (`WireMess.Core`), and everything that touches Windows or draws pixels lives in the app (`WireMess`). This keeps the checks testable and makes a second platform a matter of writing a new hardware reader, not touching the rules.

## Projects

| Project | Target | Depends on | Contains |
| --- | --- | --- | --- |
| `WireMess.Core` | `net10.0` | nothing | Data types, profile loading, the composed desk, the world model, checks, cable capabilities, routing. Embeds the repo's `profiles/` folder. |
| `WireMess` | `net10.0` WinExe | Core, Avalonia, System.Management | Entry point, window, map control, dialogs, layout file, Windows hardware reader |

## How data moves

Three inputs are combined into what you see: the profile catalog (fixed while the app runs), the hardware reading from the OS (`HwState`) and the user's layout (`Layout`, which includes the profile selection). The UI never edits any of them directly.

```
WindowsHardwareSource ──HwState──▶ Model.Data ─┐
LayoutStore.Load() ─────Layout───▶ Model.Lay ──┼─▶ Model.Rebuild() ─▶ World + Scene ─▶ MapView.Render, MainWindow panels
                                               │
MapView drag ─▶ Proposal ─▶ Checks.Evaluate ─▶ Dialogs.ConfirmChange ─▶ MainWindow.Commit ─▶ new Layout ─▶ LayoutStore.Save
```

- **`Desk.Compose`** runs first on every rebuild: it picks the profiles for each slot (from the layout's selection, or by matching the reading) and lays out the panels. See [hardware-model.md](hardware-model.md).
- **`World`** is rebuilt from scratch whenever either input changes. It turns USB connections into placed devices, monitor-hub cables and manual cables (`Link`s), and indexes which links sit in each socket. It is small (tens of items), so rebuilding is cheaper than keeping it in sync.
- **`Scene`** is built from the world and holds the positions of things that move: device boxes under their sockets, tray items and Bluetooth boxes. These are exposed as dynamic `Port`s so the routing and drag code can treat them like real sockets.
- **Changes** never mutate the layout in place. `Commit` clones it, applies the change, pushes the old copy on the undo stack and saves.
- **Proposed changes** are evaluated by applying them to a clone, building a second world, running the warnings on it, and reporting only the warnings that are new. That is how the confirmation dialog can say "this would overload 7-4" before anything is saved.

## Components

| File | Main types | Responsibility |
| --- | --- | --- |
| `Core/Types.cs` | `HwState`, `UsbConn`, `MonitorInfo`, `BtInfo`, `NetInfo`, `IHardwareSource` | What a hardware reader produces |
| | `Layout`, `MapEntry`, `Cable`, `ManualDev` | The persisted layout |
| `Core/Profiles.cs` | `Profile`, `Catalog` | Profile file format and loading (built-in + user folder) |
| `Core/Desk.cs` | `Desk`, `Node`, `Port`, `HubDef`, `DirGroup`, `HwSelection` | The hardware currently on the map, composed from the selected profiles; profile matching; default mappings |
| `Core/World.cs` | `World`, `Dev`, `Link` | Placing devices and links from a reading plus a layout |
| `Core/Model.cs` | `Model`, `Scene` | Current state, display names (`Pn`), port lookup (`GetP`) |
| `Core/Checks.cs` | `Checks` | Warnings, cable compatibility, proposed-change evaluation |
| `Core/Capabilities.cs` | `Capabilities`, `PortSpec`, `Cap` | What each cable carries (data, video, audio, power, network) |
| `Core/Routing.cs` | `Routing` | Cable kind and printed label, routing, arrows, label placement |
| `WireMess/Program.cs` | `Program` | Entry point and developer flags |
| `WireMess/MainWindow.cs` | `MainWindow` | Top bar, tabs (Map, Checks, Power, Cables, Hardware), inspector, commit/undo/toasts |
| `WireMess/Ui/MapView.cs` | `MapView` | Drawing the map, zoom, hit testing, drag and drop |
| `WireMess/Ui/Dialogs.cs` | `Dialogs` | Modal dialogs and the change confirmation |
| `WireMess/Ui/Pal.cs` | `Pal` | Colours and fonts |
| `WireMess/LayoutStore.cs` | `LayoutStore` | Reading and writing `layout.json` |
| `WireMess/Platform/Windows/WindowsHardwareSource.cs` | `WindowsHardwareSource` | Reading USB, monitors, Bluetooth and network on Windows |

## Threading

The hardware reader runs on timer and WMI event threads, and serialises its own scans with a lock. Everything else runs on the UI thread: `MainWindow` posts each new `HwState` to the UI thread with `Dispatcher.UIThread.Post` before touching the model.

## Adding another platform

1. Implement `IHardwareSource` under `WireMess/Platform/<OS>/`. It must produce `HwState` with the same meaning as the Windows reader: in particular, a hub's own id must appear as the `Hub` of the devices plugged into it, and root hubs' ids must be recognisable (the Windows reader's start with `USB\ROOT_HUB`).
2. Create it in `MainWindow` behind `OperatingSystem.Is<OS>()`.
3. Report `HwState.Roots` (each root hub with its controller's PCI VEN:DEV), `Board` and `Gpus`, so profile matching and controller mapping work. Board profiles name controllers by PCI id, which is the same on every OS.
