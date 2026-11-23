using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DimMyOLED;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly DimmingController _controller;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;

    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _enableItem;
    private readonly ToolStripMenuItem _dimLevelMenu;
    private readonly ToolStripMenuItem _deepBlackoutItem;
    private readonly ToolStripMenuItem _keyboardWakeItem;
    private readonly ToolStripMenuItem _fullscreenBypassItem;
    private readonly ToolStripMenuItem _taskbarCutoutItem;

    private readonly Icon _iconBright;
    private readonly Icon _iconDimmed;
    private readonly Icon _iconPaused;
    private Icon _currentIcon;

    private readonly Control _uiMarshalControl;
    private readonly RegisteredWaitHandle? _showSettingsWaitHandle;

    private SettingsForm? _settingsForm;
    private bool _disposed;

    public TrayApplicationContext(
        DimmingController controller,
        EventWaitHandle? showSettingsEvent = null,
        bool openSettingsOnStartup = false)
    {
        _controller = controller;
        _uiMarshalControl = new Control();
        _ = _uiMarshalControl.Handle;

        _iconBright = CreateTrayIcon(Color.FromArgb(56, 189, 248));   // Cyan: OLED bright/active
        _iconDimmed = CreateTrayIcon(Color.FromArgb(245, 158, 11));   // Amber: OLED dimmed
        _iconPaused = CreateTrayIcon(Color.FromArgb(113, 113, 122));  // Slate: Dimming paused
        _currentIcon = _iconBright;

        _menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            ForeColor = Color.FromArgb(228, 228, 231),
            BackColor = Color.FromArgb(24, 24, 27),
            Font = new Font("Segoe UI", 9.5f)
        };

        _statusItem = new ToolStripMenuItem("Initializing...")
        {
            Enabled = false
        };

        _enableItem = new ToolStripMenuItem("Enable Dimming")
        {
            CheckOnClick = false
        };
        _enableItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.Enabled = !next.Enabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _dimLevelMenu = new ToolStripMenuItem("Normal Dim Level");
        foreach (int pct in new[] { 50, 60, 70, 80, 90 })
        {
            int capturedPct = pct;
            string label = pct == 70 ? "70% (Default)" : $"{pct}%";
            var subItem = new ToolStripMenuItem(label)
            {
                Tag = capturedPct
            };
            subItem.Click += (_, _) =>
            {
                var next = _controller.Settings.Clone();
                next.NormalDimPercent = capturedPct;
                _controller.UpdateSettings(next);
                SyncMenuFromSettings();
            };
            _dimLevelMenu.DropDownItems.Add(subItem);
        }

        _deepBlackoutItem = new ToolStripMenuItem("Progressive Deep-Blackout");
        _deepBlackoutItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.DeepBlackoutEnabled = !next.DeepBlackoutEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _keyboardWakeItem = new ToolStripMenuItem("Smart Keyboard Wake");
        _keyboardWakeItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.SmartKeyboardWakeEnabled = !next.SmartKeyboardWakeEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _fullscreenBypassItem = new ToolStripMenuItem("Fullscreen / Video Bypass");
        _fullscreenBypassItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.FullscreenBypassEnabled = !next.FullscreenBypassEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _taskbarCutoutItem = new ToolStripMenuItem("Keep Taskbar Undimmed");
        _taskbarCutoutItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.TaskbarCutoutEnabled = !next.TaskbarCutoutEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        var settingsItem = new ToolStripMenuItem("Settings...");
        settingsItem.Click += (_, _) => OpenSettingsWindow();

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitApplication();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            _enableItem,
            _dimLevelMenu,
            _deepBlackoutItem,
            _keyboardWakeItem,
            _fullscreenBypassItem,
            _taskbarCutoutItem,
            new ToolStripSeparator(),
            settingsItem,
            exitItem
        });

        _menu.Opening += (_, _) => SyncMenuFromSettings();

        _notifyIcon = new NotifyIcon
        {
            Icon = _currentIcon,
            ContextMenuStrip = _menu,
            Visible = true,
            Text = "DimMyOLED"
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenSettingsWindow();
            }
        };
        _notifyIcon.DoubleClick += (_, _) => OpenSettingsWindow();

        _controller.StatusChanged += OnControllerStatusChanged;
        SyncMenuFromSettings();
        UpdateStatusDisplay();

        if (showSettingsEvent is not null)
        {
            _showSettingsWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                showSettingsEvent,
                OnShowSettingsSignaled,
                state: null,
                millisecondsTimeOutInterval: Timeout.Infinite,
                executeOnlyOnce: false);
        }

        if (openSettingsOnStartup)
        {
            OpenSettingsWindow();
        }
    }

    private void OnShowSettingsSignaled(object? state, bool timedOut)
    {
        if (_disposed || _uiMarshalControl.IsDisposed || !_uiMarshalControl.IsHandleCreated)
        {
            return;
        }

        try
        {
            _uiMarshalControl.BeginInvoke(() =>
            {
                if (!_disposed)
                {
                    OpenSettingsWindow();
                }
            });
        }
        catch
        {
            // Ignore if shutting down.
        }
    }

    private void OnControllerStatusChanged()
    {
        if (_disposed)
        {
            return;
        }

        UpdateStatusDisplay();
    }

    private void SyncMenuFromSettings()
    {
        AppSettings s = _controller.Settings;
        _enableItem.Checked = s.Enabled;
        _deepBlackoutItem.Checked = s.DeepBlackoutEnabled;
        _keyboardWakeItem.Checked = s.SmartKeyboardWakeEnabled;
        _fullscreenBypassItem.Checked = s.FullscreenBypassEnabled;
        _taskbarCutoutItem.Checked = s.TaskbarCutoutEnabled;

        foreach (ToolStripItem item in _dimLevelMenu.DropDownItems)
        {
            if (item is ToolStripMenuItem mi && mi.Tag is int pct)
            {
                mi.Checked = s.NormalDimPercent == pct;
            }
        }
    }

    private void UpdateStatusDisplay()
    {
        MonitorInfo? target = _controller.TargetMonitor;
        string targetName = target is null
            ? "No Display"
            : (!string.IsNullOrWhiteSpace(target.HardwareId) ? target.HardwareId : target.DeviceName);

        string stateText = _controller.CurrentState switch
        {
            DimmingState.Disabled => "Paused",
            DimmingState.ActiveBright => "Bright (0%)",
            DimmingState.Lingering => "Lingering (0%)",
            DimmingState.NormalDim => $"Dimmed ({_controller.CurrentDimPercent}%)",
            DimmingState.DeepBlackout => $"Blackout ({_controller.CurrentDimPercent}%)",
            _ => "Active"
        };

        string fullStatus = $"{targetName}: {stateText}";
        _statusItem.Text = fullStatus;

        // NotifyIcon.Text has a 63-character limit in older shells / 127 in newer; keep well under 63.
        string tooltip = $"DimMyOLED — {fullStatus}";
        _notifyIcon.Text = tooltip.Length <= 63 ? tooltip : tooltip[..63];

        Icon desiredIcon = _controller.CurrentState switch
        {
            DimmingState.Disabled => _iconPaused,
            DimmingState.NormalDim or DimmingState.DeepBlackout => _iconDimmed,
            _ => _iconBright
        };

        if (!ReferenceEquals(_currentIcon, desiredIcon))
        {
            _currentIcon = desiredIcon;
            _notifyIcon.Icon = desiredIcon;
        }
    }

    private void OpenSettingsWindow()
    {
        if (_settingsForm is not null && !_settingsForm.IsDisposed)
        {
            if (_settingsForm.WindowState == FormWindowState.Minimized)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
            }
            _settingsForm.Show();
            _settingsForm.Activate();
            _settingsForm.BringToFront();
            return;
        }

        _settingsForm = new SettingsForm(_controller);
        _settingsForm.SettingsApplied += SyncMenuFromSettings;
        _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void ExitApplication()
    {
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (disposing)
        {
            _controller.StatusChanged -= OnControllerStatusChanged;
            _showSettingsWaitHandle?.Unregister(null);
            _uiMarshalControl.Dispose();

            if (_settingsForm is not null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Close();
                _settingsForm.Dispose();
            }

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();

            _iconBright.Dispose();
            _iconDimmed.Dispose();
            _iconPaused.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Icon CreateTrayIcon(Color badgeColor)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.Transparent);

        // Dark OLED monitor frame
        using var frameBrush = new SolidBrush(Color.FromArgb(39, 39, 42));
        using var screenBrush = new SolidBrush(Color.FromArgb(9, 9, 11));
        using var borderPen = new Pen(Color.FromArgb(161, 161, 170), 2f);
        using var standPen = new Pen(Color.FromArgb(161, 161, 170), 2.5f);

        var monitorRect = new Rectangle(3, 4, 26, 18);
        g.FillRectangle(frameBrush, monitorRect);
        g.FillRectangle(screenBrush, 5, 6, 22, 14);
        g.DrawRectangle(borderPen, monitorRect);

        // Monitor stand
        g.DrawLine(standPen, 16, 22, 16, 27);
        g.DrawLine(standPen, 10, 27, 22, 27);

        // Status indicator dot
        using var badgeBrush = new SolidBrush(badgeColor);
        using var badgeRing = new Pen(Color.FromArgb(24, 24, 27), 1.5f);
        g.FillEllipse(badgeBrush, 19, 13, 10, 10);
        g.DrawEllipse(badgeRing, 19, 13, 10, 10);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using Icon raw = Icon.FromHandle(hIcon);
            return (Icon)raw.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Color.FromArgb(63, 63, 70);
        public override Color MenuItemBorder => Color.FromArgb(56, 189, 248);
        public override Color MenuItemSelected => Color.FromArgb(39, 39, 42);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(39, 39, 42);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(39, 39, 42);
        public override Color MenuStripGradientBegin => Color.FromArgb(24, 24, 27);
        public override Color MenuStripGradientEnd => Color.FromArgb(24, 24, 27);
        public override Color ToolStripDropDownBackground => Color.FromArgb(24, 24, 27);
        public override Color ImageMarginGradientBegin => Color.FromArgb(24, 24, 27);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(24, 24, 27);
        public override Color ImageMarginGradientEnd => Color.FromArgb(24, 24, 27);
        public override Color SeparatorDark => Color.FromArgb(63, 63, 70);
        public override Color SeparatorLight => Color.FromArgb(63, 63, 70);
        public override Color CheckBackground => Color.FromArgb(12, 74, 110);
        public override Color CheckSelectedBackground => Color.FromArgb(7, 89, 133);
        public override Color CheckPressedBackground => Color.FromArgb(7, 89, 133);
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled
                ? Color.FromArgb(244, 244, 245)
                : Color.FromArgb(161, 161, 170);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Color.FromArgb(161, 161, 170);
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle rect = e.ImageRectangle;
            using var brush = new SolidBrush(Color.FromArgb(56, 189, 248));
            using var pen = new Pen(Color.FromArgb(24, 24, 27), 2f);
            gDrawCheck(e.Graphics, rect, brush, pen);
        }

        private static void gDrawCheck(Graphics g, Rectangle rect, Brush fill, Pen checkPen)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new Rectangle(rect.X + 2, rect.Y + 2, Math.Max(12, rect.Width - 4), Math.Max(12, rect.Height - 4));
            g.FillRectangle(fill, box);
            int cx = box.X + box.Width / 2;
            int cy = box.Y + box.Height / 2;
            g.DrawLines(checkPen, new[]
            {
                new Point(cx - 4, cy),
                new Point(cx - 1, cy + 3),
                new Point(cx + 4, cy - 3)
            });
        }
    }
}
