# Hardware model

The hardware on the map comes from **profiles**: JSON files in the repo's `profiles/` folder (built into the app) and in `%APPDATA%\Wire Mess\profiles\` (loaded on top). The file format is documented in [profiles/README.md](../profiles/README.md). This page covers how the app turns profiles into the map at runtime.

## Loading and composing

1. **Catalog** (`Core/Profiles.cs`). At start-up, `Catalog.Load` reads the profiles embedded in `WireMess.Core` (the `profiles/**/*.json` files, added as embedded resources by the project file) and then the user's profiles folder. A user profile with the same `id` replaces the built-in one. Files that fail to parse are listed in `Catalog.Errors` and shown on the Hardware tab; they don't stop the app.
2. **Selection** (`Layout.hw`). The layout records which profile fills each slot: `board`, `gpu`, `case`, `computer` (`laptop` in older files), `monitors` (left to right). `null` means automatic for board, GPU and monitors, and empty for case and computer. `"none"` leaves a slot empty on purpose.
3. **Compose** (`Desk.Compose`). Called at the start of every rebuild. It resolves the selection against the catalog and the latest hardware reading, places the panels, and fills the tables the rest of the app reads (`Desk.Nodes`, `Ports`, `Hubs`, `Specs`, `Native`, `Ident`, `Transparent`, `Ignore`, `DirGroups`, `Adjacent`, `Texts`).

Composing every rebuild keeps everything consistent when the selection changes or a monitor appears. It is cheap: a few dozen ports.

## Matching

| Slot | Automatic when | Compared with |
| --- | --- | --- |
| Board | `hw.board` is null | SMBIOS manufacturer and product |
| GPU | `hw.gpu` is null | Display adapter names |
| Monitors | `hw.monitors` is null | Each real monitor Windows reports (software displays skipped), in the order it reports them, matched by EDID manufacturer + product code or name |
| Case, computer | never | The user picks them on the Hardware tab |

The first profile that matches wins. Profiles are tried in name order. When nothing matches, a generic profile is built instead (next section).

## Generic profiles

`Core/Generic.cs` builds a profile from the hardware reading when no real one matches, so an unknown machine still gets a working map. The Hardware tab can also force it with "Generic (from what Windows reports)" (`hw.board` / `hw.gpu` = `"generic"`).

| Slot | What the generic profile shows |
| --- | --- |
| Board | One row per USB controller, labelled with its name, PCI id and (for AMD) CPU or chipset. Each row has one socket per physical port: the USB 3 and USB 2 halves of a socket are merged using the companion data Windows reports, and the label shows both port numbers (`4+9`). Sockets are blue for USB 3, grey for USB 2, and USB-C when the firmware says so. Mappings are exact (each socket *is* a controller port), so nothing is shown as a guess. The Bluetooth adapter's socket becomes the start of Bluetooth links. |
| GPU | The discrete adapter (integrated and virtual ones skipped), with one output per monitor Windows sees, of the type Windows reports (DisplayPort or HDMI) |
| Monitor | Its EDID name and the one input Windows says it's connected by. No USB hub: a monitor's hub plugged into the PC shows as a hub device with its devices behind it. |

