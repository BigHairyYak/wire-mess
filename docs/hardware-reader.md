# Windows hardware reader

`WireMess/Platform/Windows/WindowsHardwareSource.cs` reads the USB tree, monitors, Bluetooth devices and network links. It only reads; it never changes a device. A full reading takes about 0.6 s.

## When it reads

The reader reacts to Windows' device-change events instead of polling the USB tree constantly, with a slow timer as a safety net for things that don't raise an event (Bluetooth connecting, a network link coming up).

| Trigger | Delay before reading |
| --- | --- |
| App start | none |
| `Win32_DeviceChangeEvent` from WMI | 900 ms, so a burst of events from one plug-in causes one reading |
| Timer | every 15 s |

Each reading is serialised and compared with the previous one. `Updated` only fires when something actually changed, so an idle desk causes no redraws.

## How USB is read

Windows has no single call that returns the USB tree with power and speed, so the reader combines two sources and joins them on the driver key.

1. **Every present USB device** via `SetupDiGetClassDevs` with the `USB` enumerator. For each device it reads the instance id, driver key (`SPDRP_DRIVER`), friendly name or description, PnP class, and the name the device reports about itself (`DEVPKEY_Device_BusReportedDeviceDesc`, which is what gives "Yeti X" instead of "USB Composite Device"). Entries for a device's interfaces (`&MI_xx` in the id) contribute their class to the parent, which is how a webcam is recognised as a camera.
2. **Every hub** via the device interface `GUID_DEVINTERFACE_USB_HUB` (`{f18a0e88-c30c-11d0-8815-00a0c906bed8}`). Each hub is opened with `CreateFile` and asked about each of its ports:

| IOCTL | Code | Used for |
| --- | --- | --- |
| `IOCTL_USB_GET_NODE_INFORMATION` | `0x220408` | Number of ports (`bNbrPorts`, byte 6 of the output) |
| `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX` | `0x220448` | Whether something is connected (offset 31), VID (12), PID (14), speed (23), whether it is a hub (24) |
| `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2` | `0x22045C` | SuperSpeed flags (offset 12): bit 0 operating at SuperSpeed, bit 2 at SuperSpeed+ |
| `IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION` | `0x220410` | The configuration descriptor: `bmAttributes` (0x40 = self-powered) and `bMaxPower` (2 mA units, or 8 mA at SuperSpeed) |
| `IOCTL_USB_GET_NODE_CONNECTION_DRIVERKEY_NAME` | `0x220420` | The connected device's driver key, used to join with step 1 |
| `IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES` | `0x220458` | Root hubs only, every port: flags at offset 8 (bit 0 user-connectable, bit 3 Type-C), companion hub index (12) and port (14). Companion data is reliable; the flags come from firmware and often aren't. |

The `EX` speed field never reports more than high speed (480 Mbps); SuperSpeed only shows up in the `V2` flags. The `V2` call is also made for every root port, empty or not: its supported-protocols field (offset 8, bit 2 = USB 3) tells USB 3 ports from USB 2 ones.

Root hubs are tied to their PCI controller through the `DEVPKEY_Device_Parent` property; the controller's name comes from enumerating PCI devices of the USB class. A monitor is marked `Virtual` when its instance id shows it was enumerated under the root rather than a GPU (`DISPLAY\…\1&…`).

## Other readings

| What | Source |
| --- | --- |
| Monitors | WMI `root\wmi`: `WmiMonitorID` for name, manufacturer and product code; `WmiMonitorConnectionParams.VideoOutputTechnology` for the connection (5 HDMI, 10 DisplayPort, 11 embedded DisplayPort) |
| Bluetooth | SetupAPI devices of the Bluetooth class whose ids start `BTHENUM\DEV_` or `BTHLE\DEV_` (the paired devices, not their services). Connected state comes from the property `{83da6326-97a6-4088-9453-a1923f573b29} 15`; it is null when Windows doesn't provide it. |
| Network | `NetworkInterface.GetAllNetworkInterfaces()`, Ethernet and Wi-Fi only, with virtual adapters and filter-driver entries removed |

## The reading (`HwState`)

| Field | Content |
| --- | --- |
| `Usb[]` | One `UsbConn` per occupied hub port, root hubs included |
| `Board` | SMBIOS baseboard manufacturer and product (`Win32_BaseBoard`) |
| `Gpus[]` | Display adapter names (`Win32_VideoController`) |
| `Roots[]` | Each USB root hub with its PCI controller: VEN:DEV, order among identical controllers, and the controller's name |
| `RootPorts[]` | Every port of every root hub, plugged or not: whether it speaks USB 3, its companion port (the other half of the same physical socket), and the firmware's Type-C and user-connectable flags |
| `Mon[]` | Name, manufacturer, product code and connection type of each monitor Windows sees; `Virtual` marks software displays |
| `Bt[]` | Name and connected state of each paired Bluetooth device |
| `Net[]` | Name, description, whether it is up, and link speed |

Each `UsbConn`:

| Field | Content |
| --- | --- |
| `Hub` | The parent hub's device instance id. Root hubs' ids start with `USB\ROOT_HUB`. |
| `Port` | Port number on that hub |
| `Vid`, `Pid` | Hex, upper case |
| `Speed` | 0 low, 1 full, 2 high; see `Ss` for faster |
| `Ss`, `Ssp` | Operating at SuperSpeed (5 Gbps) or SuperSpeed+ (10 Gbps or more) |
| `IsHub` | The device is a hub. Its own `Id` then appears as the `Hub` of the devices behind it, which is how the tree is rebuilt. |
| `MA`, `Self` | Declared maximum draw, and whether it says it's self-powered |
| `Id`, `Name`, `Cls` | Instance id, best available name, PnP classes |

To see a reading: `Start-Process "dist\Wire Mess.exe" -ArgumentList '--dump','reading.json' -Wait`.
