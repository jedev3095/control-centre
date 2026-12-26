# Control Centre

An iOS-style control centre for Windows.

## Download
Get `ControlCentre.exe` from the [latest release](../../releases/latest) and run it. There is nothing to install.

It isn't code-signed yet, so Windows may get in the way the first time:
- **"Windows protected your PC"**: click **More info → Run anyway**.
- **Smart App Control blocked it**: this has no way to allow a single app. It's safer to wait for a signed version than to turn Smart App Control off.

To remove it, untick **Start with Windows**, quit from the tray, then delete the exe and `%APPDATA%\ControlCentre`.

## Use
| Action | How |
|---|---|
| Open / close | `Ctrl+Alt+C`, the tray icon, or run the exe again (so a taskbar pin works) |
| Close | `Esc` or click the blurred background |
| Edit mode | Right-click a tile or the background |
| Move | Drag a tile; others move out of the way |
| Resize / colour / remove | The badges on each tile in edit mode |
| Add controls, apps, websites | Edit mode → **Add a control** |
| Open one page of Windows or an app | Custom button → **Windows page…**, or type an address such as `ms-settings:mousetouchpad` or `steam://open/games` into **Opens** |
| Overall size | Edit mode → **Smaller** / **Bigger** |
| Volume / brightness | Drag or scroll on the slider |
| Volume of each app | **Volume mixer** button; `Esc` or **Done** to go back |
| Switch speakers or headphones | In the volume mixer, click the device name |
| Send one app to another device | In the volume mixer, the button under its mute button |
| Restart / shut down | Click, then confirm |
| Connect Bluetooth headphones or speakers | The **…** button on the Bluetooth circle |
| Power mode | The three dials on the **Battery and power** tile |
| HDR | The **HDR** button switches the screen the control centre is on |
| Monitor brightness from the keyboard | The keyboard's own brightness keys, even while the control centre is closed |
| Share or back up a layout | Edit mode → **Export** / **Import** |

Right-click the tray icon for **Start with Windows**.

## Settings
To change the shortcut, right-click the tray icon and choose **Change shortcut**.

`%APPDATA%\ControlCentre\config.json` holds the layout, `Hotkey`, `Scale` and `Blur`. Quit from the tray before editing it.

## Font
The app uses Apple's SF Pro if `SF-Pro-Text-*.otf` and `SF-Pro-Display-*.otf` are in `%APPDATA%\ControlCentre\fonts`, and the bundled Inter (SIL Open Font License) otherwise. SF Pro comes under Apple's licence and is not part of this project.

## Libraries
The live background uses [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) (MIT licence, Copyright (c) Amer Koleci and contributors).

## Limits
- The background stays live while open. To do that the overlay is hidden from screen capture, so it doesn't show in screenshots, recordings or screen shares. Untick **Live background** in the tray menu to use a still picture instead.
- Copy-protected video may look black behind it.
- Brightness needs a laptop screen, or a monitor with DDC/CI turned on.
- Bluetooth: Windows only lets apps connect sound devices. Mice, keyboards and controllers connect themselves.
- Power modes need Windows' Balanced power plan.
- The brightness keys work if the keyboard reports them to Windows in the standard way and the monitor has DDC/CI; many laptops keep them private. Untick **Keyboard brightness keys** in the tray menu to turn this off.
- An exported layout includes what your own buttons open, so check it before sharing. Importing shows you what each button opens first, and keeps your old layout as `layout-backup.json` in the settings folder.
- Night light and Do not disturb use internal Windows switches, as there are no public ones. If a Windows update changes them, the buttons open the matching Settings page instead. The same goes for Night light on a PC where it has never been used: press the button again once Settings has opened. Cast always opens its Windows page.

## Build
Needs the .NET 8 SDK.

```
dotnet build -c Release -o dist
```

Single-file release:

```
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

## Code signing policy
See [CODE_SIGNING.md](CODE_SIGNING.md), which also covers privacy: the app sends nothing anywhere unless you ask it to.

## Licence

The code is under the [MIT licence](LICENSE). The bundled Inter font has its own [SIL Open Font License](fonts/LICENSE.txt).
