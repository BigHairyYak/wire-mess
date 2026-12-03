# Hardware profiles

A profile describes one piece of hardware: a motherboard, graphics card, case, monitor, computer (laptop, mini-PC), or any other device with ports (a Raspberry Pi, a USB hub, a dock, a KVM switch). It lists the ports the app draws, what each port does, and how to recognise the hardware from what the operating system reports. The app composes the map from one board, one GPU, an optional case and computer, and any number of monitors.

When nothing here matches a machine's board, GPU or a monitor, the app builds a generic profile from what Windows reports instead (see docs/hardware-model.md). A real profile adds what Windows can't tell: socket positions and labels, GPU outputs, monitor hubs.

The built-in set includes the original desk (verified against the manuals) and a catalog of common motherboards, graphics cards, monitors and devices marked `unverified`: their port lists are from spec sheets and their layouts are approximate. Catalog graphics cards use the reference (Founders Edition or AMD/Intel reference) bracket where one exists and a typical layout otherwise; DVI ports aren't drawn. When several profiles match, the one with the longest match string wins, so "RTX 4070 Ti" beats "RTX 4070". Boards in the catalog have no `usbMap` yet, so devices plugged into them start in the "not placed" tray until taught; export the board afterwards to keep the mapping.

The profiles in this folder are built into the app. Profiles in `%APPDATA%\Wire Mess\profiles\` (any subfolder) are loaded on top, and one with the same `id` replaces the built-in one. That's the place to try a new profile without rebuilding.

## Layout of this folder

```
boards/     one file per motherboard
devices/    other hardware added with "Add a device": single-board computers, hubs, docks, USB switches
gpus/       one file per graphics card (or family with the same bracket)
cases/      front I/O panels
monitors/   one file per monitor model
laptops/    one file per laptop model (the `computer` kind; the folder name is kept)
devices.json  friendly names for USB devices, by VID:PID
```

## Common fields

| Field | Required | Meaning |
| --- | --- | --- |
| `id` | yes | Unique, lowercase, e.g. `dell-u4919dw`. Users' layouts refer to it, so don't rename it. |
| `kind` | yes | `board`, `gpu`, `case`, `monitor`, `computer` or `device`. Existing files with `kind: "laptop"` are still loaded and treated as the same kind; new profiles use `computer`. |
| `unverified` | no | `true` when the port list comes from a spec sheet and the layout hasn't been checked against the manual. The app shows "layout not verified" next to it. Remove it once checked. |
| `nodeId` | yes | Short id for the drawn panel. For monitors it is also the prefix of USB position keys (`dell:3`), so keep it stable. |
| `name`, `sub` | yes | Title and subtitle drawn on the panel |
| `size` | yes | `[width, height]` of the panel in canvas units. Rows are 172 (monitors) and 150–300 (bottom row) tall in the built-in profiles. |
| `cuts` | no | Darker cut-outs inside the panel: `[x, y, w, h]`, relative to the panel |
| `ports` | yes | The connectors, see below |
| `match` | no | How to recognise the hardware, see below. Cases and computers have none: the user picks them. |

## Ports

Coordinates are relative to the panel's top-left corner. Each port is one line in the built-in files to keep them easy to scan.

| Field | Meaning |
| --- | --- |
| `id` | Unique across all profiles in use. Layouts refer to it. |
| `label` | Short text drawn next to the port |
| `kind` | Shape: `usbA2` `usbA3` `usbA3r` (red, 10 Gbps) `usbB2` `usbB3` `usbC` `tb` `dp` `hdmi` `rj45` `jackG` `jackP` `jackK` `sma` `btn` `lock` `magsafe` `ac` `chip` |
| `x`, `y` | Centre of the port |
| `dir` | Which way a cable leaves it: `up`, `down`, `left`, `right` |
| `roles` | What the port does: `host` (USB downstream, supplies power), `up` (a hub's USB upstream), `vout`, `vin`, `aout`, `ain`, `pin` (power-only input, e.g. a Raspberry Pi's USB-C; give its need as `spec.powerInW`). Leave empty for ports that take no cable. |
| `limit` | USB power limit in mA |
| `sp` | One-line description shown in the inspector |
| `bus` | `CPU` or `Chipset`, for board ports |
| `info`, `full`, `rot` | Extra note; longer display name; drawing rotation in degrees |
| `spec` | Capability overrides: `dataGbps`, `video`, `videoGbps` (usable rate after line coding), `powerOutW`, `powerInW`, `dsc`. Without it, USB rate and power come from `kind` and `limit`. |

## Matching (`match`)

| Kind | Fields | Compared with |
| --- | --- | --- |
| board | `manufacturer`, `product` | SMBIOS baseboard (`Win32_BaseBoard`), case-insensitive "contains" |
| gpu | `gpuName` | Display adapter names, "contains" |
| monitor | `edidMfg` + `edidCode`, or `name` | EDID manufacturer and product code (exact), or the EDID name ("contains") |

`variants` (optional, on any `match`): extra strings for the field the kind matches on (`product` for boards, `gpuName` for GPUs, `name` for monitors). The profile matches when the primary string or any variant is contained in the detected name. Use it when family members aren't spelled consistently; for chipsets like `B650` the substring match already covers `B650M`/`B650E`.

The Hardware tab shows exactly what the machine reports, so you can copy the values from there.

Some built-in profiles are family templates (e.g. `asrock-b650`, `gigabyte-z890`, `msi-b650`, `nvidia-rtx-40`): they match a whole series with a `unverified` typical port list so unsupported machines still get a decent drawing. A per-model profile always wins over a template, because the longest matched string wins.

## Board-only fields

| Field | Meaning |
| --- | --- |
| `controllers` | Names the USB controllers: `{ "chipset": { "pci": "1022:43F7", "bus": "Chipset" } }`. `pci` is the controller's PCI VEN:DEV; add `#2` for the second of two identical controllers. |
| `usbMap` | Which socket each controller port leads to: `{ "chipset:4": { "s": "g1a" } }`. The key is `controller:port`, or `controller:port.port` behind a transparent hub. `"ok": true` marks it as certain (internal devices); otherwise the socket is shown as a guess until the user confirms it. |
| `transparent` | Hub VID:PIDs whose ports are folded into the parent's numbering (an onboard hub for front-panel USB 2.0) |
| `ignore` | Device VID:PIDs never shown |
| `bluetooth` | The port id of the Bluetooth chip; Bluetooth links start there |
| `texts` | Extra captions: `{ "x", "y", "text" }` |