What a generic profile can't know: where sockets are on the back panel and what they're labelled, which ports are internal (the firmware's "user-connectable" flag is usually wrong, so every port is shown), GPU output count and version, and anything about monitor hubs. Video rates are unknown for generic ports, so cable capabilities say so rather than guess. Writing a real profile ([profiles/README.md](../profiles/README.md)) fills all of these in.

## Placement

Monitors go in the top row (y = 30), left to right, 40 units apart. This PC's board, GPU and case go in the bottom row (y = 640), 30 apart, then the computer, added devices, and each other PC's board, GPU and case.

The parts of one PC share a `Node.Group` (the PC's name) and a `GroupIndex` (0 for this PC, 1 and up for the others, in `hw.pcs` order). Panels are titled "Name · Model", the map draws a coloured bar above each PC's panels, and checks name a computer by its group (`Desk.ComputerName`). Only this PC (`Desk.OnThisPc`) is matched to Windows readings: the root-hub mapping, Bluetooth and "Windows sees this monitor" checks never apply to the other PCs, whose node ids carry a `-pc2`, `-pc3`… suffix so one profile can appear twice. The Bluetooth boxes start just right of the board, the "not placed" tray 208 units further right, and the canvas is widened if anything would fall off the right edge. Cable lanes stay in the band between the rows (`Routing.MidLaneTop`).

## USB controllers and logical keys

Windows knows which hub port a device is on, but not which physical socket that is. The app gives each hub port a **logical key** and maps keys to sockets:

| Key | Meaning | Example |
| --- | --- | --- |
| `R|<root hub instance id>|<port>` | A port on one of the PC's root hubs | `R|USB\ROOT_HUB30\7&DACBA&0&0|4` |
| `R|…|<port>.<port>` | Behind a transparent hub | `R|USB\ROOT_HUB30\5&2DE1419A&0&0|1.3` |
| `<monitor nodeId>:<port>` | A port on a monitor's hub | `dell:3` |
| `<monitor nodeId>:<port>.<port>` | Behind the monitor's internal second hub | `dell:4.1` |

A key's socket comes from, in order:

1. `Layout.portMap`, the user's confirmed or moved mappings.
2. The profile's default (`Desk.DefaultMap`). Root-hub keys are translated through the board profile's `controllers`: the reader reports each root hub's PCI controller (VEN:DEV and order), `Compose` fills `Desk.RootController` (root id → `chipset`, `cpu0`, …), and the board's `usbMap` entry `chipset:4` gives the socket. Monitor keys use the monitor's `hub.usbMap`.
3. Otherwise the device waits in the "not placed" tray.

The generic board uses the same scheme with controller keys `c1`, `c2`, … in the order it lists them.

Root hub instance ids differ between machines, but the PCI ids of the controllers don't. That is why profiles name controllers by PCI id, while the user's own layout can keep using instance ids.

## Ports

Profile ports become `Port` objects in canvas coordinates. The roles (`host`, `up`, `vout`, `vin`, `aout`, `ain`) drive every compatibility rule, so a USB-C port on the PC and a USB-C port on a monitor behave in opposite directions even though they're drawn the same. `Port.Hub` is set automatically for a monitor's downstream ports, and `Port.F` (connector form) is derived from the shape.

Code that needs to know what kind of hardware a port is on uses `Desk.KindOf(port.Node)` (`board`, `gpu`, `case`, `monitor`, `computer`; files may still say `laptop`, which `Desk.IsComputerKind` treats as the same kind), never the node id. The only places node ids still matter are monitor keys (`dell:3`) and the legacy layout migration.

## Exporting

`Core/ProfileExport.cs` turns a slot's current profile into a file. It clones the profile, sets `match` from the reading (SMBIOS for boards, adapter name for GPUs, EDID for monitors), and folds in what the layout has taught: for a board, every confirmed `R|root|port` mapping becomes a `controller:port` entry in `usbMap` (with its USB 3/USB 2 companion, except for internal chips); for a monitor, identified hubs go into `hub.ids`, a confirmed upstream port into `hub.defaultUp`, and confirmed `monitor:port` mappings into `hub.usbMap`. The file is written in the same one-port-per-line style as the built-in profiles. A generic profile's suggested id gets `-ports` appended when a hand-made profile already has that id, so an export never silently replaces it. After saving, the catalog is reloaded and the slot is pointed at the new profile.

## Legacy layouts

Layouts saved before profiles existed have no `hw`. They all came from the original desk, so `Model.Fill` gives them that desk's selection: Fractal Terra, the MacBook model from the old `mac` field, and the MSI then the Dell. They are also marked `seeded` so first-run video guesses aren't added.
