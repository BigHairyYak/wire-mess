# Enhancements: computer kind, BIOS tab, form-factor template profiles

Three related changes from the 2026-12 planning session:

1. Rename the "laptop" device kind to "computer" throughout the UI, keeping every existing file working.
2. Add a read-only BIOS tab that shows what Windows reports about firmware-controlled hardware and lists the settings worth checking in BIOS setup.
3. Let one profile match a family of boards or GPUs with a `variants` list, and ship form-factor template profiles so common machines get a decent default before a per-model profile exists.

## 1. Laptop → computer

The kind used to be called `laptop` because the first mobile profiles were laptops. The same slot also fits mini-PCs, all-in-ones and any machine whose ports live in the chassis rather than on a board-plus-case pair, so the UI and the canonical kind name are now `computer`.

Compatibility rules:

- `kind: "laptop"` in a profile file is still valid. `Desk.KindOf` and `Catalog.OfKind` treat `laptop` and `computer` as the same kind. New and exported profiles use `computer`.
- `HwSelection` (the `hw` block in a layout file) stores the machine name under `computer`. Files that still say `laptop` load: the legacy field is read in `Model.Fill`, copied to `computer`, and cleared so a re-save writes only the new spelling.
- The built-in laptop profile folder stays at `profiles/laptops/`. Folder naming does not affect matching.

Touch points: `Desk.Computer` (was `Desk.Laptop`), `HwSelection.computer` (was `laptop`, with a legacy `laptop` property for old files), `Checks.IsComputer`, the Hardware tab slot label, the Add-device list, and the delete/reset wording in MainWindow.

## 2. BIOS tab

Wire Mess cannot read or change BIOS settings, and the tab says so. What it can show is firmware-derived information Windows already exposes through `HwState`, plus a short list of the settings that explain what the map shows:

- The matched board (name, manufacturer, product) so the user knows which firmware setup they are in.
- Per USB root controller: port count, how many ports report USB 3 speed, how many report a Type-C connector. A port the firmware does not enable never appears in Windows at all, so these counts are the firmware-enabled view.
- If any drawn port is Thunderbolt/USB4 (from the board profile), the tab suggests enabling Thunderbolt in BIOS.
- Static reminders that depend on detected hardware: ReBAR/Above 4G for modern GPUs, XMP/EXPO, and iGPU multi-monitor when the machine has both.

The tab rebuilds on every refresh like the Hardware tab. It has no controls and commits nothing; all edits stay on the map.

## 3. Family matching and template profiles

`match.variants` is an optional list of extra strings for the field the kind matches on: `product` for boards, `gpuName` for GPUs, `name` for monitors. A profile matches when the primary string or any variant is contained in the detected name. The specificity rule is unchanged: the longest matched string wins, so a specific per-model profile still beats the family template that would also have matched.

Templates (`profiles/boards/`, `profiles/gpus/`, all `unverified: true`):

- `asrock-b650` — ASRock B650/B650M/B650E boards that have no dedicated profile.
- `gigabyte-z890` — Gigabyte Z890 boards.
- `msi-b650` — MSI B650/B650M boards.
- `nvidia-rtx-40` — the standard RTX 40-series bracket (3× DP + 1× HDMI) as a catch-all for cards without a specific profile.

The hardware tab notes when a template matched, the same way it notes unverified profiles. Templates are wrong often enough to be embarrassing about it: the sub-line says the port list is typical for the family, and the fix path is the usual one — edit the ports and export a profile, which then beats the template by longest-match.

See `profiles/README.md` for the profile format, including `variants`.
