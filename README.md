# LibreWidget

A small always-on-top window for Windows that shows your current glucose from a FreeStyle Libre sensor. It reads the value from LibreLinkUp, Abbott's sharing service, so you can keep an eye on it while you work without reaching for your phone.

**LibreWidget is not a medical device.** Do not use it to make treatment decisions; always check your reader or the official app. It is an unofficial project, not affiliated with or endorsed by Abbott.

| | Low | In range | High |
|---|:---:|:---:|:---:|
| **Compact** | <img src="docs/compact-low.png" width="150" alt="Compact card, low glucose: 3.5 falling, in red"> | <img src="docs/compact-normal.png" width="150" alt="Compact card, glucose in range: 6.8 stable, in green"> | <img src="docs/compact-high.png" width="150" alt="Compact card, high glucose: 14.2 rising, in yellow"> |
| **Expanded** | <img src="docs/expanded-low.png" width="190" alt="Expanded card with a 3-hour chart falling below the range"> | <img src="docs/expanded-normal.png" width="190" alt="Expanded card with a 3-hour chart inside the range"> | <img src="docs/expanded-high.png" width="190" alt="Expanded card with a 3-hour chart rising above the range"> |
| **Taskbar** | <img src="docs/taskbar-low.png" width="70" alt="Taskbar reading 3.5 with a down arrow, in red"> | <img src="docs/taskbar-normal.png" width="70" alt="Taskbar reading 6.8 with a right arrow, in green"> | <img src="docs/taskbar-high.png" width="70" alt="Taskbar reading 14.2 with an up arrow, in yellow"> |
| **Taskbar,<br>on hover** | <img src="docs/taskbar-chart-low.png" width="205" alt="12-hour chart panel ending below the range"> | <img src="docs/taskbar-chart-normal.png" width="205" alt="12-hour chart panel inside the range"> | <img src="docs/taskbar-chart-high.png" width="205" alt="12-hour chart panel ending above the range"> |

The screenshots show sample data. The taskbar reading is drawn here on a plain dark background; on your PC it sits on the taskbar next to the clock.

## What it shows

- **Current glucose** in mmol/l with the trend arrow and the change since the previous reading.
- **State by colour**: green in range (3.9–10.0 mmol/l), red below, yellow above, grey when the reading is more than 15 minutes old.
- **Expanded card**: a chart of the last 3 hours, time in range and average over about 12 hours, and the days the sensor has left.
- **Taskbar reading**: the value and arrow next to the clock. Rest the mouse on it to open a chart of the last 12 hours with average, minimum, maximum and the shares below, in and above range.
- **Connection**: the dot in the header turns red when LibreLinkUp cannot be reached.

The card and the taskbar reading can be shown together or each on its own.

There is also a widget for the iPhone home and lock screen; see [ios/README.md](ios/README.md).

## Requirements

- Windows 10 or 11, 64-bit
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- A LibreLinkUp account that the sensor is shared with (see below)

Tested only on Windows 11 with a European LibreLinkUp account.

## Download

Download `LibreWidget.exe` from the [latest release](https://github.com/OliverKee/LibreWidget/releases/latest) and run it. There is nothing to install.

The file is not signed, so Windows SmartScreen may warn you the first time. Choose **More info**, then **Run anyway**.

## Set up LibreLinkUp

LibreWidget signs in as a follower, the same way the LibreLinkUp phone app does.

1. In the **LibreLink** app (the one that reads the sensor), open **Connected Apps → LibreLinkUp** and invite an e-mail address.
2. Install **LibreLinkUp** on a phone, create an account with that e-mail address and accept the invitation and the terms.
3. Start LibreWidget and sign in with the LibreLinkUp e-mail address and password.

If the account follows several people, the widget shows the first one.

## Controls

| Action | What it does |
|---|---|
| Drag the card | Moves it. On release it snaps to the nearest screen corner. |
| Double-click the card | Switches between the compact and the expanded card. |
| Double-click the taskbar reading | Brings a hidden card back, or switches the card like a double-click on it. |
| Rest the mouse on the taskbar reading | Opens the 12-hour chart. |
| Right-click the card or the taskbar reading | Opens the menu. |

The menu:

| Item | Meaning |
|---|---|
| Compact / Expanded / Hide card | Which card is shown; *Hide card* leaves only the taskbar reading |
| Show on taskbar | Shows the reading on the taskbar, with or without the card |
| Size | Size of the card: 80, 100, 125 or 150 % |
| Opacity | 100, 85, 70 or 55 % |
| Don't snap to corner | The card stays where you drop it |
| Hide from screen sharing | Keeps the widget out of screen sharing (on by default) |
| Start with Windows | Starts the widget when you sign in to Windows |
| Sign out | Signs out and forgets the saved password |
| Close | Closes the widget |

## Privacy

- **Screen sharing.** With *Hide from screen sharing* on, the widget is left out of screen sharing in Teams and other apps, of recordings and of screenshots. Your own screenshots will not show it either.
- **Password.** Your e-mail address and password are stored encrypted for your Windows account (DPAPI) in `%LOCALAPPDATA%\LibreWidget\credentials.bin`. They are sent only to Abbott's LibreLinkUp servers.
- **Network.** The widget talks only to `api-*.libreview.io`, once a minute. It sends nothing anywhere else.

Position and view are kept in `%LOCALAPPDATA%\LibreWidget\settings.json`.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet publish src/LibreWidget/LibreWidget.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o publish
publish\LibreWidget.exe
```

Close the widget before you build it again, otherwise the build cannot replace the running file.

To run the tests:

```powershell
dotnet test tests/LibreWidget.Tests/LibreWidget.Tests.csproj
```

To look at the widget without signing in, start it with sample data:

```powershell
publish\LibreWidget.exe --demo normal   # or: low, high
```

## Known limitations

- The LibreLinkUp API is unofficial and undocumented. Abbott can change it at any time, and sign-in then stops working until the widget is updated.
- LibreLinkUp returns only about the last 12 hours, so the statistics cover 12 hours, not 24.
- Units are mmol/l only, and the range limits (3.9–10.0) cannot be changed yet.
- The sensor countdown assumes a 14-day sensor.
- The taskbar reading is a small window laid over the taskbar, not a part of it. On a crowded taskbar it can cover the last app icon.

## License

[MIT](LICENSE). The LibreLinkUp client is a C# port of [pylibrelinkup](https://github.com/robberwick/pylibrelinkup) by Rob Berwick, also MIT. The idea of the taskbar reading and its chart follows [GlucoBar](https://github.com/jackfaz/glucobar).

FreeStyle, Libre and related marks are trademarks of Abbott.
