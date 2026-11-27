# DimMyOLED

A tiny Windows tray utility that dims an **idle OLED monitor** to reduce burn-in risk, so you can keep working on another screen.

> [!WARNING]
> **This app was written by AI, for my personal needs.**
> I built it with an AI coding assistant to solve one specific problem on my own setup. I have not audited every line, and it has only been tested on my hardware. Expect rough edges and hardcoded assumptions. It is provided as-is, with no warranty and no support promise. Use it at your own risk, and feel free to fork it and adapt it.

## My use case

I use a laptop with an OLED panel as a secondary display next to a main monitor. Most of the day I work on the main monitor, and the OLED screen sits idle showing static content such as a chat window or a dashboard. Static content is the worst case for burn-in.

I wanted something that:

- dims or blacks out the OLED automatically when I'm not using it,
- brings it back instantly when I move the cursor onto it or Alt+Tab to a window on it,
- stays out of the way during fullscreen video,
- uses almost no CPU or RAM,
- doesn't depend on DDC/CI hardware brightness control, which many panels don't support.

## How it works

DimMyOLED draws a click-through, non-activating black overlay window over the target monitor and fades its opacity. The overlay never takes focus or intercepts mouse input.

- **OLED auto-detection & display pinning:** scores connected displays using Registry EDID metadata and DisplayConfig signals—explicit OLED keywords (`OLED`, `QD-OLED`, `AMOLED`, `WOLED`, `POLED`), laptop AMOLED panel IDs (`ATNA*`), known OLED monitor/TV signatures, and CTA-861 HDR true-black luminance (`<= 0.01` nits)—without WMI or DXGI overhead.
- **Reliable manual selection:** pins a chosen display by `DevicePath` and EDID serial (so identical dual monitors stay distinct and survive port/dock changes), and pauses in standby if a pinned display is disconnected instead of dimming another screen.
- **Built-in diagnostics:** Settings shows why the target display was picked alongside **Identify** and **Copy Info** (copies EDID/detection details without serial numbers).
- **Two-Stage mode:** after a short linger delay the screen dims to a normal level (default 70%). After a few minutes it goes to deep blackout (default 98%).
- **Progressive mode:** the screen dims smoothly from 0% to 100% over a configurable time.
- **Instant wake** when the cursor enters the monitor or a window on it gets keyboard focus.
- **Fullscreen/video bypass** keeps the screen bright while something is playing fullscreen on it.
- **Keep taskbar undimmed** option.
- **Pause** from the tray menu, and **Start with Windows** option.
- Settings are applied live and stored in `%APPDATA%\DimMyOLED\settings.json`.

## Known limitations

- **No universal OS `IsOled` flag on Windows:** brand-new or unlisted OLED panels that don't include `"OLED"` in their EDID name or advertise CTA-861 HDR true-black luminance may fall back to the secondary display. Pick your OLED manually in Settings, or use **Copy Info** / `--list-monitors` to inspect its EDID details.
- Windows only (.NET 8, Windows Forms, Win32 APIs).
- A software overlay does not change the panel's real brightness. It only blacks out pixels, which is what matters for OLED burn-in. It does not protect against burn-in from content you are actively viewing.
- No installer, no auto-update.

## Requirements

- Windows 10 or 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build (or the .NET 8 Desktop Runtime to run a framework-dependent build)

## Build and run

```powershell
git clone <your-repo-url>
cd DimMyOLED
dotnet run -c Release
```

To produce a standalone executable:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

Launching the exe again while it is running opens the existing instance's Settings window. Available CLI flags:

- `--minimized` — start hidden in the system tray.
- `--list-monitors` — print detected displays, EDID/HDR metadata, and OLED match confidence (without raw serial numbers).
- `--self-test` — run built-in overlay, layout, EDID, and detection verification checks.

## License

[MIT](LICENSE). No warranty of any kind.