USB 3 sockets appear as two controller ports (one for USB 3 devices, one for USB 2). Map both to the same socket.

## Devices

A `device` profile is any other hardware with ports. It's drawn in the bottom row after the computer. If it has a `hub` section (hubs, docks, USB switches) it works like a monitor's hub: drag the hub's plug onto its ▲ port once to identify it, and the devices behind it appear on its ▼ ports. A device that is its own computer (a Raspberry Pi) has `host` ports but no hub; Windows can't see what's plugged into it, so those cables are drawn by hand.

## Monitor-only fields (also used by device hubs)

| Field | Meaning |
| --- | --- |
| `native` | Native mode: `{ "w", "h", "hz", "bpp", "dsc" }`. Used to say whether a video cable can carry it. |
| `hub.ups`, `hub.downs` | Port ids of the hub's upstream (to a computer) and downstream (for devices) ports |
| `hub.usb2` | The hub is USB 2.0 only |
| `hub.defaultUp` | The upstream port assumed until the user says otherwise |
| `hub.selection` | What the monitor calls its USB-host setting ("USB selection", "KVM") |
| `hub.ids` | VID:PIDs that identify this monitor's hub |
| `hub.transparent`, `hub.ignore` | As for boards: internal second hubs, internal controllers |
| `hub.usbMap` | Hub port path to downstream port id: `{ "1": "dd1", "4.1": "dd4" }` |
| `hub.tiers` | Ports behind an internal second hub count 2 tiers: `{ "dd4": 2 }` |
| `hub.adjacent`, `hub.adjacentRule` | Physically neighbouring ports, and the sentence shown when a wireless receiver has a neighbour |
| `dirGroups` | The ▲ computer / ▼ devices brackets: `[{ "ports": [...], "up": true }]` |

## Writing a new profile

The quickest start is **Export as profile** on the Hardware tab. It saves whatever is on the map for that slot, generic or real, as a file in `%APPDATA%\Wire Mess\profiles\<kind>s\`, with the `match` filled in from what Windows reports and everything you've taught the map included: sockets you've confirmed (as `usbMap` entries by controller), a monitor hub you've identified (`hub.ids`) and its upstream port (`hub.defaultUp`). The app switches to the new profile straight away. A generic board exports as one row of sockets per USB controller; give the ports real positions, labels and shapes from the manual to finish it.

By hand:

1. Start from the closest existing file and change `id`, `nodeId`, `name` and `match`.
2. Draw the ports from the manual's figure, left to right, relative to the panel.
3. For a board, open the Hardware tab to see the USB controllers' PCI ids, then plug a device into each socket in turn and note which controller port it lands on (shown in the inspector as "PC USB controller port N").
4. Put the file in `%APPDATA%\Wire Mess\profiles\`, restart the app and check the Hardware tab for load errors.
5. When it's right, add it to this folder in a pull request.
