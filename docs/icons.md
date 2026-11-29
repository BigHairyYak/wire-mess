# Device-type icons

Every device pill on the map shows a small icon at its left end that says what kind of thing the device is: a mouse, a microphone, a hub. Nothing more — it's a glance-level marker, not a product picture.

## How an icon is chosen

Three layers, most specific wins:

1. **The user's choice** — picked in the inspector's Icon row (or the Add-a-peripheral dialog). Stored in `layout.json` and never guessed over.
2. **`profiles/devices.json`** — a known device (matched by VID:PID) can set `"icon": "id"` next to its name.
3. **Automatic classification** — `DeviceTypes.Classify` in `WireMess.Core` looks at the device name and its Windows device classes: hubs and wireless receivers first, then words like *mic*, *audio*, *cam*, *storage*, *net*, *print*, *keyboard*, *mouse*, *gamepad*, *bluetooth*, *phone*.

When nothing matches the icon is the question-mark circle, which is also what a device shows until the user picks something. The classification rules are deliberately simple and name-based; the picker exists for everything it gets wrong.

## The icon set

Ids and labels (labels shown in the picker) live in `WireMess.Ui.Icons.Known`. The pictures are one stroke-only SVG each in `assets/icons/`:

| id | label |
| --- | --- |
| `hub` | USB hub |
| `mouse` | Mouse |
| `keyboard` | Keyboard |
| `gamepad` | Gamepad |
| `receiver` | Wireless receiver |
| `mic` | Microphone |
| `audio` | Audio |
| `camera` | Camera |
| `storage` | Storage |
| `network` | Network |
| `printer` | Printer |
| `phone` | Phone or charger |
| `bt` | Bluetooth |
| `question` | Unknown |

## Icon files

Each file is a `24 × 24` viewBox drawing made of `<path d="…">` elements meant to be **stroked** (no fills). They're embedded in the app as resources named `icons/<id>.svg`; `Icons.cs` reads them, pulls out the path data and strokes it, which is enough for line icons and avoids an SVG library.

To add an icon: drop a new `24 × 24` stroke SVG in `assets/icons/` (the csproj embeds the whole folder), add its id + label to `Icons.Known`, and — if it should ever be picked automatically — a rule in `DeviceTypes.Classify`.

## On the map

`MapView` draws the pill's icon (`Dev.Icon ?? Dev.Type`, `bt` for Bluetooth pills) centred 20 px into the pill, 16 px wide, in `Pal.OnBody2`; pill text starts at 34 px and is truncated to the room left after the attribute marks (SS / self-powered / hub), which ride in a single row at the right end. Device pills are 144 wide; tray and Bluetooth pills were already wide enough.
