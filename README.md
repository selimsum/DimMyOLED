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

- **Two-Stage mode:** after a short linger delay the screen dims to a normal level (default 70%). After a few minutes it goes to deep blackout (default 98%).
- **Progressive mode:** the screen dims smoothly from 0% to 100% over a configurable time.
- **Instant wake** when the cursor enters the monitor or a window on it gets keyboard focus.
- **Fullscreen/video bypass** keeps the screen bright while something is playing fullscreen on it.
- **Keep taskbar undimmed** option.
- **Pause** from the tray menu, and **Start with Windows** option.
- Settings are applied live and stored in `%APPDATA%\DimMyOLED\settings.json`.

## Known limitations

- **Monitor auto-detection uses EDID and panel heuristics.** It checks display names, panel part numbers (`ATNA*`), known OLED monitor/TV model signatures, and CTA-861 HDR true-black luminance metadata. If an unrecognized panel isn't detected automatically, pick it manually in Settings (or run `DimMyOLED --list-monitors` / click **Copy Info** in Settings to inspect its EDID details).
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

Launching the exe again while it is running opens the existing instance's Settings window. Use `--minimized` to start hidden in the tray.

## License

[MIT](LICENSE). No warranty of any kind.
