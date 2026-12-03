# UI

The window is built in code (no XAML) in `MainWindow.cs`. The map is a single custom-drawn control, `Ui/MapView.cs`; everything else is standard Avalonia controls.

## Window layout

| Area | Content |
| --- | --- |
| Top bar | Live status, Add a device, Add a peripheral, Undo |
| **Map** tab | Inspector (what's selected, or recent plug/unplug events), zoom bar, the map, legend |
| **Checks** tab | A headline count ("All clear", "2 to check"), then three cards side by side, Data, Power and Compatibility ([checks.md](checks.md)), each with an OK or count badge and one short line per finding. The notes on what the map can't see sit in a collapsed section below. |
| **Power** tab | A card per monitor or device hub (self- or bus-powered, as the hub itself reports to Windows), a card per PC listing its occupied USB ports (plus internal controllers on this PC), and the computer, with a meter per socket |
| **Cables** tab | Every link with what it carries ([cables.md](cables.md)); hand-added cables can be removed here |
| **Hardware** tab | This PC's name, profile per slot, added devices and other PCs (each with Remove), export as profile, what Windows reports, the user's profiles folder |
| **BIOS** tab | Read-only: the matched board and what the firmware setup should enable — per-controller USB 3 and Type-C counts, and reminders about Thunderbolt, ReBAR/Above 4G, iGPU multi-monitor and XMP ([enhancements.md](enhancements.md)) |

**Add a device** puts hardware with its own ports on the map from a profile: an extra device (single-board computer, hub, dock, USB switch; several copies allowed), another monitor, another PC, or a different computer (laptop, mini-PC). A PC is added by name from its motherboard profile, with an optional graphics card and case front; it sits next to this PC and never replaces it. To change this PC's own board or case, use the Hardware tab.

**USB hub** in Add a device describes a hub that has no profile: a name, how many USB-C, USB-A 3 and USB-A 2 downstream ports, the upstream connector (built-in cable with a USB-A or USB-C plug, or a USB-C or USB-B socket) and whether it has its own power. `HubBuilder` turns that into a device profile with a `hub` section, saved in the user's profiles folder so it stays in the catalog. The optional "Windows sees it as" list links a hub Windows reports to it straight away: every VID:PID merged into that hub (a USB 3 hub shows up as a USB 2 and a USB 3 half) goes into `hubIdent`, so devices on it appear on its ports. Windows can't say which socket is which hub port, so those start as guesses in port order. Dragging a live hub onto any hub device's ▲ port links it the same way. **Add a peripheral** adds a single-plug thing Windows can't see (headphones, a mouse on the laptop) to the "not placed" tray.

The Checks tab header shows the number of Bad and Warn items as a small badge (red if any is Bad). Each check that has a location (its `Focus`, see [checks.md](checks.md)) is a link: clicking it switches to the Map tab, selects the first thing it names, scrolls it into view and outlines every socket or panel it names until the next click on the map.

**Minimising a panel.** The "–" button in a panel's top-right corner (or Minimise in the inspector) collapses it to a dashed bar with its name, on the side its cables come from. Its ports, brackets and guess rings aren't drawn, devices and Bluetooth pills attached to it are hidden, and every cable to it disappears except two short dashed stubs, one where it leaves each end (a visible panel's edge, or the minimised bar), each ending in a small open circle. Clicking the bar or any stub restores the panel. Minimised node ids are saved in the layout (`hidden`) but aren't an undoable change.

**Panel labels.** Power inlets (`ac` ports) are labelled "Power" on the map whatever the profile calls them. Parts of one PC aren't prefixed with its name; the name is drawn at the top left of the coloured bar that groups them, in the same colour. A "Support Wire Mess · yakcave.io" link sits in the window's bottom-right corner and opens https://yakcave.io in the default browser. The legend's first row lists cable colours and the dotted ring of a guessed socket; the second row explains ▲, ▼ and the arrows.

**Deleting.** With something selected on the Map tab, the Delete (or Backspace) key or the inspector's red Delete button removes it, through MainWindow.Deleter, as an ordinary change that Undo reverses. Cables you drew, devices added with Add a peripheral (with their cable), devices and monitors added with Add a device, other PCs (all their parts at once), the computer and the case front can be deleted. Anything Windows sees (a USB device, a monitor hub's cable, a Bluetooth pairing) and this PC's own board and graphics card can't. The inspector says why, and the Delete key shows the same note as a toast. The key is ignored while a text box has focus.

| Action | Effect |
| --- | --- |
| Any change (commit) | Clone the layout, apply, push the old one on the undo stack, save, rebuild, show a toast with Undo |
| Undo | Restore the previous layout. The history lasts for the session and isn't saved. |
| New hardware reading | Rebuild. Devices that appeared or disappeared are logged (inspector and a toast), and new device boxes get a green outline for 20 seconds. |

## The map

`MapView` draws the fixed 1500 × 1000 canvas at its `Zoom` (50% to 200%) inside a scroll viewer, so it never shrinks or stretches with the window. With **Fit** on (the default), the zoom follows the window size to fit the whole map, but never below 85% or above 135%, which keeps text legible on small windows. Using −, +, 100% or Ctrl + mouse wheel turns Fit off.

Drawing order: cables (a background-coloured halo, the line, arrows, the label), panels, ports and their labels, the ▲/▼ brackets, guess rings, device boxes, then drag feedback.

### Routing (`Routing.Route`)

Cables are drawn as straight runs with right-angle bends. Most cables connect a panel at the top with one at the bottom, and these share a band of horizontal lanes in the middle.

| Ends | Route |
| --- | --- |
| A device's link | A straight line from the socket to the device box |
| One end faces up, the other down | Down (or up) to a lane, across, then to the other port. Lanes start at y = 440 and are 19 units apart, one per cable, assigned in order of each cable's left-most x. |
| Both face down (one monitor chained into the other) | A lane below the device boxes |
| Both horizontal (Bluetooth) | A short vertical jog near the right-hand end |
| Otherwise | A single bend |

### Arrows

Arrows point from the source of data and power toward the device. The source is the end with the `host` role, then `vout`, then `aout`. Device, monitor-hub and Bluetooth links always start at their socket or the PC. An arrowhead is drawn roughly every 120 units on segments at least 44 long, and never inside a panel. USB-C charging is the one case where power flows against the arrows; the cable's capabilities say so.

### Labels (`Routing.PlaceLabels`)

Each cable's printed name (such as "USB A–B · 5 Gbps") is placed so that no two labels touch. Longer labels are placed first. For every segment long enough to hold the text, the placer tries seven positions along it (from the middle outwards) on both sides of the line. A spot is rejected if its box, plus a 3-unit margin, touches a label already placed, or if it touches a panel or device box. Among the spots left, the one crossing the fewest other cables wins. If there is no valid spot, that cable gets no label; its name is still in the inspector and on the Cables tab.

### Device boxes (`Scene.Build`)

| Box | Position |
| --- | --- |
| A device under a monitor port | Below the panel, hanging to the right of its socket. Sockets further right get the higher rows (y = 222 + 36 × row), so no line passes behind a box. |
| A device on a PC, front or MacBook port | Above the panel, in the same staircase going up |
| "Not placed yet" tray | A grid starting at (908, 852), three per row |
| Bluetooth | x = 700, y = 822 + 44 × row |

### Input

| Gesture | Result |
| --- | --- |
| Click a port, cable, device box or panel | Select it. The inspector shows details and unrelated items fade. |
| Click the same thing again | Clear the selection |
| Click a gold ring | The confirm-socket dialog |
| Drag from a port that has a cable | Move that end (`move`) or, for a device, move the device (`dev`) |
| Drag from an empty port | Start a new cable (`new`) |
| Drag a device box | Move the device (`dev`), or place a monitor hub from the tray (`hub`) |
| Ctrl + mouse wheel | Zoom |

A drag starts after the pointer moves 6 pixels. The target is the nearest connectable port within 30 canvas units (and, for a new cable, device boxes too). A green ring means the pair rules allow the cable; red means they block it. Releasing on a target builds a `Proposal`, runs `Checks.Evaluate` and shows the confirmation dialog.

Hit testing checks, in order: guess rings, device boxes, ports (within 18 units; chips by their rectangle), cables (within 8 units), panels.

## Dialogs (`Ui/Dialogs.cs`)

`Dialogs.Show` builds a modal window from a title, body controls, an optional checkbox and buttons, and returns the index of the button pressed (-1 if the window was closed). `ConfirmChange` lists blockers and new problems in red, warnings in amber and notes in grey. A blocked change only offers Close. The checkbox ("This is how it's actually plugged in") decides whether the changed ends are saved as confirmed or as guesses.
