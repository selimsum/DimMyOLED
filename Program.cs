using System.Reflection;

namespace DimMyOLED;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\DimMyOLED_SingleInstance";
    private const string ShowSettingsEventName = @"Local\DimMyOLED_ShowSettings";

    internal static string AppVersion { get; } = ResolveAppVersion();

    private static string ResolveAppVersion()
    {
        var assembly = typeof(Program).Assembly;
        string? infoVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int plusIndex = infoVersion.IndexOf('+');
            string clean = plusIndex >= 0 ? infoVersion[..plusIndex] : infoVersion;
            if (!string.IsNullOrWhiteSpace(clean))
            {
                return $"v{clean}";
            }
        }

        Version? version = assembly.GetName().Version;
        return version is not null
            ? $"v{version.Major}.{version.Minor}.{version.Build}"
            : "v1.0.0";
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Any(a => string.Equals(a, "--list-monitors", StringComparison.OrdinalIgnoreCase)))
        {
            if (!Console.IsOutputRedirected)
            {
                NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS);
            }

            return RunListMonitors();
        }

        if (args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            if (!Console.IsOutputRedirected)
            {
                NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS);
            }

            return RunSelfTest();
        }

        using var singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowSettingsEventName);
                existingEvent.Set();
            }
            catch
            {
                // Ignore if the existing instance hasn't created the event or is exiting.
            }
            return 0;
        }

        bool startMinimized = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        using var showSettingsEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            ShowSettingsEventName);

        AppSettings settings = AppSettings.Load();
        using var controller = new DimmingController(settings);
        using var trayContext = new TrayApplicationContext(
            controller,
            showSettingsEvent,
            openSettingsOnStartup: !startMinimized);
        Application.Run(trayContext);
        return 0;
    }

    private static int RunListMonitors()
    {
        AppSettings settings = AppSettings.Load();
        List<MonitorInfo> monitors = MonitorDetector.GetMonitors();
        TargetResolutionResult resolution = MonitorDetector.ResolveTarget(settings, monitors);
        Console.WriteLine(MonitorDetector.FormatDiagnosticsReport(monitors, resolution));
        return 0;
    }

    private static int RunSelfTest()
    {
        try
        {
            var settings = new AppSettings();
            List<MonitorInfo> monitors = MonitorDetector.GetMonitors();
            Console.WriteLine($"Detected {monitors.Count} monitor(s):");
            foreach (MonitorInfo m in monitors)
            {
                string minLumText = m.HdrMinLuminanceNits.HasValue
                    ? $"{m.HdrMinLuminanceNits.Value:0.000#}"
                    : "n/a";
                Console.WriteLine(
                    $"  Device={m.DeviceName} | HwId={m.HardwareId} | Friendly={m.FriendlyName} | " +
                    $"EdidPanel={m.EdidPanelText} | Internal={m.IsInternalPanel} | HdrMinNits={minLumText} | " +
                    $"Confidence={m.OledConfidence} ({m.OledMatchReason}) | Primary={m.IsPrimary} | " +
                    $"Bounds=({m.Bounds.Left},{m.Bounds.Top},{m.Bounds.Right},{m.Bounds.Bottom}) " +
                    $"[{m.Bounds.Width}x{m.Bounds.Height}] | WorkArea=({m.WorkArea.Left},{m.WorkArea.Top},{m.WorkArea.Right},{m.WorkArea.Bottom})");
            }

            TargetResolutionResult resolution = MonitorDetector.ResolveTarget(settings, monitors);
            MonitorInfo? target = resolution.Monitor;
            if (target is null)
            {
                Console.Error.WriteLine("SELF-TEST FAIL: No target monitor resolved.");
                return 1;
            }

            Console.WriteLine(
                $"Resolved target: {target.ShortName} ({target.DeviceName}) | HwId={target.HardwareId} | " +
                $"Selection={resolution.SelectionKind} | Confidence={resolution.Confidence} | Reason={resolution.Reason} | " +
                $"Bounds=({target.Bounds.Left},{target.Bounds.Top},{target.Bounds.Right},{target.Bounds.Bottom}) [{target.Bounds.Width}x{target.Bounds.Height}]");

            using var overlay = new OledOverlayWindow(target);
            Console.WriteLine($"Overlay HWND=0x{overlay.Handle.ToInt64():X} | InitialVisible={overlay.IsVisible}");

            // Step 1: Normal dim 70% (alpha 178)
            overlay.SetAlpha(178);
            bool vis178 = overlay.IsVisible;
            if (!vis178 || overlay.CurrentAlpha != 178)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected visible with alpha 178, got Visible={vis178}, Alpha={overlay.CurrentAlpha}.");
                return 3;
            }
            Console.WriteLine($"Alpha=178 (70%): Visible={vis178}, CurrentAlpha={overlay.CurrentAlpha}");

            // Step 2: Taskbar cutout enable & disable
            overlay.UpdateRegion(target, taskbarCutoutEnabled: true);
            Console.WriteLine("Taskbar cutout region applied cleanly.");
            overlay.UpdateRegion(target, taskbarCutoutEnabled: false);
            Console.WriteLine("Taskbar cutout region cleared cleanly.");

            // Step 3: Deep blackout 98% (alpha 250) & Full blackout 100% (alpha 255)
            overlay.SetAlpha(250);
            bool vis250 = overlay.IsVisible;
            if (!vis250 || overlay.CurrentAlpha != 250)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected visible with alpha 250, got Visible={vis250}, Alpha={overlay.CurrentAlpha}.");
                return 4;
            }
            Console.WriteLine($"Alpha=250 (98%): Visible={vis250}, CurrentAlpha={overlay.CurrentAlpha}");

            overlay.SetAlpha(255);
            bool vis255 = overlay.IsVisible;
            if (!vis255 || overlay.CurrentAlpha != 255)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected visible with alpha 255, got Visible={vis255}, Alpha={overlay.CurrentAlpha}.");
                return 31;
            }
            Console.WriteLine($"Alpha=255 (100%): Visible={vis255}, CurrentAlpha={overlay.CurrentAlpha}");

            // Step 4: Fade back to 0% -> must hide via SW_HIDE
            overlay.SetAlpha(0);
            bool vis0 = overlay.IsVisible;
            if (vis0 || overlay.CurrentAlpha != 0)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected hidden at alpha 0, got Visible={vis0}, Alpha={overlay.CurrentAlpha}.");
                return 5;
            }
            Console.WriteLine($"Alpha=0 (0%): Visible={vis0} (SW_HIDE verified), CurrentAlpha={overlay.CurrentAlpha}");

            // Step 5: Verify EvaluateIdleDimming window-open deferral & countdown reset semantics
            DateTime t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            DateTime t10m = t0.AddMinutes(10);
            var openWindowPastTimeout = DimmingController.EvaluateIdleDimming(
                nowUtc: t10m,
                lastActiveUtc: t0,
                blackoutCountdownStartUtc: t0,
                lingerDelaySeconds: 1.5,
                deepBlackoutEnabled: true,
                deepBlackoutTimeoutMinutes: 3,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: true);
            if (openWindowPastTimeout.State != DimmingState.NormalDim ||
                !openWindowPastTimeout.BlackoutDeferred ||
                openWindowPastTimeout.NextBlackoutCountdownStartUtc != t10m)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected NormalDim deferred with reset countdown at t10m, got {openWindowPastTimeout}.");
                return 18;
            }

            DateTime t10m1s = t10m.AddSeconds(1);
            var justClosed = DimmingController.EvaluateIdleDimming(
                nowUtc: t10m1s,
                lastActiveUtc: t0,
                blackoutCountdownStartUtc: openWindowPastTimeout.NextBlackoutCountdownStartUtc,
                lingerDelaySeconds: 1.5,
                deepBlackoutEnabled: true,
                deepBlackoutTimeoutMinutes: 3,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: false);
            if (justClosed.State != DimmingState.NormalDim || justClosed.BlackoutDeferred)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected NormalDim (not immediate blackout) right after last window closed, got {justClosed}.");
                return 19;
            }

            DateTime t12m59s = t10m.AddMinutes(3).AddSeconds(-1);
            var beforeCountdownEnd = DimmingController.EvaluateIdleDimming(
                nowUtc: t12m59s,
                lastActiveUtc: t0,
                blackoutCountdownStartUtc: justClosed.NextBlackoutCountdownStartUtc,
                lingerDelaySeconds: 1.5,
                deepBlackoutEnabled: true,
                deepBlackoutTimeoutMinutes: 3,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: false);
            if (beforeCountdownEnd.State != DimmingState.NormalDim)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected NormalDim at 2m59s after window closed, got {beforeCountdownEnd}.");
                return 20;
            }

            DateTime t13m = t10m.AddMinutes(3);
            var afterCountdownEnd = DimmingController.EvaluateIdleDimming(
                nowUtc: t13m,
                lastActiveUtc: t0,
                blackoutCountdownStartUtc: beforeCountdownEnd.NextBlackoutCountdownStartUtc,
                lingerDelaySeconds: 1.5,
                deepBlackoutEnabled: true,
                deepBlackoutTimeoutMinutes: 3,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: false);
            if (afterCountdownEnd.State != DimmingState.DeepBlackout || afterCountdownEnd.BlackoutDeferred)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected DeepBlackout at 3m00s after window closed, got {afterCountdownEnd}.");
                return 21;
            }

            DateTime t14m = t10m.AddMinutes(4);
            var reopenedWhileBlackout = DimmingController.EvaluateIdleDimming(
                nowUtc: t14m,
                lastActiveUtc: t0,
                blackoutCountdownStartUtc: afterCountdownEnd.NextBlackoutCountdownStartUtc,
                lingerDelaySeconds: 1.5,
                deepBlackoutEnabled: true,
                deepBlackoutTimeoutMinutes: 3,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: true);
            if (reopenedWhileBlackout.State != DimmingState.NormalDim ||
                !reopenedWhileBlackout.BlackoutDeferred ||
                reopenedWhileBlackout.NextBlackoutCountdownStartUtc != t14m)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected return to NormalDim with reset countdown when window reopened during blackout, got {reopenedWhileBlackout}.");
                return 22;
            }

            var skipDisabled = DimmingController.EvaluateIdleDimming(
                nowUtc: t0.AddMinutes(3),
                lastActiveUtc: t0,
                blackoutCountdownStartUtc: t0,
                lingerDelaySeconds: 1.5,
                deepBlackoutEnabled: true,
                deepBlackoutTimeoutMinutes: 3,
                skipBlackoutWhenWindowOpen: false,
                hasOpenWindowOnTarget: true);
            if (skipDisabled.State != DimmingState.DeepBlackout || skipDisabled.BlackoutDeferred)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected DeepBlackout when SkipBlackoutWhenWindowOpen=false, got {skipDisabled}.");
                return 23;
            }
            Console.WriteLine("EvaluateIdleDimming window-open deferral and countdown reset verified.");

            // Step 5b: Verify IsFullscreenWindow distinguishes maximized desktop windows from fullscreen apps
            var oledBounds = new NativeMethods.RECT { Left = 3840, Top = 834, Right = 5760, Bottom = 2034 };
            var maximizedRect = new NativeMethods.RECT { Left = 3832, Top = 826, Right = 5768, Bottom = 2042 };
            uint standardChromeStyle = NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME;

            if (DimmingController.IsFullscreenWindow("Chrome_WidgetWin_1", standardChromeStyle, 0, isZoomed: true, maximizedRect, oledBounds))
            {
                Console.Error.WriteLine("SELF-TEST FAIL: Maximized Chrome window should not trigger fullscreen bypass.");
                return 25;
            }
            if (DimmingController.IsFullscreenWindow("ApplicationFrameWindow", standardChromeStyle, 0, isZoomed: true, oledBounds, oledBounds))
            {
                Console.Error.WriteLine("SELF-TEST FAIL: Maximized UWP ApplicationFrameWindow should not trigger fullscreen bypass.");
                return 26;
            }
            if (!DimmingController.IsFullscreenWindow("mpv", NativeMethods.WS_POPUP, 0, isZoomed: false, oledBounds, oledBounds))
            {
                Console.Error.WriteLine("SELF-TEST FAIL: True fullscreen WS_POPUP window should trigger fullscreen bypass.");
                return 27;
            }
            if (!DimmingController.IsFullscreenWindow("WindowsForms10.Window.8.app.0", NativeMethods.WS_POPUP, 0, isZoomed: true, oledBounds, oledBounds))
            {
                Console.Error.WriteLine("SELF-TEST FAIL: Borderless maximized WS_POPUP fullscreen window should trigger fullscreen bypass.");
                return 28;
            }
            if (!DimmingController.IsFullscreenWindow("ApplicationFrameWindow", standardChromeStyle, 0, isZoomed: false, oledBounds, oledBounds))
            {
                Console.Error.WriteLine("SELF-TEST FAIL: True fullscreen UWP ApplicationFrameWindow (isZoomed=false) should trigger fullscreen bypass.");
                return 29;
            }
            if (DimmingController.IsFullscreenWindow("HelperOverlay", NativeMethods.WS_POPUP, NativeMethods.WS_EX_TOOLWINDOW, isZoomed: false, oledBounds, oledBounds) ||
                DimmingController.IsFullscreenWindow("ClickThroughOverlay", NativeMethods.WS_POPUP, NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT, isZoomed: false, oledBounds, oledBounds))
            {
                Console.Error.WriteLine("SELF-TEST FAIL: ToolWindow or click-through overlay should not trigger fullscreen bypass.");
                return 30;
            }
            Console.WriteLine("IsFullscreenWindow maximized vs fullscreen classification verified.");

            // Step 5c: Verify EvaluateProgressiveDimming curve and AppSettings round-trip
            var progLinger = DimmingController.EvaluateProgressiveDimming(
                nowUtc: t0.AddSeconds(0.5),
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 60);
            if (progLinger.State != DimmingState.Lingering || progLinger.TargetAlpha != 0)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected Lingering alpha 0 at 0.5s, got {progLinger}.");
                return 32;
            }

            var progStart = DimmingController.EvaluateProgressiveDimming(
                nowUtc: t0.AddSeconds(1.5),
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 60);
            if (progStart.State != DimmingState.ProgressiveDim || progStart.TargetAlpha != 0)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim alpha 0 at ramp start, got {progStart}.");
                return 33;
            }

            var progMid = DimmingController.EvaluateProgressiveDimming(
                nowUtc: t0.AddSeconds(1.5 + 30.0),
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 60);
            if (progMid.State != DimmingState.ProgressiveDim || progMid.TargetAlpha != 128)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim alpha 128 at midpoint, got {progMid}.");
                return 34;
            }

            var progNearEnd = DimmingController.EvaluateProgressiveDimming(
                nowUtc: t0.AddSeconds(1.5 + 59.0),
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 60);
            if (progNearEnd.State != DimmingState.ProgressiveDim || progNearEnd.TargetAlpha >= 255)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim alpha < 255 at 59s, got {progNearEnd}.");
                return 35;
            }

            var progDone = DimmingController.EvaluateProgressiveDimming(
                nowUtc: t0.AddSeconds(1.5 + 60.0),
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 60);
            if (progDone.State != DimmingState.DeepBlackout || progDone.TargetAlpha != 255)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected DeepBlackout alpha 255 at 60s, got {progDone}.");
                return 36;
            }

            var progPast = DimmingController.EvaluateProgressiveDimming(
                nowUtc: t0.AddSeconds(1.5 + 120.0),
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 60);
            if (progPast.State != DimmingState.DeepBlackout || progPast.TargetAlpha != 255)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected DeepBlackout alpha 255 past completion, got {progPast}.");
                return 37;
            }

            // Window-open deferral in Progressive mode: caps at NormalDimPercent (70% -> alpha 179) and resumes when closed
            var progOpenBeforeCap = DimmingController.EvaluateProgressiveDimming(
                nowUtc: t0.AddSeconds(1.5 + 30.0),
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 100,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: true,
                normalDimPercent: 70);
            if (progOpenBeforeCap.State != DimmingState.ProgressiveDim ||
                progOpenBeforeCap.BlackoutDeferred ||
                progOpenBeforeCap.TargetAlpha != 76)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim alpha 76 before cap while window open, got {progOpenBeforeCap}.");
                return 50;
            }

            DateTime tProgCap = t0.AddSeconds(1.5 + 90.0);
            var progOpenAtCap = DimmingController.EvaluateProgressiveDimming(
                nowUtc: tProgCap,
                lastActiveUtc: t0,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 100,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: true,
                normalDimPercent: 70);
            if (progOpenAtCap.State != DimmingState.ProgressiveDim ||
                !progOpenAtCap.BlackoutDeferred ||
                progOpenAtCap.TargetAlpha != 178)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim capped at alpha 178 with BlackoutDeferred=true, got {progOpenAtCap}.");
                return 51;
            }

            DateTime tProgStillOpen = tProgCap.AddMinutes(5);
            var progStillOpen = DimmingController.EvaluateProgressiveDimming(
                nowUtc: tProgStillOpen,
                lastActiveUtc: progOpenAtCap.NextAnchorUtc,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 100,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: true,
                normalDimPercent: 70);
            if (progStillOpen.State != DimmingState.ProgressiveDim ||
                !progStillOpen.BlackoutDeferred ||
                progStillOpen.TargetAlpha != 178)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim to stay capped at 178 while window remains open, got {progStillOpen}.");
                return 52;
            }

            var progWindowClosedJustNow = DimmingController.EvaluateProgressiveDimming(
                nowUtc: tProgStillOpen.AddSeconds(1),
                lastActiveUtc: progStillOpen.NextAnchorUtc,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 100,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: false,
                normalDimPercent: 70);
            if (progWindowClosedJustNow.State != DimmingState.ProgressiveDim ||
                progWindowClosedJustNow.BlackoutDeferred ||
                progWindowClosedJustNow.TargetAlpha >= 255)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim to resume ramp (not immediate blackout) right after window closes, got {progWindowClosedJustNow}.");
                return 53;
            }

            var progWindowClosedFinished = DimmingController.EvaluateProgressiveDimming(
                nowUtc: tProgStillOpen.AddSeconds(30),
                lastActiveUtc: progStillOpen.NextAnchorUtc,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 100,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: false,
                normalDimPercent: 70);
            if (progWindowClosedFinished.State != DimmingState.DeepBlackout ||
                progWindowClosedFinished.BlackoutDeferred ||
                progWindowClosedFinished.TargetAlpha != 255)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected DeepBlackout alpha 255 after remaining ramp completes, got {progWindowClosedFinished}.");
                return 54;
            }

            var progReopenedDuringBlackout = DimmingController.EvaluateProgressiveDimming(
                nowUtc: tProgStillOpen.AddSeconds(40),
                lastActiveUtc: progWindowClosedFinished.NextAnchorUtc,
                lingerDelaySeconds: 1.5,
                progressiveDurationSeconds: 100,
                skipBlackoutWhenWindowOpen: true,
                hasOpenWindowOnTarget: true,
                normalDimPercent: 70);
            if (progReopenedDuringBlackout.State != DimmingState.ProgressiveDim ||
                !progReopenedDuringBlackout.BlackoutDeferred ||
                progReopenedDuringBlackout.TargetAlpha != 178)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDim to lift back to 178 when window reopens during blackout, got {progReopenedDuringBlackout}.");
                return 55;
            }

            var roundTripSource = new AppSettings
            {
                DimmingMode = DimmingMode.ProgressiveBlackout,
                ProgressiveDurationSeconds = 2, // should clamp to 5
                ThemeMode = (AppThemeMode)99 // invalid enum should clamp to System
            };
            roundTripSource.Clamp();
            if (roundTripSource.ProgressiveDurationSeconds != 5)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected ProgressiveDurationSeconds clamped to 5, got {roundTripSource.ProgressiveDurationSeconds}.");
                return 38;
            }
            if (roundTripSource.ThemeMode != AppThemeMode.System)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected invalid ThemeMode clamped to System, got {roundTripSource.ThemeMode}.");
                return 46;
            }
            if (AppSettings.CreateDefaults().ThemeMode != AppThemeMode.System)
            {
                Console.Error.WriteLine("SELF-TEST FAIL: Expected default ThemeMode to be System.");
                return 47;
            }

            roundTripSource.ThemeMode = AppThemeMode.Light;
            string serialized = System.Text.Json.JsonSerializer.Serialize(roundTripSource);
            var deserialized = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(serialized);
            if (deserialized is null ||
                deserialized.DimmingMode != DimmingMode.ProgressiveBlackout ||
                deserialized.ProgressiveDurationSeconds != 5 ||
                deserialized.ThemeMode != AppThemeMode.Light)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: AppSettings JSON round-trip failed for ProgressiveBlackout/ThemeMode.");
                return 39;
            }

            roundTripSource.ThemeMode = AppThemeMode.Dark;
            var deserializedDark = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
                System.Text.Json.JsonSerializer.Serialize(roundTripSource));
            if (deserializedDark is null || deserializedDark.ThemeMode != AppThemeMode.Dark)
            {
                Console.Error.WriteLine("SELF-TEST FAIL: AppSettings JSON round-trip failed for ThemeMode.Dark.");
                return 48;
            }
            if (ThemeManager.GetPalette(AppThemeMode.Light).IsDark || !ThemeManager.GetPalette(AppThemeMode.Dark).IsDark)
            {
                Console.Error.WriteLine("SELF-TEST FAIL: ThemeManager palette resolution mismatch.");
                return 49;
            }
            Console.WriteLine("EvaluateProgressiveDimming curve, ThemeMode defaults/clamping, and AppSettings round-trip verified.");

            // Step 6: Verify DimmingController, TrayApplicationContext, and SettingsForm layout, sync, and controls at current DPI
            settings.LingerDelaySeconds = 45.0;
            using (var controller = new DimmingController(settings))
            using (var tray = new TrayApplicationContext(controller))
            using (var form = new SettingsForm(controller))
            {
                form.CreateControl();
                form.PerformLayout();
                Control root = form.Controls[0];
                Size pref = root.GetPreferredSize(new Size(form.ClientSize.Width, 0));
                Console.WriteLine($"SettingsForm DPI={form.DeviceDpi} | ClientSize={form.ClientSize.Width}x{form.ClientSize.Height} | RootPreferred={pref.Width}x{pref.Height}");
                if (pref.Height > form.ClientSize.Height)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: SettingsForm content height ({pref.Height}) exceeds ClientSize.Height ({form.ClientSize.Height}).");
                    return 6;
                }
                if (pref.Width > form.ClientSize.Width)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: SettingsForm content width ({pref.Width}) exceeds ClientSize.Width ({form.ClientSize.Width}).");
                    return 7;
                }
                if (form.CancelButton is null)
                {
                    Console.Error.WriteLine("SELF-TEST FAIL: SettingsForm.CancelButton is null (Esc dismiss missing).");
                    return 8;
                }
                if (!tray.IsRootCheckMarginEnabled)
                {
                    Console.Error.WriteLine("SELF-TEST FAIL: Tray root menu ShowCheckMargin is false.");
                    return 9;
                }
                if (!tray.VerifyMenuLayout(out string menuLayoutError))
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: {menuLayoutError}");
                    return 58;
                }
                if (Math.Abs(form.DisplayedLingerSeconds - 45.0) > 0.01)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Expected LingerDelaySeconds=45.0 in SettingsForm, got {form.DisplayedLingerSeconds}.");
                    return 10;
                }
                if (!string.Equals(form.DisplayedLingerText, "45.0s", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Expected DisplayedLingerText='45.0s', got '{form.DisplayedLingerText}'.");
                    return 14;
                }

                int maxButtonHeight = (int)Math.Ceiling(form.Font.Height * 2.3);
                Label? behaviorHeader = null;
                foreach (Control c in EnumerateDescendants(form))
                {
                    if (c is Button btn && btn.Visible && btn.Height > maxButtonHeight)
                    {
                        Console.Error.WriteLine($"SELF-TEST FAIL: Button '{btn.Text}' height ({btn.Height}) exceeds max ({maxButtonHeight}) at DPI {form.DeviceDpi}.");
                        return 15;
                    }
                    if (c is ComboBox combo && combo.Visible && combo.Parent is not null && combo.Bottom > combo.Parent.ClientSize.Height)
                    {
                        Console.Error.WriteLine($"SELF-TEST FAIL: ComboBox '{combo.AccessibleName}' bottom ({combo.Bottom}) exceeds parent height ({combo.Parent.ClientSize.Height}).");
                        return 57;
                    }
                    if (c is Label lbl && string.Equals(lbl.Text, "Behavior & Startup", StringComparison.Ordinal))
                    {
                        behaviorHeader = lbl;
                    }
                }
                if (behaviorHeader is null || behaviorHeader.UseMnemonic)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: 'Behavior & Startup' header missing or UseMnemonic=true.");
                    return 16;
                }

                foreach (Control card in root.Controls)
                {
                    if (card is not Panel)
                    {
                        continue;
                    }

                    int maxAllowedBottom = card.ClientSize.Height - card.Padding.Bottom + 2;
                    foreach (Control leaf in EnumerateLeafControlsInCard(card))
                    {
                        if (!leaf.Visible)
                        {
                            continue;
                        }

                        int bottomInCard = GetControlBottomRelativeTo(leaf, card);
                        if (bottomInCard > maxAllowedBottom)
                        {
                            Console.Error.WriteLine($"SELF-TEST FAIL: Control '{leaf.GetType().Name}/{leaf.Text}' bottom ({bottomInCard}) exceeds card inner bottom ({maxAllowedBottom}).");
                            return 17;
                        }
                    }
                }

                if (!form.DisplayedSkipBlackoutWhenWindowOpen)
                {
                    Console.Error.WriteLine("SELF-TEST FAIL: Expected DisplayedSkipBlackoutWhenWindowOpen=true by default.");
                    return 24;
                }

                AppSettings updated = controller.Settings.Clone();
                updated.NormalDimPercent = 65;
                updated.SkipBlackoutWhenWindowOpen = false;
                updated.DeepBlackoutEnabled = false;
                controller.UpdateSettings(updated, persist: false, deferDiskSave: false);
                Application.DoEvents();

                if (form.DisplayedNormalDimPercent != 65 ||
                    form.DisplayedSkipBlackoutWhenWindowOpen ||
                    form.IsBlackoutDetailsVisible)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: SettingsForm did not sync with controller update (Dim={form.DisplayedNormalDimPercent}, SkipBlackout={form.DisplayedSkipBlackoutWhenWindowOpen}, BlackoutVisible={form.IsBlackoutDetailsVisible}).");
                    return 11;
                }

                Size collapsedPref = root.GetPreferredSize(new Size(form.ClientSize.Width, 0));
                Console.WriteLine($"Collapsed SettingsForm ClientSize={form.ClientSize.Width}x{form.ClientSize.Height} | RootPreferred={collapsedPref.Width}x{collapsedPref.Height}");
                if (collapsedPref.Height > form.ClientSize.Height || collapsedPref.Width > form.ClientSize.Width)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Collapsed SettingsForm overflowed ({collapsedPref.Width}x{collapsedPref.Height} > {form.ClientSize.Width}x{form.ClientSize.Height}).");
                    return 12;
                }
                if (collapsedPref.Height >= pref.Height)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Expected collapsed height ({collapsedPref.Height}) < expanded height ({pref.Height}).");
                    return 13;
                }

                // Switch to ProgressiveBlackout mode and verify layout, controls, and sync
                AppSettings progressiveSettings = controller.Settings.Clone();
                progressiveSettings.DimmingMode = DimmingMode.ProgressiveBlackout;
                progressiveSettings.ProgressiveDurationSeconds = 95;
                controller.UpdateSettings(progressiveSettings, persist: false, deferDiskSave: false);
                Application.DoEvents();

                if (form.DisplayedDimmingMode != DimmingMode.ProgressiveBlackout ||
                    form.DisplayedProgressiveDurationSeconds != 95 ||
                    !form.IsProgressivePanelVisible ||
                    form.IsTwoStagePanelVisible)
                {
                    Console.Error.WriteLine(
                        $"SELF-TEST FAIL: SettingsForm did not sync ProgressiveBlackout mode " +
                        $"(Mode={form.DisplayedDimmingMode}, Dur={form.DisplayedProgressiveDurationSeconds}, " +
                        $"ProgVis={form.IsProgressivePanelVisible}, TwoStageVis={form.IsTwoStagePanelVisible}).");
                    return 40;
                }

                Size progPref = root.GetPreferredSize(new Size(form.ClientSize.Width, 0));
                Console.WriteLine($"Progressive SettingsForm ClientSize={form.ClientSize.Width}x{form.ClientSize.Height} | RootPreferred={progPref.Width}x{progPref.Height}");
                if (progPref.Height > form.ClientSize.Height || progPref.Width > form.ClientSize.Width)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Progressive SettingsForm overflowed ({progPref.Width}x{progPref.Height} > {form.ClientSize.Width}x{form.ClientSize.Height}).");
                    return 41;
                }

                foreach (Control c in EnumerateDescendants(form))
                {
                    if (c is Button btn && btn.Visible && btn.Height > maxButtonHeight)
                    {
                        Console.Error.WriteLine($"SELF-TEST FAIL: Progressive mode button '{btn.Text}' height ({btn.Height}) exceeds max ({maxButtonHeight}).");
                        return 42;
                    }
                }

                foreach (Control card in root.Controls)
                {
                    if (card is not Panel)
                    {
                        continue;
                    }

                    int maxAllowedBottom = card.ClientSize.Height - card.Padding.Bottom + 2;
                    foreach (Control leaf in EnumerateLeafControlsInCard(card))
                    {
                        if (!leaf.Visible)
                        {
                            continue;
                        }

                        int bottomInCard = GetControlBottomRelativeTo(leaf, card);
                        if (bottomInCard > maxAllowedBottom)
                        {
                            Console.Error.WriteLine($"SELF-TEST FAIL: Progressive mode control '{leaf.GetType().Name}/{leaf.Text}' bottom ({bottomInCard}) exceeds card inner bottom ({maxAllowedBottom}).");
                            return 43;
                        }
                    }
                }

                // Switch back to TwoStage mode and verify no overflow
                AppSettings twoStageSettings = controller.Settings.Clone();
                twoStageSettings.DimmingMode = DimmingMode.TwoStage;
                controller.UpdateSettings(twoStageSettings, persist: false, deferDiskSave: false);
                Application.DoEvents();

                if (form.DisplayedDimmingMode != DimmingMode.TwoStage ||
                    !form.IsTwoStagePanelVisible ||
                    form.IsProgressivePanelVisible)
                {
                    Console.Error.WriteLine("SELF-TEST FAIL: SettingsForm did not restore TwoStage visibility.");
                    return 44;
                }

                Size restoredPref = root.GetPreferredSize(new Size(form.ClientSize.Width, 0));
                if (restoredPref.Height > form.ClientSize.Height || restoredPref.Width > form.ClientSize.Width)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Restored TwoStage SettingsForm overflowed ({restoredPref.Width}x{restoredPref.Height} > {form.ClientSize.Width}x{form.ClientSize.Height}).");
                    return 45;
                }

                // Step 7: Verify ThemeMode switching (System default -> Light -> Dark -> System)
                if (form.DisplayedThemeMode != AppThemeMode.System)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Expected initial DisplayedThemeMode=System, got {form.DisplayedThemeMode}.");
                    return 50;
                }

                foreach (AppThemeMode mode in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                {
                    AppSettings themed = controller.Settings.Clone();
                    themed.ThemeMode = mode;
                    controller.UpdateSettings(themed, persist: false, deferDiskSave: false);
                    Application.DoEvents();

                    ThemePalette expectedPalette = ThemeManager.GetPalette(mode);
                    if (form.DisplayedThemeMode != mode ||
                        form.BackColor != expectedPalette.WindowBackground ||
                        tray.IsCurrentMenuDark != expectedPalette.IsDark ||
                        tray.CurrentMenuBackColor != expectedPalette.MenuBackground)
                    {
                        Console.Error.WriteLine(
                            $"SELF-TEST FAIL: Theme switch to {mode} failed (Displayed={form.DisplayedThemeMode}, BackColor={form.BackColor}, MenuDark={tray.IsCurrentMenuDark}, MenuBg={tray.CurrentMenuBackColor}).");
                        return mode == AppThemeMode.Light ? 51 : 52;
                    }

                    Size themedPref = root.GetPreferredSize(new Size(form.ClientSize.Width, 0));
                    if (themedPref.Height > form.ClientSize.Height || themedPref.Width > form.ClientSize.Width)
                    {
                        Console.Error.WriteLine($"SELF-TEST FAIL: {mode} theme SettingsForm overflowed ({themedPref.Width}x{themedPref.Height} > {form.ClientSize.Width}x{form.ClientSize.Height}).");
                        return 53;
                    }

                    foreach (Control c in EnumerateDescendants(form))
                    {
                        if (c is Button btn && btn.Visible && btn.Height > maxButtonHeight)
                        {
                            Console.Error.WriteLine($"SELF-TEST FAIL: {mode} theme button '{btn.Text}' height ({btn.Height}) exceeds max ({maxButtonHeight}).");
                            return 54;
                        }
                    }

                    foreach (Control card in root.Controls)
                    {
                        if (card is not Panel)
                        {
                            continue;
                        }

                        int maxAllowedBottom = card.ClientSize.Height - card.Padding.Bottom + 2;
                        foreach (Control leaf in EnumerateLeafControlsInCard(card))
                        {
                            if (!leaf.Visible)
                            {
                                continue;
                            }

                            int bottomInCard = GetControlBottomRelativeTo(leaf, card);
                            if (bottomInCard > maxAllowedBottom)
                            {
                                Console.Error.WriteLine($"SELF-TEST FAIL: {mode} theme control '{leaf.GetType().Name}/{leaf.Text}' bottom ({bottomInCard}) exceeds card inner bottom ({maxAllowedBottom}).");
                                return 55;
                            }
                        }
                    }
                }

                AppSettings restoreSystem = controller.Settings.Clone();
                restoreSystem.ThemeMode = AppThemeMode.System;
                controller.UpdateSettings(restoreSystem, persist: false, deferDiskSave: false);
                Application.DoEvents();
                if (form.DisplayedThemeMode != AppThemeMode.System ||
                    form.BackColor != ThemeManager.GetPalette(AppThemeMode.System).WindowBackground)
                {
                    Console.Error.WriteLine("SELF-TEST FAIL: Restoring ThemeMode.System failed.");
                    return 56;
                }
                if (form.DisplayedVersionText != AppVersion || !form.DisplayedVersionText.StartsWith("v", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Unexpected DisplayedVersionText '{form.DisplayedVersionText}'.");
                    return 57;
                }
                if (string.IsNullOrWhiteSpace(form.DisplayedDetectionHint))
                {
                    Console.Error.WriteLine("SELF-TEST FAIL: Expected non-empty DisplayedDetectionHint.");
                    return 59;
                }
                Console.WriteLine($"ThemeMode (System/Light/Dark) switching, version ({form.DisplayedVersionText}), and layout verified.");
            }

            int detectionExitCode = RunSyntheticMonitorDetectionSelfTests();
            if (detectionExitCode != 0)
            {
                return detectionExitCode;
            }

            Console.WriteLine("SELF-TEST PASSED.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF-TEST EXCEPTION: {ex}");
            return 99;
        }
    }

    private static int RunSyntheticMonitorDetectionSelfTests()
    {
        // 1. Parse real 256-byte DEL426D EDID bytes
        byte[] delEdid =
        [
            0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x10, 0xAC, 0x6D, 0x42, 0x4C, 0x43, 0x55, 0x43,
            0x15, 0x21, 0x01, 0x04, 0xB5, 0x3C, 0x22, 0x78, 0x3A, 0xDF, 0x15, 0xAD, 0x50, 0x44, 0xAD, 0x25,
            0x0F, 0x50, 0x54, 0xA5, 0x4B, 0x00, 0xD1, 0x00, 0xD1, 0xC0, 0xB3, 0x00, 0xA9, 0x40, 0x81, 0x80,
            0x81, 0x00, 0x71, 0x4F, 0xE1, 0xC0, 0x4D, 0xD0, 0x00, 0xA0, 0xF0, 0x70, 0x3E, 0x80, 0x30, 0x20,
            0x35, 0x00, 0x55, 0x50, 0x21, 0x00, 0x00, 0x1A, 0x00, 0x00, 0x00, 0xFF, 0x00, 0x35, 0x32, 0x54,
            0x4A, 0x34, 0x50, 0x33, 0x0A, 0x20, 0x20, 0x20, 0x20, 0x20, 0x00, 0x00, 0x00, 0xFC, 0x00, 0x44,
            0x45, 0x4C, 0x4C, 0x20, 0x55, 0x32, 0x37, 0x32, 0x33, 0x51, 0x45, 0x0A, 0x00, 0x00, 0x00, 0xFD,
            0x00, 0x17, 0x56, 0x0F, 0x8C, 0x36, 0x01, 0x0A, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x01, 0x3D,
            0x02, 0x03, 0x22, 0xF1, 0x4A, 0x10, 0x1F, 0x20, 0x04, 0x13, 0x12, 0x11, 0x03, 0x02, 0x01, 0x23,
            0x09, 0x07, 0x07, 0x83, 0x01, 0x00, 0x00, 0xE3, 0x05, 0xC0, 0x00, 0xE6, 0x06, 0x05, 0x01, 0x62,
            0x62, 0x38, 0xA3, 0x66, 0x00, 0xA0, 0xF0, 0x70, 0x1F, 0x80, 0x30, 0x20, 0x35, 0x00, 0x55, 0x50,
            0x21, 0x00, 0x00, 0x1A, 0x56, 0x5E, 0x00, 0xA0, 0xA0, 0xA0, 0x29, 0x50, 0x30, 0x20, 0x35, 0x00,
            0x55, 0x50, 0x21, 0x00, 0x00, 0x1A, 0x11, 0x44, 0x00, 0xA0, 0x80, 0x00, 0x1F, 0x50, 0x30, 0x20,
            0x36, 0x00, 0x55, 0x50, 0x21, 0x00, 0x00, 0x1A, 0xBF, 0x16, 0x00, 0xA0, 0x80, 0x38, 0x13, 0x40,
            0x30, 0x20, 0x3A, 0x00, 0x55, 0x50, 0x21, 0x00, 0x00, 0x1A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x08
        ];
        EdidInfo? parsedDel = EdidParser.Parse(delEdid);
        if (parsedDel is null ||
            parsedDel.MonitorName != "DELL U2723QE" ||
            parsedDel.SerialNumber != "52TJ4P3" ||
            !parsedDel.SupportsHdr10Pq ||
            parsedDel.MinLuminanceNits is null ||
            parsedDel.MinLuminanceNits < 0.15 ||
            parsedDel.MinLuminanceNits > 0.25)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: DEL426D EDID parse mismatch: {parsedDel}");
            return 60;
        }

        // 2. Parse real 256-byte SDC41A0 EDID bytes
        byte[] sdcEdid =
        [
            0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x4C, 0x83, 0xA0, 0x41, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x20, 0x01, 0x04, 0xB5, 0x1E, 0x13, 0x78, 0x02, 0x0C, 0xF1, 0xAE, 0x52, 0x3C, 0xB9, 0x23,
            0x0C, 0x50, 0x54, 0x00, 0x00, 0x00, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
            0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x42, 0x3C, 0x80, 0xA0, 0x70, 0xB0, 0x24, 0x40, 0x30, 0x20,
            0x88, 0x00, 0x2E, 0xBD, 0x10, 0x00, 0x00, 0x1B, 0x42, 0x3C, 0x80, 0xA0, 0x70, 0xB0, 0x24, 0x40,
            0x30, 0x20, 0x88, 0x00, 0x2E, 0xBD, 0x10, 0x00, 0x00, 0x1B, 0x00, 0x00, 0x00, 0x0F, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xFE,
            0x00, 0x41, 0x54, 0x4E, 0x41, 0x34, 0x30, 0x43, 0x54, 0x30, 0x32, 0x2D, 0x30, 0x20, 0x01, 0xD0,
            0x02, 0x03, 0x0F, 0x00, 0xE3, 0x05, 0x80, 0x00, 0xE6, 0x06, 0x05, 0x01, 0x74, 0x60, 0x07, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xB7
        ];
        EdidInfo? parsedSdc = EdidParser.Parse(sdcEdid);
        if (parsedSdc is null ||
            parsedSdc.PanelText != "ATNA40CT02-0" ||
            !parsedSdc.SupportsHdr10Pq ||
            parsedSdc.MinLuminanceNits is null ||
            parsedSdc.MinLuminanceNits < 0.001 ||
            parsedSdc.MinLuminanceNits > 0.01)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: SDC41A0 EDID parse mismatch: {parsedSdc}");
            return 61;
        }

        // 3. Invalid/truncated EDID returns null
        if (EdidParser.Parse([0x00, 0xFF, 0xFF]) is not null || EdidParser.Parse(new byte[128]) is not null)
        {
            Console.Error.WriteLine("SELF-TEST FAIL: Expected invalid EDID bytes to return null.");
            return 62;
        }

        // 4. Verify ExtractHardwareId endianness fix
        string hwDel = MonitorDetector.ExtractHardwareId(string.Empty, 0xAC10, 0x426D);
        string hwSdc = MonitorDetector.ExtractHardwareId(string.Empty, 0x834C, 0x41A0);
        if (hwDel != "DEL426D" || hwSdc != "SDC41A0")
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: ExtractHardwareId mismatch: DEL={hwDel}, SDC={hwSdc}");
            return 63;
        }

        var bounds = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        MonitorInfo MakeMonitor(
            int index,
            string hwId,
            string friendly,
            bool isPrimary,
            string panelText = "",
            string serial = "",
            string devicePath = "",
            uint outputTech = NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EXTERNAL,
            bool hdrPq = false,
            double? minNits = null) => new()
            {
                HMonitor = new IntPtr(index),
                DeviceName = $@"\\.\DISPLAY{index}",
                HardwareId = hwId,
                FriendlyName = friendly,
                DevicePath = string.IsNullOrEmpty(devicePath)
                    ? $@"\\?\DISPLAY#{hwId}#4&test&0&UID{index}#{{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}}"
                    : devicePath,
                EdidPanelText = panelText,
                EdidSerial = serial,
                OutputTechnology = outputTech,
                SupportsHdr10Pq = hdrPq,
                HdrMinLuminanceNits = minNits,
                Bounds = bounds,
                WorkArea = bounds,
                IsPrimary = isPrimary
            };

        var delFromEdid = MakeMonitor(1, "DEL426D", parsedDel.MonitorName, isPrimary: true, serial: parsedDel.SerialNumber, hdrPq: parsedDel.SupportsHdr10Pq, minNits: parsedDel.MinLuminanceNits);
        var sdcFromEdid = MakeMonitor(2, "SDC41A0", "", isPrimary: false, panelText: parsedSdc.PanelText, outputTech: NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL, hdrPq: parsedSdc.SupportsHdr10Pq, minNits: parsedSdc.MinLuminanceNits);
        if (MonitorDetector.EvaluateOledCandidate(delFromEdid).Confidence != OledDetectionConfidence.None ||
            MonitorDetector.EvaluateOledCandidate(sdcFromEdid).Confidence != OledDetectionConfidence.High)
        {
            Console.Error.WriteLine("SELF-TEST FAIL: EDID-derived OLED scoring mismatch for DEL426D/SDC41A0.");
            return 64;
        }

        var autoSettings = AppSettings.CreateDefaults();

        // 5a. Primary OLED (AW3423DWF) + Secondary IPS (DELL U2723QE) -> picks Primary OLED
        var awPrimary = MakeMonitor(1, "DELA1E1", "AW3423DWF", isPrimary: true);
        var ipsSecondary = MakeMonitor(2, "DEL426D", "DELL U2723QE", isPrimary: false);
        var res5a = MonitorDetector.ResolveTarget(autoSettings, [ipsSecondary, awPrimary]);
        if (res5a.Monitor?.HardwareId != "DELA1E1" || res5a.SelectionKind != TargetSelectionKind.AutoDetected || res5a.Confidence != OledDetectionConfidence.High)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: Expected Primary AW3423DWF to win over Secondary IPS, got {res5a}.");
            return 65;
        }

        // 5b. Primary IPS + Secondary LG OLED TV (LG TV SSCR2) -> picks LG TV
        var lgTv = MakeMonitor(2, "GSM7707", "LG TV SSCR2", isPrimary: false, outputTech: NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI);
        var res5b = MonitorDetector.ResolveTarget(autoSettings, [delFromEdid, lgTv]);
        if (res5b.Monitor?.HardwareId != "GSM7707" || res5b.SelectionKind != TargetSelectionKind.AutoDetected || res5b.Confidence != OledDetectionConfidence.High)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: Expected LG TV SSCR2 to be detected as High confidence, got {res5b}.");
            return 66;
        }

        // 5c. Unlisted OLED detected via HDR true-black luminance heuristic
        var unlistedOled = MakeMonitor(2, "UNK1234", "GENERIC 4K", isPrimary: false, hdrPq: true, minNits: 0.003);
        var res5c = MonitorDetector.ResolveTarget(autoSettings, [delFromEdid, unlistedOled]);
        if (res5c.Monitor?.HardwareId != "UNK1234" || res5c.SelectionKind != TargetSelectionKind.AutoDetected || res5c.Confidence != OledDetectionConfidence.Medium)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: Expected unlisted HDR true-black monitor to win with Medium confidence, got {res5c}.");
            return 67;
        }

        // 5d. Dual OLEDs -> picks Secondary OLED and marks IsAmbiguous = true
        var pgPrimary = MakeMonitor(1, "AUS32A1", "PG32UCDM", isPrimary: true);
        var awSecondary = MakeMonitor(2, "DELA1E1", "AW3423DWF", isPrimary: false);
        var res5d = MonitorDetector.ResolveTarget(autoSettings, [pgPrimary, awSecondary]);
        if (res5d.Monitor?.HardwareId != "DELA1E1" || !res5d.IsAmbiguous)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: Expected Secondary OLED with IsAmbiguous=true for dual OLEDs, got {res5d}.");
            return 68;
        }

        // 5e. Dual LCDs -> picks Secondary with AutoFallback and None confidence
        var lcdPrimary = MakeMonitor(1, "DEL426D", "DELL U2723QE", isPrimary: true, hdrPq: true, minNits: 0.20);
        var lcdSecondary = MakeMonitor(2, "LEN61A0", "LEN P27u-20", isPrimary: false, hdrPq: false);
        var res5e = MonitorDetector.ResolveTarget(autoSettings, [lcdPrimary, lcdSecondary]);
        if (res5e.Monitor?.HardwareId != "LEN61A0" || res5e.SelectionKind != TargetSelectionKind.AutoFallback || res5e.Confidence != OledDetectionConfidence.None)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: Expected Secondary LCD fallback with None confidence, got {res5e}.");
            return 69;
        }

        // 5f. Identical dual monitors: DevicePath + Serial survives port swap
        var dup1 = MakeMonitor(1, "DEL426D", "DELL U2723QE", isPrimary: true, serial: "SER1", devicePath: @"\\?\DISPLAY#DEL426D#4&portA&0&UID1#{guid}");
        var dup2 = MakeMonitor(2, "DEL426D", "DELL U2723QE", isPrimary: false, serial: "SER2", devicePath: @"\\?\DISPLAY#DEL426D#4&portB&0&UID2#{guid}");
        var pinnedDup2 = new AppSettings { PreferredMonitorId = dup2.SelectionId, PreferredMonitorSerial = dup2.EdidSerial };
        if (MonitorDetector.ResolveTarget(pinnedDup2, [dup1, dup2]).Monitor?.EdidSerial != "SER2")
        {
            Console.Error.WriteLine("SELF-TEST FAIL: Identical dual monitors failed DevicePath match for #2.");
            return 70;
        }

        var dup2NewPort = MakeMonitor(2, "DEL426D", "DELL U2723QE", isPrimary: false, serial: "SER2", devicePath: @"\\?\DISPLAY#DEL426D#5&dockC&0&UID9#{guid}");
        if (MonitorDetector.ResolveTarget(pinnedDup2, [dup1, dup2NewPort]).Monitor?.EdidSerial != "SER2")
        {
            Console.Error.WriteLine("SELF-TEST FAIL: Identical dual monitors failed HardwareId+Serial match after port swap.");
            return 71;
        }

        // 5g. Legacy PreferredMonitorId = "SDC41A0" (null serial) resolves SDC41A0
        var legacyPinned = new AppSettings { PreferredMonitorId = "SDC41A0", PreferredMonitorSerial = null };
        var res5g = MonitorDetector.ResolveTarget(legacyPinned, [delFromEdid, sdcFromEdid]);
        if (res5g.Monitor?.HardwareId != "SDC41A0" || res5g.SelectionKind != TargetSelectionKind.ManualMatch)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: Legacy PreferredMonitorId='SDC41A0' failed to match, got {res5g}.");
            return 72;
        }

        // 5h. Pinned monitor disconnected -> Monitor == null and ManualDisconnected
        var res5h = MonitorDetector.ResolveTarget(pinnedDup2, [delFromEdid, sdcFromEdid]);
        if (res5h.Monitor is not null || res5h.SelectionKind != TargetSelectionKind.ManualDisconnected)
        {
            Console.Error.WriteLine($"SELF-TEST FAIL: Expected ManualDisconnected with null Monitor, got {res5h}.");
            return 73;
        }

        // 6. AppSettings PreferredMonitorSerial JSON round-trip & Clamp("AUTO")
        var settingsRoundTrip = new AppSettings
        {
            PreferredMonitorId = dup2.SelectionId,
            PreferredMonitorSerial = "SER2"
        };
        string json = System.Text.Json.JsonSerializer.Serialize(settingsRoundTrip);
        var loadedRoundTrip = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json);
        if (loadedRoundTrip is null ||
            loadedRoundTrip.PreferredMonitorId != dup2.SelectionId ||
            loadedRoundTrip.PreferredMonitorSerial != "SER2")
        {
            Console.Error.WriteLine("SELF-TEST FAIL: AppSettings PreferredMonitorSerial JSON round-trip failed.");
            return 74;
        }

        loadedRoundTrip.PreferredMonitorId = "AUTO";
        loadedRoundTrip.Clamp();
        if (loadedRoundTrip.PreferredMonitorId is not null || loadedRoundTrip.PreferredMonitorSerial is not null)
        {
            Console.Error.WriteLine("SELF-TEST FAIL: Clamp('AUTO') did not clear PreferredMonitorSerial.");
            return 75;
        }

        Console.WriteLine("EDID parser, OLED scoring matrix, identical-monitor serial matching, and diagnostics verified.");
        return 0;
    }

    private static IEnumerable<Control> EnumerateDescendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control grandChild in EnumerateDescendants(child))
            {
                yield return grandChild;
            }
        }
    }

    private static IEnumerable<Control> EnumerateLeafControlsInCard(Control card)
    {
        foreach (Control child in card.Controls)
        {
            if (child is TableLayoutPanel)
            {
                foreach (Control grandChild in EnumerateLeafControlsInCard(child))
                {
                    yield return grandChild;
                }
            }
            else
            {
                yield return child;
            }
        }
    }

    private static int GetControlBottomRelativeTo(Control control, Control ancestor)
    {
        int bottom = control.Bottom;
        Control? current = control.Parent;
        while (current is not null && current != ancestor)
        {
            bottom += current.Top;
            current = current.Parent;
        }
        return bottom;
    }
}
