# Forest wallpaper with date and time

A live wallpaper for Windows: a dense green forest with the current month, date and time, falling snow in winter and misty rain on glass in the rainy season.

![Snow over the forest](docs/snow.jpg)

![Rain on misted glass](docs/rain.jpg)

## Features

- **Month, date and time** in a soft grey, rounded font. The clock updates every minute.
- **Snow animation:** more than a thousand small flakes drift down at different speeds and vanish at the bottom edge. Nothing piles up.
- **Rain animation:** the forest looks slightly misted, with slow-moving fog. Drops of different sizes appear and fade, and some run down the glass and leave a trail. Each drop shows a tiny upside-down view of the forest.
- **Changes with the season:** by default it snows from December to February and rains from June to September. You can change the months, choose one effect all year, or turn animation off.
- **Three wallpapers included:** Forest, Milky Way and Misty Hills. You can add your own photos, and they get the same text and animations.
- **Several monitors:** each one, landscape or portrait, gets a picture that fits it.
- **Optional weather line:** today's conditions with the low and high temperature. It is off until you set a city.
- **Light on your PC:** the graphics card draws the animation. It pauses on any monitor covered by a window, and while the PC is locked.
- **Easy to undo:** one click brings back your old wallpaper.

| Milky Way | Misty Hills |
|---|---|
| ![Milky Way](docs/milkyway.jpg) | ![Misty Hills](docs/hills.jpg) |

## Download and set up

You need a 64-bit PC with Windows 11. Windows 10 may work but has not been tested. There is nothing else to install.

1. On this page, click the green **Code** button, then **Download ZIP**.
2. Right-click the ZIP file, choose **Extract All**, and pick a folder where it can stay, such as `Documents\Wallpapers`. Don't use `Program Files`, because the app saves its settings in its own folder.
3. Open the extracted folder and double-click **`Wallpapers.exe`**.
4. Windows may show "Windows protected your PC", because the app isn't signed. If you trust it, click **More info**, then **Run anyway**. You can also [build it yourself](#build-it-yourself) from the source code.
5. The wallpaper appears after a few seconds. Look for the **green tree icon** in the system tray, near the clock. It may be behind the `^` arrow.
6. To start it with your PC, right-click the tree and choose **Start with Windows**.

If you move the folder later, turn **Start with Windows** off and on again.

## Using it

Right-click the green tree icon to:

- switch wallpaper
- choose the animation: **Automatic by season**, **Snow**, **Rain** or **Off**
- add your own photo
- set a city for the weather
- turn **Start with Windows** on or off
- restore your old wallpaper and exit

## Remove it

1. Right-click the tree icon and turn off **Start with Windows**.
2. Choose **Restore my old wallpaper and exit**.
3. Delete the folder.

## Customise it

After editing a file, choose **Reload settings** in the tray menu.

### config.json

The app creates this file the first time it runs.

| Setting | Meaning |
|---|---|
| `timeFormat` | Empty = same as Windows. `HH:mm` = 24-hour |
| `dateFormat` | `dddd dd.yyyy` gives "TUESDAY 29.2026" |
| `city` | Empty = no weather |
| `fahrenheit` | `true` or `false` |
| `animation` | `auto` (by month), `snow`, `rain` or `off` |
| `winterMonths` | Months with snow in `auto`, for example `[12, 1, 2]` |
| `rainyMonths` | Months with rain in `auto`, for example `[6, 7, 8, 9]` |

### Wallpapers

Each folder in `library` is one wallpaper: an image plus an optional `theme.json`.

| Setting | Meaning |
|---|---|
| `name` | Name in the menu |
| `focusX`, `focusY` | Part of the photo kept when cropping, 0 to 1 |
| `brightness`, `saturation` | 1 = unchanged |
| `fadeColor`, `fadeStart`, `fadeEnd`, `fadeStrength` | Fade to a solid colour towards the bottom. Strength 0 = off |
| `textX`, `textY` | Text position, as a fraction of the screen |
| `textSize` | Month size, as a fraction of the screen's shorter side |
| `textColor` | Text colour |
| `dots` | Optional list of colours for a dot before each line. `[]` = none |

## Privacy

The app only goes online if you set a city for the weather. The city name is then sent to [Open-Meteo](https://open-meteo.com) to get the forecast.

## Build it yourself

The app is written in C# and builds with the compiler included in Windows. Exit the app if it is running, open PowerShell in the folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

## Credits

- Forest photo: [Pexels](https://www.pexels.com/photo/7581409/), under the Pexels license
- Milky Way photo: [PxHere](https://pxhere.com/en/photo/1438039), CC0
- Misty Hills photo: [PxHere](https://pxhere.com/en/photo/1217291), CC0
- Font: Quicksand, under the [SIL Open Font License](fonts/OFL.txt)
- Weather data: [Open-Meteo](https://open-meteo.com)
