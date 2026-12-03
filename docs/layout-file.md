# The layout file

Everything the user teaches the app is stored in one JSON file: `%APPDATA%\Wire Mess\layout.json`. It holds which hardware profiles are in use, which physical socket each USB hub port is, which cables exist that Windows can't see (video, the computer's, chained monitor hubs), devices added by hand, and which ends are confirmed rather than guessed. The hardware reading is never stored; it is read fresh each time.

The file is written after every change, via a temporary file and a move so a crash can't leave it half-written. On load, `Model.Fill` normalises it (missing lists become empty; a layout from before profiles is migrated, see [hardware-model.md](hardware-model.md#legacy-layouts)). A file whose `v` isn't 3 is ignored and a new layout is used; the next change overwrites it.

## Example

```json
{
  "v": 3,
  "hw": { "name": "Desk PC", "board": null, "gpu": null, "case": "fractal-terra", "computer": "macbook-pro", "monitors": ["msi-mpg-491cqp", "dell-u4919dw"],
          "pcs": [ { "name": "Media PC", "board": "asus-tuf-gaming-b550-plus", "gpu": null, "case": null } ] },
  "seeded": true,
  "portMap": {
    "dell:1": { "s": "dd1", "ok": true },
    "R|USB\\ROOT_HUB30\\7&DACBA&0&0|4": { "s": "g1b", "ok": true }
  },
  "hubIdent": {},
  "hubUp": { "dell": { "s": "dup2", "ok": true } },
  "cables": [ { "a": "gdp1", "b": "ddp", "okA": false, "okB": true, "src": "Windows sees the Dell U4919DW on DisplayPort" } ],
  "devs": [ { "id": "u1a2b", "name": "Headphones", "kind": "plugJ", "mA": 0, "bw": 0, "sock": "mhp", "ok": true, "icon": "audio" } ],
  "icons": { "046D:C548": "mouse" }
}
```

## Keys

| Key | Type | Meaning |
| --- | --- | --- |
| `v` | int | Schema version. Currently 3. |
| `hw` | object | Profile per slot. `board`, `gpu`: profile id, `null` for automatic, `"none"` for empty. `case`, `computer`: profile id or `null` (none); older files say `laptop`, which loads and is rewritten as `computer` on the next save. `monitors`: list of profile ids left to right, or `null` for the monitors Windows sees. `devices`: added device profile ids (`id#2` for a second copy). `name`: this PC's name (default "This PC"). `pcs`: other computers, each `{ name, board, gpu, case }` with profile ids; `gpu` and `case` may be `null`. |
| `seeded` | bool | First-run video cable guesses have been added. Stops them coming back after the user deletes them. |
| `portMap` | object: key → `{ s, ok }` | The user's mappings from a logical USB key ([hardware-model.md](hardware-model.md#usb-controllers-and-logical-keys)) to a socket id. Keys not listed fall back to the profiles' defaults. `ok: false` is drawn as a guess. |
| `hubIdent` | object: VID:PID → monitor nodeId | Hubs the user has identified as a monitor's built-in hub, on top of the monitor profiles' `hub.ids` |
| `hubUp` | object: monitor nodeId → `{ s, ok }` | Which ▲ port the monitor's hub cable uses (Windows can't tell two upstream ports apart). Missing = the profile's `hub.defaultUp`. |
| `cables` | array of `{ a, b, okA, okB, src }` | Cables Windows can't see. `a` and `b` are port ids; `okA`/`okB` say whether each end is confirmed; `src` is where it came from, shown in the UI. Cables whose ports aren't on the current map (for example after switching to a computer without that port) are kept but not drawn. |
| `devs` | array of `{ id, name, kind, mA, bw, sock, ok, icon }` | Devices added by hand. `kind` is `plug2`, `plug3` or `plugJ`; `sock` is `null` while the device waits in the "not placed" tray. `icon` is the pill icon id ([icons.md](icons.md)), missing = worked out from the name. |
| `icons` | object: VID:PID or monitor nodeId → icon id | Pill icons the user picked for live devices ([icons.md](icons.md)). Keyed by the `VID:PID` as Windows reports it (e.g. `046D:C548`), or by monitor node id for a monitor hub's tray item. Missing entries are worked out from the name. |
| `hidden` | array of node ids | Panels the user has minimised on the map. |
| `mac` | string | Legacy only: read once when migrating an old layout, then dropped. |

## Mapping rules worth knowing

- When a live device is moved to a socket that another key on the same hub already maps to, the two keys swap sockets. The mapping stays one-to-one, so the next device plugged into either socket still lands correctly.
- Confirming a guess sets `ok` to true for that end and changes nothing else. Confirming a profile default writes it into `portMap`.
- Removing a cable or device removes its entry. Undo restores the previous layout.
