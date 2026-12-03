# Checks

`Core/Checks.cs` holds three related things: the warnings shown on the Checks tab, the rules for which connectors can be joined by a cable, and the dry run that runs before any change is saved. They share one principle: a rule is written once and applies both to the current wiring and to any change the user is about to make.

## Warnings (`Checks.Warnings`)

Warnings are recalculated every time the world is rebuilt. Bad and Warn levels count towards the number on the Checks tab; Info is shown but not counted. Each warning has a category, and the Checks tab shows one card per category. Each warning can also carry a `Focus`: the port ids it is about, or `n:` + a node id for a whole panel (a hub, a monitor, the computer). The Checks tab uses it to show the problem on the map; give one whenever the warning is about something drawn. Messages are kept to one short line: name the thing, say what's wrong, and at most one clause on what to do.

- **Data:** USB links, bandwidth and interference: whether devices can talk to their computer at full speed.
- **Power:** draw against each port's and hub's limits, power inputs, and charging.
- **Compatibility:** whether things are connected in a way that works: one plug per socket, hub loops and depth, missing upstream cables, video paths, unconfirmed sockets.

| Level | Category | Rule |
| --- | --- | --- |
| Bad | Compatibility | A socket has more than one plug in it (Bluetooth links sharing the adapter's socket don't count) |
| Bad | Power | The declared draw on a socket is over its `Limit` |
| Warn | Power | The declared draw is above 80% of `Limit` |
| Warn | Power | A power-only input (role `pin`, e.g. a Raspberry Pi's USB-C) is fed by a port that supplies less than it needs |
| Info | Power | The computer is on more than one monitor's USB-C |
| Warn | Data | A wireless receiver is in a hub port whose neighbour is occupied (from `hub.adjacent`; the sentence comes from `hub.adjacentRule`) |
| Info | Data | A hub is cabled to more than one computer, so its KVM / USB selection setting decides which one gets it |
| Warn | Data | A USB 3 hub sits behind a USB 2.0 hub, which caps it at USB 2 speed |
| Warn | Data | Two hubs are chained and share one 480 Mbps USB 2 link |
| Warn / Bad | Data | USB 2 traffic through a chain is above 384 / 480 Mbps |
| Bad | Compatibility | A hub is plugged into itself, or two hubs feed each other |
| Bad | Compatibility | Devices are plugged into a hub's ▼ ports but no ▲ port is cabled to a computer |
| Bad | Compatibility | A device is more than 5 hubs deep (the USB limit) |
| Info | Compatibility | A monitor is fed by the motherboard's integrated graphics |
| Warn | Compatibility | (live) A cable from the PC to a monitor is drawn but Windows doesn't see that monitor |
| Warn | Compatibility | (live) The drawn cable type doesn't match the connection Windows reports |
| Info | Compatibility | How many cable ends are still guesses |

**Draw** per socket comes from `Dev.Draw`: a device's own declared mA; zero for a self-powered hub; the hub plus everything behind it for a bus-powered hub. **Bandwidth** comes from `Dev.Bw`: the `Desk.Known` value if there is one, otherwise `World.EstimateBw` — 200 Mbps for a high-speed camera, 280 for storage, 40 for other high-speed devices, 3 for full-speed audio, 1 for everything else. SuperSpeed devices don't use the USB 2 link and count as zero.

## Cable compatibility (`Checks.Pair`)

`Pair` answers "could a real cable join these two ports, and what kind of cable is it?". It returns blockers (physically impossible), warnings, notes and the cable's name. When there are blockers the confirmation dialog only offers Close.

| Pair | Result |
| --- | --- |
| The same socket, a non-connectable port, or a chip | Blocked |
| A device's plug on a monitor's ▲ port | Blocked, with an explanation of upstream and a list of the ▼ ports. If the device is a hub, this instead identifies it as that monitor's hub. |
| A device's plug on any other port that isn't a USB host | Blocked |
| 3.5 mm to anything else | Blocked. Output to output is allowed with a warning. |
| USB-C to USB-C | Needs one computer-side port and one monitor ▲ port. A video-capable computer to a monitor's USB-C becomes "USB-C · video, USB, 90 W". |
| Video to video | Needs one output and one input. DP to HDMI warns that it needs an adapter; the board's own outputs note that they use integrated graphics. |
| USB-A to USB-A | Blocked: not a standard cable, and two hosts can short their 5 V supplies |
| USB-B to USB-B | Blocked, with the suggestion to chain monitors with a USB-A to USB-B cable instead |
| Upstream to upstream, host to host | Blocked |
| A monitor's ▼ port to its own ▲ port | Blocked: a loop |
| A power input (`pin`) to a USB host port | Allowed as "USB-C power" / "USB-A to C power"; warns when the port supplies less than the input needs (`spec.powerInW`) |
| A power input to anything else | Blocked |
| Anything else | Blocked |

## Proposed changes (`Checks.Evaluate`)

Every drag on the map becomes a `Proposal`, which `Evaluate` turns into a list of problems plus a function that applies the change to a layout.

| Mode | Comes from | What applying it does |
| --- | --- | --- |
| `new` | Dragging from an empty socket to another | Adds a cable; replaces any hand-added cable already at either end |
| `move` | Dragging one end of a hand-added cable or a monitor-hub cable | Moves that end. For a hub cable it updates `hubUp` or the hub's keys in `portMap`. |
| `dev` | Dragging a device box, or the socket end of a device's cable | Maps the device's key to the new socket (live devices) or sets `sock` (hand-added devices); swaps with whatever was mapped there |
| `hub` | Dragging a tray item that stands for a monitor hub | Maps all of that hub's root keys to the socket |

After the pair rules, `Evaluate` checks what's already in the target socket: a hand-added cable gets replaced (warning), but a device Windows can see blocks the change ("drag that one first"), because the map can't contradict what is physically plugged in. A live device dropped on a socket wired to the other USB controller (CPU vs chipset) gets a warning, since that can't be where it really is.

Finally, if nothing blocks the change, it is applied to a cloned layout, a new world is built and `Warnings` runs on it. Any warning that isn't already present is reported in the dialog at its level.
