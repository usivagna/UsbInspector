# USB Inspector

Shows how USB is really wired inside a Windows PC.

Windows lists one USB-C socket as a USB 2 port on one controller, a USB 3 port on another, and sometimes a
USB4 port on a third. A laptop with three sockets can show twenty-one ports. USB Inspector works out which
ports are the same socket and draws the wiring, so you can see where a device is plugged in, what each
socket can do, and why something is slow or not working.

![The Ports page: a wiring diagram from controllers, through Windows' ports, to sockets and devices](docs/ports.png)

It can also stay next to the clock and tell you when something is plugged in, unplugged or
[stops working](#run-it-in-the-background).

It is a native desktop app (C#, WinUI 3, .NET 9) that uses only public Windows APIs. It never changes a
device or its settings.

## Install

Download the setup program from the [latest release](https://github.com/usivagna/UsbInspector/releases/latest) and
run it. It works on x64 and Arm64 PCs with Windows 10 version 1809 or later, and nothing else needs installing first.

Windows may say that it protected your PC, as it does with any program that few people have downloaded yet. Choose
**More info**, then **Run anyway**. If Smart App Control is turned on, Windows blocks releases that aren't signed. The
release notes say whether a release is signed.

## How to use it

https://github.com/user-attachments/assets/6260c6f4-691b-42be-b8fb-38818273b369

*This two-and-a-half-minute video has captions and no sound. The steps below cover the same ground.*

1. **Read the map.** The app opens on **Ports**. Each line is a port Windows lists, and lines that meet share
   a socket. The letters are controllers, and devices on the same controller share its bandwidth. On the right
   is what's plugged in, including everything behind a hub or dock.
2. **Look closer.** Select a socket to see the ports behind it and how the app worked that out. Select a device
   for its speed and the speed it is capable of, drive letters, COM ports, power and driver, down to every raw
   descriptor and property Windows holds.
3. **Find a device.** Search by name, drive letter, COM port, serial number or USB ID.
4. **Check USB4.** On a PC with USB4, the **USB4** page shows how fast each link is and what it is carrying, in
   the spirit of the USB4 domain viewer in Windows Device Portal. This page needs administrator rights for link
   details.
5. **Fix a problem.** **Health** says what is wrong and what to do about it. A USB 3 drive running at USB 2
   speed is a cable problem on one socket and a wrong-socket problem on another, and it tells you which.
   **Show** takes you to it on the map.
6. **Name your sockets.** Select a socket and choose **Name it**, so you recognize it next time. The name stays
   with the socket, whatever you plug into it.
7. **Keep track and share.** **Devices** lists everything in one table. **Activity** shows what came and went
   while the app was open, and the USB devices Windows remembers. **Share** copies a plain-text report without
   serial numbers, or saves a full snapshot to open on another PC. Snapshots include serial numbers, so check
   who you send them to.
8. **Let it keep watch.** Minimize the window, and Windows notifications tell you what happens on USB. **Settings**,
   the gear at the top right, is where you choose what to hear about, and whether the app stays when you close its
   window and starts when you sign in.

![The USB4 page: a host router, the 40 Gbps link to a dock, and the tunnels it carries](docs/usb4.png)

### Run it in the background

While its window is minimized or closed, USB Inspector can notify you about what happens. You choose how much:

| Setting | What you hear about |
| --- | --- |
| **Problems only** | A device that stops working, runs slower than it should or keeps reconnecting, or a charger that is too weak, and what to do about it |
| **Plugging and unplugging** | Problems, and every device that comes, goes, moves or reconnects, with its socket and speed. This is the setting to begin with |
| **Everything** | All of that, and tips, problems that went away, the charger being connected or disconnected, and any other USB activity Windows reports |

The symbol says how serious it is. A blue **i** is news, a yellow **!** means that something works, but not as well as
it should, and a red **✕** means that something isn't working.

<img src="docs/notifications.png" width="420" alt="Three notifications. A blue i: a dock was connected, with what is on it. A yellow warning triangle: a drive is slow, and which socket to move it to. A red cross: Windows can't tell what is plugged in, and what to try.">

- A dock is one notification with a summary of what is on it, not one for every device. A device that keeps dropping
  out is reported once, not every time. A missing driver is only reported after two minutes, because Windows may still
  be finding one.
- Select a notification to go to the device on the map, or to the advice on **Health**.
- Closing the window quits the app, unless you turn on **Keep running when I close the window**. Then it stays next to
  the clock. Click its icon there to open the window again, or right-click it to quit. Windows may keep the icon behind
  the **^** arrow. Drag it out to always see it.
- **Start when I sign in to Windows** starts the app next to the clock, without opening the window.

### Try it without the hardware

[`samples/`](samples) has two made-up snapshots: a laptop with a USB4 dock, and a desktop with several
faults. Open one with **Share > Open snapshot**, or pass it on the command line.

## How ports are matched to sockets

Evidence is applied from strongest to weakest, and each socket's details say which was used. Ports are never
joined because their numbers or names look alike.

1. **Companion ports.** The hub driver names the other ports that share a connector and says whether it is
   USB-C. For ports on the PC, Windows takes this from firmware (ACPI `_UPC` and `_PLD`). It works for empty
   ports and without administrator rights.
2. **One hub on two ports.** A USB 3 hub is a USB 2 hub and a USB 3 hub in one case. If both halves have the
   same container ID, their two ports are one socket. Name the socket while the hub is plugged in and the app
   remembers this after the hub is gone.
3. **One dock on two buses.** A USB4 dock has the same container ID on its USB side and on the USB4 router,
   which shows the socket that router serves.
4. **Power relations.** Windows may tie a USB 3 controller to a USB4 router.
5. **Nothing else fits.** One USB4 router and one USB-C socket belong together. A USB4 device that matches
   nothing on the USB side must be in the one USB-C socket that could hold it.

When that isn't enough, the map says so. **USB4?** on a socket means the PC has USB4 but nothing shows whether
this socket carries it. *Unconfirmed* ports are ones Windows calls usable only because firmware said nothing
about them.

### Socket names

Windows can't draw your PC or say where a socket is, so names are the one part you have to fill in. A name can
include a side of the PC, such as "Near the hinge" on the left.

Names are saved for your Windows account in `%LOCALAPPDATA%\UsbInspector\port-layout.json`, next to your settings in
`settings.json`. Reports use the names; snapshots leave them out. Names from earlier versions are kept, and uninstalling
the app leaves both files in place.

## Limits

- **The map is only as good as the firmware.** Some PCs don't describe their ports, or describe them wrongly.
  Plugging a USB 3 hub or a USB4 dock into a socket gives the app something else to go on.
- **USB4 link speeds, ports and tunnels need administrator rights.** Windows only gives them to elevated apps.
  Everything else works without. The USB4 page has a button to restart as administrator.
- **So does being told about a slow USB4 cable.** The app doesn't have those rights when it starts at sign-in.
- **As administrator, notifications don't last.** Windows' notification center doesn't take any from apps that run as
  administrator. They come from the icon next to the clock instead, and are gone once they have been on screen.
- **Only USB4 that Windows manages is visible.** Older Thunderbolt PCs run it in firmware, so their USB-C
  sockets show USB 2 and USB 3 only.
- **Not USB-C doesn't mean USB-A.** Windows says whether a connector is USB-C, and nothing more.
- **Charging is for the whole PC.** Windows doesn't say which socket a charger is on, or what power contract
  it agreed.
- **Milliamps are requests.** A device's figure is the most it says it will draw, not what it is drawing.
- **Read-only is what the disk reports.** It isn't a write test, and it doesn't cover file permissions.
- Some virtual machines have no USB controllers, so there is nothing to show.

## Build and run

You need Windows 10 version 1809 or later, the .NET 9 SDK, and the
[Windows App Runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads) 2.7 or a later 2.x.

```powershell
dotnet build UsbInspector.sln -c Debug -p:Platform=x64
dotnet run --project src/UsbInspector.App -c Debug -p:Platform=x64
dotnet test tests/UsbInspector.Core.Tests -c Debug -p:Platform=x64
```

To open a sample directly:

```powershell
src/UsbInspector.App/bin/x64/Debug/net9.0-windows10.0.26100.0/win-x64/UsbInspector.App.exe samples/usb4-laptop-with-dock.json
```

### Make a release

On GitHub, choose **Actions > Release > Run workflow** and type a version number such as `1.2.0`, or push a tag such
as `v1.2.0`. The workflow runs the tests, builds the setup program, and checks that it installs, starts, runs in the
background and uninstalls on an x64 and an Arm64 PC. Only then does it publish the release. A version such as
`1.2.0-beta.1` becomes a pre-release.

### Sign releases

Signing needs an [Azure Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/quickstart) account with a
Public Trust certificate profile. Microsoft checks your identity first, and every signed file then shows your legal
name, city, state or province, and country. Free, trial and sponsored Azure subscriptions aren't supported.

The workflow signs releases as soon as the `release` environment on GitHub has these variables. If signing fails, it
publishes nothing. To go back to unsigned releases, delete `SIGNING_ACCOUNT`.

| Variable | Value |
| --- | --- |
| `SIGNING_ENDPOINT` | The address for the account's region, such as `https://eus.codesigning.azure.net` |
| `SIGNING_ACCOUNT` | The name of the Artifact Signing account |
| `SIGNING_PROFILE` | The name of the certificate profile |
| `AZURE_TENANT_ID` | The ID of the Microsoft Entra tenant |
| `AZURE_CLIENT_ID` | The ID of the Entra app that GitHub signs in as |

None of them is secret, because GitHub signs in without a password. For that, the Entra app needs:

- the *Artifact Signing Certificate Profile Signer* role on the Artifact Signing account
- a federated credential with the subject `repo:usivagna@10986029/UsbInspector@1310366984:environment:release`

The environment is limited to `main` and to tags that start with `v`, so nothing else can be signed.

### Layout

```
UsbInspector.sln
 ├─ src/UsbInspector.Core          Scanning, port mapping and advice. No UI.
 │   ├─ Interop/                   CsWin32 and hand-written calls into Windows
 │   ├─ Models/                    What a scan contains, and the sockets worked out from it
 │   └─ Services/                  Readers, PhysicalTopologyBuilder (the port mapping), HealthAnalyzer
 ├─ src/UsbInspector.App           WinUI 3 app
 │   ├─ ViewModels/                What each page shows. Only MainPageViewModel depends on WinUI.
 │   ├─ Views/                     One file per page
 │   ├─ Background/                The icon next to the clock, notifications, and keeping to one copy of the app
 │   └─ Controls/                  The wiring lines, socket icons and inspector
 ├─ installer/                     The setup program, made with Inno Setup
 ├─ samples/                       Made-up snapshots, also used by the tests
 └─ tests/UsbInspector.Core.Tests
```

### Windows APIs used

| For | API |
| --- | --- |
| Controllers and devices | **SetupAPI** and **CfgMgr32** device enumeration, `CM_Get_DevNode_Property` for every `DEVPKEY` |
| Ports and sockets | `IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES`, `DEVPKEY_Device_ContainerId`, `DEVPKEY_Device_PhysicalDeviceLocation` |
| Speeds | `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2`, `IOCTL_USB_GET_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION` |
| Descriptors | `IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION`, including BOS and Billboard |
| USB4 | `Usb4HostRouter` and `Usb4DeviceRouter` devices, and the [rundown events](https://learn.microsoft.com/windows-hardware/design/component-guidelines/usb4-tracelogging-rundown-events) that Settings uses |
| PC model and storage | **WMI**, matched to USB devices by their exact place in the device tree; `IOCTL_DISK_IS_WRITABLE` |
| Plugging and unplugging | `CM_Register_Notification`, for interfaces and for the devices themselves, and `CM_WaitNoPendingInstallEvents` |
| Notifications | `AppNotificationManager`, or `Shell_NotifyIcon` when running as administrator |
| The icon next to the clock | `Shell_NotifyIcon` |
| Starting at sign-in | The `Run` key in the user's part of the registry |
| Power | `Windows.Devices.Power.Battery`, `PowerManager`, and the power plan's USB setting |

Calls are generated with [CsWin32](https://github.com/microsoft/CsWin32). USB control codes missing from its
metadata are in `Interop/UsbIoctl.cs`.

## License

See `LICENSE`.
