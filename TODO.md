# To do

Planned work, roughly in priority order. Each item says what it should do and what already exists to build on.

## Daisy-chain planning

Let the user plan chains before buying cables, and check chains that already exist.

- [ ] **DisplayPort MST chains.** Treat a monitor's `DP out` (role `vout` on a monitor, e.g. Dell U2723QE) as the next hop. Add up each monitor's native-mode bandwidth (`NativeMode.Gbps`) along the chain and compare with the first link's usable rate (`Cap.Gbps` on the GPU → monitor cable). Report which monitor drops to a lower refresh rate or needs DSC, and the maximum chain length.
- [ ] **USB hub chains.** Already detected as "monitor hubs share one USB 2 link". Generalise to any chain of hubs (monitor, powered hub, dock, KVM switch): show the full path from each device to its computer, the bandwidth shared on each hop (USB 2 vs USB 3 lanes separately), and the 5-tier depth limit with the tiers each hub adds.
- [ ] **Thunderbolt / USB4 chains.** Model TB/USB4 ports (`c40`, Mac TB) as a 40 Gbps link that can carry DisplayPort and USB at once, and allocate bandwidth between them along a chain of docks and displays.
- [ ] **Planning mode.** A "what if" layer: place cables and devices that don't exist yet (drawn dashed), run every check on them, and keep them separate from what Windows can see. Includes a shopping list of the cables the plan needs (type, ends, minimum spec).
- [ ] **Chain view.** A panel that lists every chain (video and USB) as a path with each hop's capacity and use, so a bottleneck is visible without reading the map.

## Power, bandwidth and hub optimisation

Suggest better arrangements, not just warn about the current one.

- [ ] **Rebalance suggestions.** For each warning, propose a concrete move that fixes it, checked with `Checks.Evaluate` before it's offered: "move the webcam from Dell 7-4 to PC 5G (c): frees 200 Mbps on the Dell's USB 2 link".
- [ ] **Wireless receivers.** Suggest a socket with no neighbours, or a front/extension port, for each receiver flagged by the adjacency rule.
- [ ] **Charging ports.** Point out when a high-draw device (or a phone) would be better on a charging port (BC1.2, USB-C PD) and when a charging port is used by something that doesn't need it.
- [ ] **USB 3 vs USB 2 placement.** Flag USB 3 devices on USB 2 ports (speed lost) and USB 2 devices hogging USB 3 sockets when a USB 3 device has nowhere fast to go.
- [ ] **Controller balance.** Show load per USB controller (CPU vs chipset) and suggest moving bandwidth-heavy devices (capture cards, drives, cameras) off a busy controller; the chipset's controllers share one uplink to the CPU.
- [ ] **Power budget per hub and per computer.** Sum declared draw per bus-powered hub, per self-powered hub's supply, and per computer, including USB-C PD to laptops, and show headroom.
- [ ] **Real draw.** Declared bMaxPower is a ceiling. Where Windows exposes measured or negotiated power (USB-C PD contracts via UCSI on laptops), use it.

## Catalog

- [ ] **Verify the catalog profiles.** Boards, monitors and devices marked `"unverified": true` have port lists from spec sheets and approximate layouts. Check each against its manual, fix positions and labels, add `usbMap` (boards) and `hub.ids` / `hub.usbMap` (monitors), then remove the flag.
- [ ] **Family templates.** `asrock-b650`, `gigabyte-z890`, `msi-b650` and `nvidia-rtx-40` draw a typical port lineup for unsupported machines. Refine them from real reports, or add per-model profiles (which win by longest-match) as demand shows up.
- [ ] **More hardware.** GPUs by partner bracket, popular computers (laptops, mini-PCs), docks and KVM switches by model.

## BIOS tab

- [ ] **Read more firmware-derived state.** The tab (docs/enhancements.md) currently shows board identity, per-controller USB counts and static reminders. Worth investigating what Windows exposes read-only: ReBAR / BAR size allocation for the GPU, Thunderbolt controller presence, BIOS/UEFI version from SMBIOS — all shown, nothing changed.
