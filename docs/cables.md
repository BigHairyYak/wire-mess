# Cable capabilities

`Core/Capabilities.cs` works out what each link carries across five channels: **Data**, **Video**, **Audio**, **Power** and **Network**. The result is shown in the inspector when a cable is selected, and as columns on the Cables tab (hover a value for the reason).

A cable's capability is limited by the weaker of its two ends, so the model is built from per-port specs and a few rules for combining them. Every capability also carries a number where one applies (`Cap.Gbps`, `Cap.W`), so later features such as daisy-chain analysis can add up bandwidth and power along a path rather than parse text.

## Port specs (`PortSpec`)

| Field | Meaning |
| --- | --- |
| `DataGbps` | Maximum USB data rate |
| `Video`, `VideoGbps` | Video standard and the bandwidth the picture can actually use, after line coding |
| `PowerOutW`, `PowerInW` | Power the port can supply, and accept |
| `Dsc` | The input supports Display Stream Compression |

Ports listed explicitly in `Capabilities.Specs` use those values. Everything else gets a default from its kind: USB 2.0 is 0.48 Gbps, USB 5G is 5, the red 10G ports are 10, USB-C is 10 unless listed; power is the port's `Limit` × 5 V.

The effective video rates used:

| Link | Raw | Usable |
| --- | --- | --- |
| DisplayPort 1.4 HBR3, 4 lanes | 32.4 Gbps | 25.92 Gbps |
| DisplayPort 2.1 UHBR20, 4 lanes | 80 Gbps | 77.37 Gbps |
| HDMI 2.1 FRL | 48 Gbps | 42.67 Gbps |
| HDMI 2.0 / TMDS | 18 Gbps | 14.4 Gbps |

## Combining two ends

| Link | Data | Video | Audio | Power | Network |
| --- | --- | --- | --- | --- | --- |
| USB (A, B, C without video) | lower of the two `DataGbps` | no | yes, as USB audio devices | host's `PowerOutW`, computer to device | yes, through USB adapters |
| USB-C computer ↔ monitor (DP Alt Mode) | lower `DataGbps`; the monitors only offer USB 2.0 here because all four high-speed lanes carry the picture | lower `VideoGbps` | yes, over DisplayPort | monitor's `PowerOutW` (90 W), monitor to computer, against the data direction | yes |
| DisplayPort / HDMI | no (control signals only) | lower `VideoGbps` | yes | no | no (HDMI Ethernet Channel isn't supported by these devices) |
| 3.5 mm | no | no | analog | no | no |
| Bluetooth | about 2 Mbps | no | if the device supports it | no | no |
| A device in a socket | the device's negotiated speed | yes for cameras (sent as USB data) | yes for audio-class devices | the device's declared draw | yes for network-class devices |

## Native modes

For video links ending at a monitor, the monitor's native mode (`Capabilities.Native`) is compared with the link:

| Monitor | Native mode | Needs (uncompressed, ~6% blanking) |
| --- | --- | --- |
| Dell U4919DW | 5120 × 1440 @ 60 Hz, 8-bit | about 11.3 Gbps |
| MSI MPG 491CQP | 5120 × 1440 @ 144 Hz, 10-bit | about 33.8 Gbps |

If the mode fits, the cable says so. If it doesn't and the input supports DSC, the cable reports that DSC is used. Otherwise it warns to expect a lower refresh rate or colour depth. The MSI over DisplayPort 1.4 is the DSC case: 33.8 Gbps doesn't fit in 25.9, so it relies on compression.

## Adding a port or device type

Add a `PortSpec` to `Capabilities.Specs` for any port whose limits differ from its kind's default, and a `NativeMode` for a new monitor. For a new cable type, extend `Capabilities.Of` and the table above.
