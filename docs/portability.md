# Portability: other people's machines

Today the app is built for one desk: the panels, port positions, root-hub ids and monitor hub ids are all written into `Desk.cs`. This page records what can be detected automatically on another machine, what can't, and the plan for making the app general.

## What a machine tells you, and how reliably

| Information | Source | Reliability |
| --- | --- | --- |
| The USB tree: which device is on which hub port, speed, declared power, self-powered | Hub IOCTLs (Windows), sysfs (Linux), IOKit (macOS) | Exact on every machine. This part needs no per-machine data. |
| Which USB 3 and USB 2 root ports are the same physical socket | `IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES` (companion port), and the ACPI `_PLD` group position | Good. On this PC `_PLD` gives the Dell hub's USB 3 port (chipset 4) and USB 2 port (chipset 9) the same group number, which is correct. |
| Whether a port is user-visible, its connector shape, and which panel it's on (back, front) | ACPI `_PLD` (`DEVPKEY_Device_PhysicalDeviceLocation`) and `_UPC` | Poor. The firmware fills these in, often from vendor templates. On this board the internal audio codec, Bluetooth module and RGB controller are all reported as visible back-panel ports. |
| Exact left-to-right position of a socket on the back panel | — | Not available from any API. |
| Motherboard model | SMBIOS (`Win32_BaseBoard`) | Exact. Good key for looking up a profile. |
| Monitor model | EDID (`WmiMonitorID`) | Exact. Good key for a monitor profile. |
| Which USB hub belongs to which monitor | Hub VID:PID; sometimes a vendor device behind the hub (the MSI Gaming Controller, `1462:…`) | Weak. Monitors mostly use generic hub chips (TI, VIA, Genesys, Realtek), so the same VID:PID appears in many monitors and docks. |
| A monitor's port layout | — | Only from its manual. |
| Port power limits | USB spec by port type; USB-C PD contracts via UCSI on some laptops | Spec defaults are safe. BC1.2 charging ports and desktop USB-C current aren't reported. |
| Video link type | `WmiMonitorConnectionParams` | Exact for the type (HDMI vs DisplayPort). Which GPU output is used isn't reported. |

## Chipset commonality

Chipsets are consistent within a platform, which helps but doesn't solve the layout problem.

- **AMD AM5** boards (B650, X670, X870) share the same CPU USB controllers and the Promontory 21 chipset controller, so the controller-and-port numbering pattern is similar across them.
- **Intel** boards share their PCH's controller within a generation.
- **Board makers** route those ports to physical sockets differently, even within one model's revisions. Two B650 boards can put chipset port 4 on a rear blue socket or on the front-panel header. The routing has to come from a profile or from the user.

## What the checks need, and how general they already are

The rules in `Checks` don't name ports; they work from roles (`host`, `up`, `vout`, …), limits, monitor-hub definitions and port specs. Given those, they apply to any machine:

| Check | Needs |
| --- | --- |
| Power per socket and per hub | Port limits (spec defaults are fine), the USB tree |
| USB 2 bandwidth through chained hubs | Which hubs belong to which monitor |
| Loops, hub depth, missing upstream | Hub identity and upstream ports |
| Cable compatibility | Roles and connector forms of the ports |
| Video capability and native modes | Port specs and monitor native mode (EDID gives the native mode) |
| Wireless-receiver neighbours | Physical adjacency, which only a profile can supply |

## Reading the hardware on each OS

The live reader is split per OS behind one `IHardwareSource` (`Program.CreateSource` picks it; both readers poll once a second and push a diff, same as Windows):

| | Windows | Linux | macOS |
| --- | --- | --- | --- |
| USB tree | Hub IOCTLs | sysfs (`/sys/bus/usb/devices`) | IOKit registry (`IOUSBHostDevice`/`IOUSBHostInterface`/`IOUSBHostController`) |
| Root ports | IOCTLs | `usbN/portM` dirs (`mode`, `typec`) | `kUSBNumberOfPorts` (port names unavailable; empty root ports are synthesized) |
| USB 3/2 companion pairing | `PORT_CONNECTOR_PROPERTIES` | — (two buses, see below) | — |
| Board | `Win32_BaseBoard` (SMBIOS) | `dmi/id` | `IODeviceTree:/` (manufacturer/product) |
| GPU | `Win32_VideoController` | PCI class `0x03` + `assets/gpu-names.json` (embedded VEN:DEV lookup) | IOKit `class-code` + same name table |
| Monitor | WMI EDID | DRM connector EDID + `Edid.Parse` | `AppleDisplay` EDID/connector-type + `Edid.Parse` |
| Bluetooth | connected/paired devices via WMI | adapters only (class `e0/01/01`) | adapters only (`IOBluetoothHostController`) |
| Network | WMI | `NetworkInterface` + wireless dirs | `NetworkInterface` (`awdl`/`llw` filtered out) |

Known gaps (recorded, not fixed): Linux shows a SuperSpeed device twice when it enumerates on both the USB2 and USB3 root (e.g. `2-1` and `3-1`), the TypeC/companion flags on both new platforms report `false`/`0`, and connected/paired Bluetooth devices need privileged APIs on both.

## Status

Steps 2 and the controller part of 3 below are done: the hardware is described by profiles ([profiles/README.md](../profiles/README.md)), matched by SMBIOS board name, GPU name and EDID, and board profiles map USB controllers by PCI id so they work on any machine with the same board. The generic view (step 1) is also done: with no matching profile, the board is drawn as its USB controllers with USB 3/USB 2 halves merged into sockets, the GPU as one output per monitor, and each monitor by its reported input ([hardware-model.md](hardware-model.md#generic-profiles)). Exporting is done too: **Export as profile** on the Hardware tab (or `--export-profile`) turns the board, GPU or a monitor on the map, generic or real, plus what the user has taught it, into a profile file. All three steps of the approach below are now in place; what remains is building up the set of profiles.

## Approach

1. **Generic view first.** With no profile, draw the PC as its controllers and ports in Windows order, grouping USB 3/2 pairs by companion data, with sockets unnamed. Every check except physical adjacency already works on that.
2. **Hardware profiles as data.** Move what `Desk.cs` hard-codes into JSON profiles: a board profile (panel drawing, sockets, controller and port for each socket, limits, specs), a monitor profile (panel drawing, ports, hub VID:PID, native mode, quirks), and GPU and laptop profiles. Profiles are matched by SMBIOS board name, EDID model and VID:PID, and ship in the repo so people can contribute them.
3. **Teaching fills the gaps.** The drag-to-socket mapping that exists now becomes the way to build a profile. Plug a stick into each socket in turn, drag it to the right place, and export the result as a board profile.

The largest piece of work is step 2: turning `Desk.cs` into a profile loader and drawing panels from data. The checks, capabilities and routing need little change, because they already work from roles and specs rather than port names.
