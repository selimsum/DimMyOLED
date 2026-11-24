namespace DimMyOLED;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\DimMyOLED_SingleInstance";
    private const string ShowSettingsEventName = @"Local\DimMyOLED_ShowSettings";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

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

    private static int RunSelfTest()
    {
        try
        {
            var settings = new AppSettings();
            List<MonitorInfo> monitors = MonitorDetector.GetMonitors();
            Console.WriteLine($"Detected {monitors.Count} monitor(s):");
            foreach (MonitorInfo m in monitors)
            {
                Console.WriteLine(
                    $"  Device={m.DeviceName} | HwId={m.HardwareId} | Friendly={m.FriendlyName} | " +
                    $"Primary={m.IsPrimary} | Bounds=({m.Bounds.Left},{m.Bounds.Top},{m.Bounds.Right},{m.Bounds.Bottom}) " +
                    $"[{m.Bounds.Width}x{m.Bounds.Height}] | WorkArea=({m.WorkArea.Left},{m.WorkArea.Top},{m.WorkArea.Right},{m.WorkArea.Bottom})");
            }

            MonitorInfo? target = MonitorDetector.ResolveTargetMonitor(settings, monitors);
            if (target is null)
            {
                Console.Error.WriteLine("SELF-TEST FAIL: No target monitor resolved.");
                return 1;
            }

            Console.WriteLine(
                $"Resolved target: {target.ShortName} ({target.DeviceName}) | HwId={target.HardwareId} | " +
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

            // Step 3: Deep blackout 98% (alpha 250)
            overlay.SetAlpha(250);
            bool vis250 = overlay.IsVisible;
            if (!vis250 || overlay.CurrentAlpha != 250)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected visible with alpha 250, got Visible={vis250}, Alpha={overlay.CurrentAlpha}.");
                return 4;
            }
            Console.WriteLine($"Alpha=250 (98%): Visible={vis250}, CurrentAlpha={overlay.CurrentAlpha}");

            // Step 4: Fade back to 0% -> must hide via SW_HIDE
            overlay.SetAlpha(0);
            bool vis0 = overlay.IsVisible;
            if (vis0 || overlay.CurrentAlpha != 0)
            {
                Console.Error.WriteLine($"SELF-TEST FAIL: Expected hidden at alpha 0, got Visible={vis0}, Alpha={overlay.CurrentAlpha}.");
                return 5;
            }
            Console.WriteLine($"Alpha=0 (0%): Visible={vis0} (SW_HIDE verified), CurrentAlpha={overlay.CurrentAlpha}");

            // Step 5: Verify DimmingController, TrayApplicationContext, and SettingsForm layout, sync, and controls at current DPI
            settings.LingerDelaySeconds = 12.0;
            using (var controller = new DimmingController(settings))
            using (var tray = new TrayApplicationContext(controller))
            using (var form = new SettingsForm(controller))
            {
                form.CreateControl();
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
                if (Math.Abs(form.DisplayedLingerSeconds - 12.0) > 0.01)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: Expected LingerDelaySeconds=12.0 in SettingsForm, got {form.DisplayedLingerSeconds}.");
                    return 10;
                }

                AppSettings updated = controller.Settings.Clone();
                updated.NormalDimPercent = 65;
                updated.DeepBlackoutEnabled = false;
                controller.UpdateSettings(updated, persist: false, deferDiskSave: false);
                Application.DoEvents();

                if (form.DisplayedNormalDimPercent != 65 || form.IsBlackoutDetailsVisible)
                {
                    Console.Error.WriteLine($"SELF-TEST FAIL: SettingsForm did not sync with controller update (Dim={form.DisplayedNormalDimPercent}, BlackoutVisible={form.IsBlackoutDetailsVisible}).");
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
}
