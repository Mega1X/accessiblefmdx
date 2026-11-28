# FM-DX Accessible for Windows

A screen-reader friendly Windows program for listening to and controlling [fm-dx-webserver](https://github.com/NoobishSVK/fm-dx-webserver) FM tuners.

It is one file, `FMDXAccessible.exe`. Copy it to any Windows 10 or 11 PC (64-bit) and run it. Nothing else needs installing: no Node.js, no ffmpeg, no .NET download. It uses .NET Framework 4.8, which comes with Windows.

**Download:** get `FMDXAccessible.exe` from the [latest release](https://github.com/Mega1X/accessiblefmdx/releases/latest).

## Speech

- **NVDA:** announcements are spoken through NVDA directly. The NVDA Controller Client is built into the program.
- **JAWS:** announcements go through JAWS's own interface.
- **Other screen readers, such as Narrator:** announcements are sent as standard Windows notifications.

Everything that is announced also goes into the History box, so you can read it again at your own pace.

## The main window

Tab moves through:

1. **Command:** type the same commands as the console version, for example `98.5`, `v70`, `bw 3` or `s`. Enter on an empty box repeats the last command. Up and Down go back through earlier commands.
2. **Read-only fields:** Frequency, Station, RadioText, Now playing, Transmitter, Signal and Server.
3. **Controls:** Volume slider, Play button, Antenna, Bandwidth and AGC lists, and iMS, EQ and Forced stereo tick boxes.
4. **History:** everything that was said, in order.

Alt plus a letter jumps to a control:

| Key | Control |
| --- | --- |
| Alt+C | Command |
| Alt+V | Volume |
| Alt+P | Play or stop |
| Alt+N | Antenna |
| Alt+B | Bandwidth |
| Alt+G | AGC |
| Alt+M | iMS |
| Alt+E | EQ |
| Alt+S | Forced stereo |
| Alt+Y | History |

Every action is also in the menu bar. Press Alt or F10 to reach it. The menus are File, Tuning, Listening, Information, Tuner, Announcements and Help.

## Main shortcut keys

| Keys | Action |
| --- | --- |
| Ctrl+O | Choose a server |
| Ctrl+Shift+O | Connect to an address |
| Ctrl+F | Type a frequency |
| Alt+Page Up / Alt+Page Down | Tune up or down 0.1 MHz |
| Alt+Shift+Page Up / Alt+Shift+Page Down | Tune up or down 0.01 MHz |
| Ctrl+Page Up / Ctrl+Page Down | Tune up or down 1 MHz |
| Ctrl+R | Re-tune |
| Ctrl+P | Play or stop |
| Ctrl+Plus / Ctrl+Minus | Volume up or down 5 |
| Ctrl+Shift+V | Type a volume |
| Ctrl+M | Mute |
| Ctrl+L | Audio level |
| Ctrl+1 to Ctrl+7 | Status, station name, RadioText, transmitter, signal, all RDS, server information |
| Ctrl+W | Signal watch |
| Ctrl+I | iMS on or off |
| Ctrl+E | EQ on or off |
| Ctrl+T | Forced stereo on or off |
| Ctrl+Y | Next antenna |
| Ctrl+U | Next signal unit |
| Ctrl+K | Raw tuner command |
| Ctrl+Shift+A | All announcements off, or back on |
| F1 | Typed commands |
| Ctrl+Q | Exit |

Help, Keyboard shortcuts lists every shortcut.

## Global shortcuts

Global shortcuts work while you are in another program. They are off at first; turn them on in the File menu.

| Keys | Action |
| --- | --- |
| Ctrl+Alt+P | Play or stop |
| Ctrl+Alt+S | Status |
| Ctrl+Alt+T | RadioText |
| Ctrl+Alt+Page Up / Ctrl+Alt+Page Down | Tune up or down 0.1 MHz |
| Ctrl+Alt+Home / Ctrl+Alt+End | Volume up or down |
| Ctrl+Alt+F | Bring the window to the front |

## Starting options

```
FMDXAccessible.exe --url host:8080   connect straight to a server
FMDXAccessible.exe --auto-play       start audio as soon as it connects
FMDXAccessible.exe --no-resume       open the server list instead of reconnecting
FMDXAccessible.exe --quiet           start with announcements off
FMDXAccessible.exe --debug           write connection details to the history
```

## Settings

Settings are saved in `%APPDATA%\FM-DX Accessible\settings.json`. On the first run, the last server and the signal unit are taken from the console version's `.fm-dx-console.json`, if there is one.

## Building

1. Install the .NET SDK, version 8 or later.
2. Run:

   ```
   dotnet build -c Release
   ```

   The program is `bin\Release\net48\FMDXAccessible.exe`. The NAudio and NVDA libraries are stored inside it.

To compare the RDS decoder with the original fm-dx-console decoder on recorded data:

```
FMDXAccessible.exe --selftest rds out.json <folder with rds.json>
```

## Credits and licence

- **fm-dx-console:** the connection handling, RDS decoder and tuner-information code are ported from [fm-dx-console](https://github.com/bkram/fm-dx-console) by bkram.
- **NAudio:** audio playback (MIT licence).
- **NVDA Controller Client:** speech through NVDA, by NV Access (LGPL 2.1). Its licence is in `native/`.

This program was developed by Hassan Singer with Claude, an AI assistant made by Anthropic.

This program is free software under the GNU General Public License, version 3. See [LICENSE](LICENSE).

It is provided as is, without warranty of any kind. You use it at your own risk.
