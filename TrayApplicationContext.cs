using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DimMyOLED;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private enum TrayIconState
    {
        Bright,
        Dimmed,
        Paused
    }

    private readonly DimmingController _controller;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Font _menuFont;

    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _enableItem;
    private readonly ToolStripMenuItem _pauseMenu;
    private readonly ToolStripMenuItem _pause30Item;
    private readonly ToolStripMenuItem _pause60Item;
    private readonly ToolStripMenuItem _resumePauseItem;
    private readonly ToolStripMenuItem _dimLevelMenu;
    private readonly ToolStripMenuItem _optionsMenu;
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

    internal bool IsRootCheckMarginEnabled => _menu.ShowCheckMargin;

    public TrayApplicationContext(
        DimmingController controller,
        EventWaitHandle? showSettingsEvent = null,
        bool openSettingsOnStartup = false)
    {
        _controller = controller;
        _uiMarshalControl = new Control();
        _ = _uiMarshalControl.Handle;

        _iconBright = CreateTrayIcon(TrayIconState.Bright);
        _iconDimmed = CreateTrayIcon(TrayIconState.Dimmed);
        _iconPaused = CreateTrayIcon(TrayIconState.Paused);
        _currentIcon = _iconBright;

        _menuFont = new Font("Segoe UI", 9.5f);
        var renderer = new DarkMenuRenderer();

        _menu = new ContextMenuStrip
        {
            Renderer = renderer,
            ShowImageMargin = false,
            ShowCheckMargin = true,
            ForeColor = Color.FromArgb(244, 244, 245),
            BackColor = Color.FromArgb(20, 20, 23),
            Font = _menuFont
        };

        _statusItem = new ToolStripMenuItem("Initializing...")
        {
            Enabled = false
        };

        _enableItem = new ToolStripMenuItem("&Dimming Enabled")
        {
            CheckOnClick = false
        };
        _enableItem.Click += (_, _) =>
        {
            if (_controller.IsTimedPauseActive)
            {
                _controller.ResumeFromPause();
            }
            else
            {
                var next = _controller.Settings.Clone();
                next.Enabled = !next.Enabled;
                _controller.UpdateSettings(next);
            }
            SyncMenuFromSettings();
        };

        _pauseMenu = new ToolStripMenuItem("&Pause Temporarily");
        ConfigureDropDown(_pauseMenu, renderer);

        _pause30Item = new ToolStripMenuItem("Pause for &30 minutes");
        _pause30Item.Click += (_, _) =>
        {
            _controller.PauseFor(TimeSpan.FromMinutes(30));
            SyncMenuFromSettings();
        };

        _pause60Item = new ToolStripMenuItem("Pause for &1 hour");
        _pause60Item.Click += (_, _) =>
        {
            _controller.PauseFor(TimeSpan.FromHours(1));
            SyncMenuFromSettings();
        };

        _resumePauseItem = new ToolStripMenuItem("&Resume Now");
        _resumePauseItem.Click += (_, _) =>
        {
            _controller.ResumeFromPause();
            SyncMenuFromSettings();
        };

        _pauseMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _pause30Item,
            _pause60Item,
            _resumePauseItem
        });

        _dimLevelMenu = new ToolStripMenuItem("&Normal Dim Opacity (70%)");
        ConfigureDropDown(_dimLevelMenu, renderer);
        foreach (int pct in new[] { 50, 70, 80, 90 })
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

        _optionsMenu = new ToolStripMenuItem("Protection &Options");
        ConfigureDropDown(_optionsMenu, renderer);

        _deepBlackoutItem = new ToolStripMenuItem("Progressive &Deep-Blackout");
        _deepBlackoutItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.DeepBlackoutEnabled = !next.DeepBlackoutEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _keyboardWakeItem = new ToolStripMenuItem("Smart &Keyboard Focus Wake");
        _keyboardWakeItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.SmartKeyboardWakeEnabled = !next.SmartKeyboardWakeEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _fullscreenBypassItem = new ToolStripMenuItem("&Fullscreen / Video Bypass");
        _fullscreenBypassItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.FullscreenBypassEnabled = !next.FullscreenBypassEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _taskbarCutoutItem = new ToolStripMenuItem("Keep &Taskbar Undimmed");
        _taskbarCutoutItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.TaskbarCutoutEnabled = !next.TaskbarCutoutEnabled;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _optionsMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _deepBlackoutItem,
            _keyboardWakeItem,
            _fullscreenBypassItem,
            _taskbarCutoutItem
        });

        var settingsItem = new ToolStripMenuItem("&Settings...");
        settingsItem.Click += (_, _) => OpenSettingsWindow();

        var exitItem = new ToolStripMenuItem("E&xit");
        exitItem.Click += (_, _) => ExitApplication();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            _enableItem,
            _pauseMenu,
            _dimLevelMenu,
            new ToolStripSeparator(),
            _optionsMenu,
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

        _controller.StatusChanged += OnControllerStatusChanged;
        _controller.SettingsChanged += OnControllerSettingsChanged;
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

    public static Icon CreateAppIcon() => CreateTrayIcon(TrayIconState.Bright);

    private void ConfigureDropDown(ToolStripMenuItem parent, ToolStripRenderer renderer)
    {
        if (parent.DropDown is ToolStripDropDownMenu dropDown)
        {
            dropDown.Renderer = renderer;
            dropDown.ShowImageMargin = false;
            dropDown.ShowCheckMargin = true;
            dropDown.BackColor = Color.FromArgb(20, 20, 23);
            dropDown.ForeColor = Color.FromArgb(244, 244, 245);
            dropDown.Font = _menuFont;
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

    private void OnControllerSettingsChanged()
    {
        if (_disposed)
        {
            return;
        }

        SyncMenuFromSettings();
    }

    private void SyncMenuFromSettings()
    {
        AppSettings s = _controller.Settings;
        bool isTimedPaused = _controller.IsTimedPauseActive;

        _enableItem.Checked = s.Enabled && !isTimedPaused;
        _enableItem.Text = isTimedPaused ? "&Resume Dimming" : "&Dimming Enabled";

        if (isTimedPaused && _controller.RemainingPauseTime is TimeSpan rem)
        {
            int mins = Math.Max(1, (int)Math.Ceiling(rem.TotalMinutes));
            _pauseMenu.Text = $"&Pause Temporarily ({mins}m left)";
        }
        else
        {
            _pauseMenu.Text = "&Pause Temporarily";
        }
        _resumePauseItem.Enabled = isTimedPaused || !s.Enabled;

        _dimLevelMenu.Text = $"&Normal Dim Opacity ({s.NormalDimPercent}%)";
        foreach (ToolStripItem item in _dimLevelMenu.DropDownItems)
        {
            if (item is ToolStripMenuItem mi && mi.Tag is int pct)
            {
                mi.Checked = s.NormalDimPercent == pct;
            }
        }

        _deepBlackoutItem.Checked = s.DeepBlackoutEnabled;
        _keyboardWakeItem.Checked = s.SmartKeyboardWakeEnabled;
        _fullscreenBypassItem.Checked = s.FullscreenBypassEnabled;
        _taskbarCutoutItem.Checked = s.TaskbarCutoutEnabled;
    }

    private void UpdateStatusDisplay()
    {
        MonitorInfo? target = _controller.TargetMonitor;
        string targetName = target is null ? "No Display" : target.ShortName;
        string stateText = _controller.GetStateSummary();

        string fullStatus = $"{targetName}: {stateText}";
        _statusItem.Text = TruncateWithEllipsis(fullStatus, 58);

        // NotifyIcon.Text has a 63-character limit in Win32 shells; truncate cleanly at word boundaries.
        _notifyIcon.Text = TruncateWithEllipsis($"DimMyOLED — {fullStatus}", 63);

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

    private static string TruncateWithEllipsis(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        int limit = Math.Max(1, maxLength - 1);
        int lastSpace = text.LastIndexOf(' ', limit);
        if (lastSpace > maxLength / 2)
        {
            limit = lastSpace;
        }

        return text[..limit].TrimEnd(' ', '—', '-', ':') + "…";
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
            _controller.SettingsChanged -= OnControllerSettingsChanged;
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
            _menuFont.Dispose();

            _iconBright.Dispose();
            _iconDimmed.Dispose();
            _iconPaused.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Icon CreateTrayIcon(TrayIconState state)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.Transparent);

        // Monitor bezel and stand
        using var bezelBrush = new SolidBrush(Color.FromArgb(24, 24, 27));
        using var bezelPen = new Pen(Color.FromArgb(212, 212, 216), 2.2f);
        using var standPen = new Pen(Color.FromArgb(212, 212, 216), 2.5f);

        var monitorRect = new Rectangle(2, 3, 28, 20);
        g.FillRectangle(bezelBrush, monitorRect);
        g.DrawRectangle(bezelPen, monitorRect);
        g.DrawLine(standPen, 16, 23, 16, 28);
        g.DrawLine(standPen, 9, 28, 23, 28);

        // Distinct non-color state geometry inside the screen area
        var screenRect = new Rectangle(5, 6, 22, 14);
        switch (state)
        {
            case TrayIconState.Bright:
            {
                using var screenGlow = new SolidBrush(Color.FromArgb(14, 116, 144));
                using var coreGlow = new SolidBrush(Color.FromArgb(56, 189, 248));
                using var centerDot = new SolidBrush(Color.FromArgb(224, 242, 254));
                g.FillRectangle(screenGlow, screenRect);
                g.FillEllipse(coreGlow, 10, 7, 12, 12);
                g.FillEllipse(centerDot, 13, 10, 6, 6);
                break;
            }
            case TrayIconState.Dimmed:
            {
                using var obsidianBrush = new SolidBrush(Color.Black);
                using var moonBrush = new SolidBrush(Color.FromArgb(245, 158, 11));
                g.FillRectangle(obsidianBrush, screenRect);
                // Bold crescent moon shape inside the OLED panel
                g.FillEllipse(moonBrush, 10, 7, 12, 12);
                g.FillEllipse(obsidianBrush, 14, 6, 11, 11);
                break;
            }
            case TrayIconState.Paused:
            {
                using var darkScreen = new SolidBrush(Color.FromArgb(24, 24, 27));
                using var barBrush = new SolidBrush(Color.FromArgb(244, 244, 245));
                g.FillRectangle(darkScreen, screenRect);
                // Two high-contrast pause bars
                g.FillRectangle(barBrush, 11, 8, 3.5f, 10);
                g.FillRectangle(barBrush, 17.5f, 8, 3.5f, 10);
                break;
            }
        }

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
        public override Color MenuBorder => Color.FromArgb(100, 100, 110);
        public override Color MenuItemBorder => Color.FromArgb(56, 189, 248);
        public override Color MenuItemSelected => Color.FromArgb(39, 39, 46);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(39, 39, 46);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(39, 39, 46);
        public override Color MenuStripGradientBegin => Color.FromArgb(20, 20, 23);
        public override Color MenuStripGradientEnd => Color.FromArgb(20, 20, 23);
        public override Color ToolStripDropDownBackground => Color.FromArgb(20, 20, 23);
        public override Color ImageMarginGradientBegin => Color.FromArgb(20, 20, 23);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(20, 20, 23);
        public override Color ImageMarginGradientEnd => Color.FromArgb(20, 20, 23);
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
            e.ArrowColor = e.Item?.Enabled == false
                ? Color.FromArgb(113, 113, 122)
                : Color.FromArgb(161, 161, 170);
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle rect = e.ImageRectangle;
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            int size = Math.Min(rect.Width, rect.Height) - 4;
            if (size < 10)
            {
                size = Math.Min(rect.Width, rect.Height);
            }

            int x = rect.X + (rect.Width - size) / 2;
            int y = rect.Y + (rect.Height - size) / 2;
            var box = new Rectangle(x, y, size, size);

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Color.FromArgb(56, 189, 248));
            using var pen = new Pen(Color.FromArgb(9, 9, 11), Math.Max(1.8f, size / 7f));
            e.Graphics.FillRectangle(brush, box);

            int cx = box.X + box.Width / 2;
            int cy = box.Y + box.Height / 2;
            int r = Math.Max(3, size / 4);
            e.Graphics.DrawLines(pen, new[]
            {
                new Point(cx - r, cy),
                new Point(cx - r / 3, cy + r - 1),
                new Point(cx + r, cy - r + 1)
            });
        }
    }
}
