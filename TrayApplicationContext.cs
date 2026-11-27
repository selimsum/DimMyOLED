using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;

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
    private readonly Font _boldMenuFont;
    private readonly FluentMenuRenderer _renderer;
    private readonly List<ToolStripDropDown> _dropDowns = [];
    private readonly HashSet<ToolStripMenuItem> _radioItems = [];

    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _enableItem;
    private readonly ToolStripMenuItem _pauseMenu;
    private readonly ToolStripMenuItem _pause30Item;
    private readonly ToolStripMenuItem _pause60Item;
    private readonly ToolStripMenuItem _resumePauseItem;
    private readonly ToolStripMenuItem _dimmingModeMenu;
    private readonly ToolStripMenuItem _modeTwoStageItem;
    private readonly ToolStripMenuItem _modeProgressiveItem;
    private readonly ToolStripMenuItem _dimLevelMenu;
    private readonly ToolStripMenuItem _progressiveDurationMenu;
    private readonly ToolStripMenuItem _optionsMenu;
    private readonly ToolStripMenuItem _deepBlackoutItem;
    private readonly ToolStripMenuItem _keyboardWakeItem;
    private readonly ToolStripMenuItem _fullscreenBypassItem;
    private readonly ToolStripMenuItem _taskbarCutoutItem;
    private readonly ToolStripMenuItem _themeMenu;
    private readonly ToolStripMenuItem _themeSystemItem;
    private readonly ToolStripMenuItem _themeLightItem;
    private readonly ToolStripMenuItem _themeDarkItem;

    private Icon _iconBright;
    private Icon _iconDimmed;
    private Icon _iconPaused;
    private Icon _currentIcon;
    private ThemePalette _currentPalette;
    private bool _lastTaskbarDark;

    private readonly Control _uiMarshalControl;
    private readonly RegisteredWaitHandle? _showSettingsWaitHandle;

    private SettingsForm? _settingsForm;
    private bool _disposed;

    internal bool IsRootCheckMarginEnabled => _menu.ShowCheckMargin;
    internal bool IsCurrentMenuDark => _currentPalette.IsDark;
    internal Color CurrentMenuBackColor => _menu.BackColor;

    internal bool VerifyMenuLayout(out string error)
    {
        if (!VerifyDropDownLayout(_menu, "RootMenu", out int rootRowHeight, out error))
        {
            return false;
        }

        if (_dimmingModeMenu.DropDown is ToolStripDropDown dimModeDropDown)
        {
            if (!VerifyDropDownLayout(dimModeDropDown, "DimmingModeMenu", out int subRowHeight, out error))
            {
                return false;
            }

            if (rootRowHeight > 0 && subRowHeight > 0 && rootRowHeight != subRowHeight)
            {
                error = $"Row height mismatch between RootMenu ({rootRowHeight}) and DimmingModeMenu ({subRowHeight}).";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    private static bool VerifyDropDownLayout(
        ToolStripDropDown dropDown,
        string name,
        out int rowHeight,
        out string error)
    {
        ApplyMenuMetrics(dropDown);
        float scale = GetEffectiveScale(dropDown);
        float hoverInsetX = GetHoverInsetX(scale);
        float textLeft = GetTextLeft(scale);
        float gutterCenterX = GetGutterCenterX(scale);
        float arrowCenterOffset = GetArrowCenterOffsetFromRight(scale);
        float arrowHalfW = 2.2f * scale;
        rowHeight = 0;

        if (!(gutterCenterX > hoverInsetX && gutterCenterX < textLeft))
        {
            error = $"{name}: GutterCenterX ({gutterCenterX:F1}) is not strictly inside [{hoverInsetX:F1}, {textLeft:F1}].";
            return false;
        }

        float leftClearance = gutterCenterX - hoverInsetX;
        float rightClearance = textLeft - gutterCenterX;
        if (Math.Abs(leftClearance - rightClearance) > 0.5f)
        {
            error = $"{name}: GutterCenterX is asymmetric (left={leftClearance:F1}, right={rightClearance:F1}).";
            return false;
        }

        foreach (ToolStripItem item in dropDown.Items)
        {
            if (item is not ToolStripMenuItem mi || !mi.Available)
            {
                continue;
            }

            if (rowHeight == 0)
            {
                rowHeight = mi.Height;
            }

            if (mi.Bounds.Right > dropDown.ClientSize.Width)
            {
                error = $"{name} item '{mi.Text}' right edge ({mi.Bounds.Right}) exceeds ClientSize.Width ({dropDown.ClientSize.Width}).";
                return false;
            }

            bool hasDropDown = mi.HasDropDownItems;
            int visibleWidth = Math.Min(mi.Width, Math.Max(1, dropDown.ClientSize.Width - mi.Bounds.X));
            int textLeftPx = (int)Math.Round(textLeft);
            int rightReservePx = (int)Math.Ceiling(GetRightReservedWidth(hasDropDown, scale));
            Size measured = string.IsNullOrEmpty(mi.Text)
                ? Size.Empty
                : TextRenderer.MeasureText(
                    mi.Text,
                    mi.Font,
                    new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.SingleLine);

            int minRequiredWidth = textLeftPx + measured.Width + rightReservePx;
            if (visibleWidth < minRequiredWidth)
            {
                error = $"{name} item '{mi.Text}' visible width ({visibleWidth}) < required ({minRequiredWidth}) at scale {scale:F2}.";
                return false;
            }

            if (hasDropDown)
            {
                float arrowRightEdge = visibleWidth - arrowCenterOffset + arrowHalfW * 0.7f;
                float hoverRightEdge = visibleWidth - hoverInsetX;
                if (arrowRightEdge >= hoverRightEdge)
                {
                    error = $"{name} item '{mi.Text}' arrow right edge ({arrowRightEdge:F1}) overlaps hover pill right edge ({hoverRightEdge:F1}).";
                    return false;
                }
            }
        }

        error = string.Empty;
        return true;
    }

    public TrayApplicationContext(
        DimmingController controller,
        EventWaitHandle? showSettingsEvent = null,
        bool openSettingsOnStartup = false)
    {
        _controller = controller;
        _uiMarshalControl = new Control();
        _ = _uiMarshalControl.Handle;

        _currentPalette = ThemeManager.GetPalette(_controller.Settings.ThemeMode);
        _lastTaskbarDark = ThemeManager.IsSystemTaskbarDarkMode();

        _iconBright = CreateTrayIcon(TrayIconState.Bright, _lastTaskbarDark);
        _iconDimmed = CreateTrayIcon(TrayIconState.Dimmed, _lastTaskbarDark);
        _iconPaused = CreateTrayIcon(TrayIconState.Paused, _lastTaskbarDark);
        _currentIcon = _iconBright;

        _menuFont = ThemeManager.CreateBodyFont(9.5f);
        _boldMenuFont = ThemeManager.CreateBodyFont(9.5f, FontStyle.Bold);

        _statusItem = new ToolStripMenuItem("Initializing...")
        {
            Enabled = false
        };

        _renderer = new FluentMenuRenderer(
            _currentPalette,
            _statusItem,
            _radioItems,
            () => _controller.CurrentState);

        _menu = new ContextMenuStrip
        {
            Renderer = _renderer,
            ShowImageMargin = false,
            ShowCheckMargin = true,
            DropShadowEnabled = true,
            ForeColor = _currentPalette.TextPrimary,
            BackColor = _currentPalette.MenuBackground,
            Font = _menuFont
        };
        RegisterDropDown(_menu);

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
        ConfigureDropDown(_pauseMenu);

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

        _dimmingModeMenu = new ToolStripMenuItem("Dimming &Mode");
        ConfigureDropDown(_dimmingModeMenu);

        _modeTwoStageItem = new ToolStripMenuItem("Two-Stage (Dim → Blackout)");
        _modeTwoStageItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.DimmingMode = DimmingMode.TwoStage;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _modeProgressiveItem = new ToolStripMenuItem("Progressive (0% → Full Blackout)");
        _modeProgressiveItem.Click += (_, _) =>
        {
            var next = _controller.Settings.Clone();
            next.DimmingMode = DimmingMode.ProgressiveBlackout;
            _controller.UpdateSettings(next);
            SyncMenuFromSettings();
        };

        _dimmingModeMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _modeTwoStageItem,
            _modeProgressiveItem
        });
        _radioItems.Add(_modeTwoStageItem);
        _radioItems.Add(_modeProgressiveItem);

        _dimLevelMenu = new ToolStripMenuItem("&Normal Dim Opacity (70%)");
        ConfigureDropDown(_dimLevelMenu);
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
            _radioItems.Add(subItem);
        }

        _progressiveDurationMenu = new ToolStripMenuItem("&Blackout Ramp Duration (3m)");
        ConfigureDropDown(_progressiveDurationMenu);
        foreach ((int seconds, string label) in new[]
        {
            (30, "30 seconds"),
            (60, "1 minute"),
            (180, "3 minutes (Default)"),
            (300, "5 minutes"),
            (600, "10 minutes")
        })
        {
            int capturedSeconds = seconds;
            var subItem = new ToolStripMenuItem(label)
            {
                Tag = capturedSeconds
            };
            subItem.Click += (_, _) =>
            {
                var next = _controller.Settings.Clone();
                next.ProgressiveDurationSeconds = capturedSeconds;
                _controller.UpdateSettings(next);
                SyncMenuFromSettings();
            };
            _progressiveDurationMenu.DropDownItems.Add(subItem);
            _radioItems.Add(subItem);
        }

        _optionsMenu = new ToolStripMenuItem("Protection &Options");
        ConfigureDropDown(_optionsMenu);

        _deepBlackoutItem = new ToolStripMenuItem("&Deep-Blackout");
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

        _themeMenu = new ToolStripMenuItem("&Theme");
        ConfigureDropDown(_themeMenu);

        _themeSystemItem = new ToolStripMenuItem("Follow &System");
        _themeSystemItem.Click += (_, _) => SetThemeMode(AppThemeMode.System);

        _themeLightItem = new ToolStripMenuItem("&Light");
        _themeLightItem.Click += (_, _) => SetThemeMode(AppThemeMode.Light);

        _themeDarkItem = new ToolStripMenuItem("&Dark");
        _themeDarkItem.Click += (_, _) => SetThemeMode(AppThemeMode.Dark);

        _themeMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _themeSystemItem,
            _themeLightItem,
            _themeDarkItem
        });
        _radioItems.Add(_themeSystemItem);
        _radioItems.Add(_themeLightItem);
        _radioItems.Add(_themeDarkItem);

        var settingsItem = new ToolStripMenuItem("&Settings...")
        {
            Font = _boldMenuFont
        };
        settingsItem.Click += (_, _) => OpenSettingsWindow();

        var exitItem = new ToolStripMenuItem("E&xit");
        exitItem.Click += (_, _) => ExitApplication();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            _enableItem,
            _pauseMenu,
            _dimmingModeMenu,
            _dimLevelMenu,
            _progressiveDurationMenu,
            new ToolStripSeparator(),
            _optionsMenu,
            _themeMenu,
            new ToolStripSeparator(),
            settingsItem,
            exitItem
        });

        _menu.Opening += (_, _) =>
        {
            SyncMenuFromSettings();
            ApplyMenuTheme();
            ApplyMenuMetrics(_menu);
        };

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

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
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

    public static Icon CreateAppIcon() =>
        CreateTrayIcon(TrayIconState.Bright, ThemeManager.IsSystemTaskbarDarkMode());

    private void RegisterDropDown(ToolStripDropDown dropDown)
    {
        _dropDowns.Add(dropDown);
        ApplyMenuMetrics(dropDown);
        dropDown.HandleCreated += (_, _) =>
        {
            if (!_disposed && dropDown.IsHandleCreated)
            {
                ApplyMenuMetrics(dropDown);
                ThemeManager.ApplyWindowChrome(
                    dropDown.Handle,
                    _currentPalette,
                    useSmallCorners: false,
                    applyCaptionColor: false,
                    borderColor: _currentPalette.MenuBorder);
            }
        };
        dropDown.Opening += (_, _) =>
        {
            if (!_disposed)
            {
                ApplyMenuMetrics(dropDown);
            }
        };

        bool syncingWidths = false;
        void SyncOnResize()
        {
            if (_disposed || dropDown.IsDisposed || syncingWidths)
            {
                return;
            }
            syncingWidths = true;
            try
            {
                SyncDropDownItemWidths(dropDown);
            }
            finally
            {
                syncingWidths = false;
            }
        }

        dropDown.Opened += (_, _) => SyncOnResize();
        dropDown.SizeChanged += (_, _) => SyncOnResize();
    }

    private void ConfigureDropDown(ToolStripMenuItem parent)
    {
        if (parent.DropDown is ToolStripDropDownMenu dropDown)
        {
            dropDown.Renderer = _renderer;
            dropDown.ShowImageMargin = false;
            dropDown.ShowCheckMargin = true;
            dropDown.DropShadowEnabled = true;
            dropDown.BackColor = _currentPalette.MenuBackground;
            dropDown.ForeColor = _currentPalette.TextPrimary;
            dropDown.Font = _menuFont;
            RegisterDropDown(dropDown);
        }
    }

    private static float GetEffectiveScale(ToolStrip? strip)
    {
        int dpi = strip is { IsHandleCreated: true } && strip.DeviceDpi > 0 ? strip.DeviceDpi : 0;
        if (dpi <= 0)
        {
            try
            {
                using var g = Graphics.FromHwnd(IntPtr.Zero);
                dpi = (int)Math.Round(g.DpiX);
            }
            catch
            {
                dpi = 96;
            }
        }
        return Math.Max(1f, dpi / 96f);
    }

    private static float GetHoverInsetX(float scale) => 4f * scale;

    private static float GetTextLeft(float scale) => 28f * scale;

    private static float GetGutterCenterX(float scale) =>
        (GetHoverInsetX(scale) + GetTextLeft(scale)) / 2f;

    private static float GetArrowCenterOffsetFromRight(float scale) =>
        GetHoverInsetX(scale) + 10f * scale;

    private static float GetRightReservedWidth(bool hasDropDown, float scale) =>
        (hasDropDown ? 26f : 12f) * scale;

    private static void ApplyMenuMetrics(ToolStripDropDown dropDown)
    {
        float scale = GetEffectiveScale(dropDown);
        int iconEdge = Math.Max(16, (int)Math.Round(16 * scale));
        if (dropDown.ImageScalingSize.Width != iconEdge || dropDown.ImageScalingSize.Height != iconEdge)
        {
            dropDown.ImageScalingSize = new Size(iconEdge, iconEdge);
        }

        int padDropV = (int)Math.Round(5 * scale);
        dropDown.Padding = new Padding(
            dropDown.Padding.Left,
            padDropV,
            dropDown.Padding.Right,
            padDropV);

        int padV = (int)Math.Round(5 * scale);
        int marginV = (int)Math.Round(1 * scale);
        int sepHeight = Math.Max(9, (int)Math.Round(10 * scale));
        int textLeftPx = (int)Math.Round(GetTextLeft(scale));

        int maxTextHeight = TextRenderer.MeasureText(
            "Ag",
            dropDown.Font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine).Height;
        int targetWidth = (int)Math.Round(180 * scale);

        foreach (ToolStripItem item in dropDown.Items)
        {
            if (item is not ToolStripMenuItem mi || !mi.Available)
            {
                continue;
            }

            Size measured = string.IsNullOrEmpty(mi.Text)
                ? TextRenderer.MeasureText("Ag", mi.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine)
                : TextRenderer.MeasureText(
                    mi.Text,
                    mi.Font,
                    new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.SingleLine);

            if (measured.Height > maxTextHeight)
            {
                maxTextHeight = measured.Height;
            }

            int rightReserve = (int)Math.Ceiling(GetRightReservedWidth(mi.HasDropDownItems, scale));
            int required = textLeftPx + measured.Width + rightReserve;
            if (required > targetWidth)
            {
                targetWidth = required;
            }
        }

        int rowHeight = Math.Max((int)Math.Round(28 * scale), maxTextHeight + padV * 2);

        dropDown.AutoSize = true;
        dropDown.MinimumSize = new Size(targetWidth, 0);

        dropDown.SuspendLayout();
        try
        {
            foreach (ToolStripItem item in dropDown.Items)
            {
                if (item is ToolStripSeparator sep)
                {
                    sep.AutoSize = false;
                    sep.Padding = Padding.Empty;
                    sep.Margin = Padding.Empty;
                    sep.Size = new Size(targetWidth, sepHeight);
                }
                else
                {
                    item.AutoSize = false;
                    item.Padding = Padding.Empty;
                    item.Margin = new Padding(0, marginV, 0, marginV);
                    item.Size = new Size(targetWidth, rowHeight);
                }
            }
        }
        finally
        {
            dropDown.ResumeLayout(performLayout: false);
        }

        dropDown.PerformLayout();
        SyncDropDownItemWidths(dropDown);
    }

    private static void SyncDropDownItemWidths(ToolStripDropDown dropDown)
    {
        int finalClientWidth = dropDown.ClientSize.Width;
        if (finalClientWidth <= 0)
        {
            return;
        }

        bool needsRelayout = false;
        dropDown.SuspendLayout();
        try
        {
            foreach (ToolStripItem item in dropDown.Items)
            {
                int desiredWidth = item is ToolStripSeparator
                    ? Math.Max(1, finalClientWidth - item.Bounds.X * 2)
                    : Math.Max(1, finalClientWidth - item.Bounds.X);
                if (item.Width != desiredWidth)
                {
                    item.Width = desiredWidth;
                    needsRelayout = true;
                }
            }
        }
        finally
        {
            dropDown.ResumeLayout(performLayout: false);
        }

        if (needsRelayout)
        {
            dropDown.PerformLayout();
        }
    }

    private void SetThemeMode(AppThemeMode mode)
    {
        var next = _controller.Settings.Clone();
        next.ThemeMode = mode;
        _controller.UpdateSettings(next);
        ApplyMenuTheme();
        SyncMenuFromSettings();
    }

    private void ApplyMenuTheme()
    {
        ThemePalette next = ThemeManager.GetPalette(_controller.Settings.ThemeMode);
        _currentPalette = next;
        _renderer.Palette = next;

        foreach (ToolStripDropDown dropDown in _dropDowns)
        {
            if (dropDown.IsDisposed)
            {
                continue;
            }
            dropDown.BackColor = next.MenuBackground;
            dropDown.ForeColor = next.TextPrimary;
            if (dropDown.IsHandleCreated)
            {
                ApplyMenuMetrics(dropDown);
                ThemeManager.ApplyWindowChrome(
                    dropDown.Handle,
                    next,
                    useSmallCorners: false,
                    applyCaptionColor: false,
                    borderColor: next.MenuBorder);
            }
            dropDown.Invalidate(invalidateChildren: true);
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed || _uiMarshalControl.IsDisposed || !_uiMarshalControl.IsHandleCreated)
        {
            return;
        }

        try
        {
            _uiMarshalControl.BeginInvoke(() =>
            {
                if (_disposed)
                {
                    return;
                }

                if (_controller.Settings.ThemeMode == AppThemeMode.System)
                {
                    ThemePalette next = ThemeManager.GetPalette(AppThemeMode.System);
                    if (next.IsDark != _currentPalette.IsDark)
                    {
                        ApplyMenuTheme();
                    }
                }

                bool taskbarDark = ThemeManager.IsSystemTaskbarDarkMode();
                if (taskbarDark != _lastTaskbarDark)
                {
                    _lastTaskbarDark = taskbarDark;
                    RegenerateTrayIcons(taskbarDark);
                }
            });
        }
        catch
        {
            // Ignore if shutting down.
        }
    }

    private void RegenerateTrayIcons(bool isDarkTaskbar)
    {
        Icon nextBright = CreateTrayIcon(TrayIconState.Bright, isDarkTaskbar);
        Icon nextDimmed = CreateTrayIcon(TrayIconState.Dimmed, isDarkTaskbar);
        Icon nextPaused = CreateTrayIcon(TrayIconState.Paused, isDarkTaskbar);

        Icon oldBright = _iconBright;
        Icon oldDimmed = _iconDimmed;
        Icon oldPaused = _iconPaused;

        _iconBright = nextBright;
        _iconDimmed = nextDimmed;
        _iconPaused = nextPaused;

        Icon desired = _controller.CurrentState switch
        {
            DimmingState.Disabled => _iconPaused,
            DimmingState.NormalDim or DimmingState.ProgressiveDim or DimmingState.DeepBlackout => _iconDimmed,
            _ => _iconBright
        };

        _currentIcon = desired;
        _notifyIcon.Icon = desired;

        oldBright.Dispose();
        oldDimmed.Dispose();
        oldPaused.Dispose();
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

        ThemePalette next = ThemeManager.GetPalette(_controller.Settings.ThemeMode);
        if (next.IsDark != _currentPalette.IsDark)
        {
            ApplyMenuTheme();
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

        _dimmingModeMenu.Text = s.DimmingMode == DimmingMode.ProgressiveBlackout
            ? "Dimming &Mode (Progressive)"
            : "Dimming &Mode (Two-Stage)";
        _modeTwoStageItem.Checked = s.DimmingMode == DimmingMode.TwoStage;
        _modeProgressiveItem.Checked = s.DimmingMode == DimmingMode.ProgressiveBlackout;

        _dimLevelMenu.Visible = s.DimmingMode == DimmingMode.TwoStage;
        _dimLevelMenu.Text = $"&Normal Dim Opacity ({s.NormalDimPercent}%)";
        foreach (ToolStripItem item in _dimLevelMenu.DropDownItems)
        {
            if (item is ToolStripMenuItem mi && mi.Tag is int pct)
            {
                mi.Checked = s.NormalDimPercent == pct;
            }
        }

        _progressiveDurationMenu.Visible = s.DimmingMode == DimmingMode.ProgressiveBlackout;
        _progressiveDurationMenu.Text =
            $"&Blackout Ramp Duration ({AppSettings.FormatDuration(s.ProgressiveDurationSeconds)})";
        foreach (ToolStripItem item in _progressiveDurationMenu.DropDownItems)
        {
            if (item is ToolStripMenuItem mi && mi.Tag is int seconds)
            {
                mi.Checked = s.ProgressiveDurationSeconds == seconds;
            }
        }

        _deepBlackoutItem.Visible = s.DimmingMode == DimmingMode.TwoStage;
        _deepBlackoutItem.Checked = s.DeepBlackoutEnabled;
        _keyboardWakeItem.Checked = s.SmartKeyboardWakeEnabled;
        _fullscreenBypassItem.Checked = s.FullscreenBypassEnabled;
        _taskbarCutoutItem.Checked = s.TaskbarCutoutEnabled;

        _themeMenu.Text = s.ThemeMode switch
        {
            AppThemeMode.Light => "&Theme (Light)",
            AppThemeMode.Dark => "&Theme (Dark)",
            _ => "&Theme (System)"
        };
        _themeSystemItem.Checked = s.ThemeMode == AppThemeMode.System;
        _themeLightItem.Checked = s.ThemeMode == AppThemeMode.Light;
        _themeDarkItem.Checked = s.ThemeMode == AppThemeMode.Dark;
    }

    private void UpdateStatusDisplay()
    {
        MonitorInfo? target = _controller.TargetMonitor;
        string targetName = target is not null
            ? target.ShortName
            : (_controller.TargetResolution.SelectionKind == TargetSelectionKind.ManualDisconnected
                ? "Saved Display"
                : "No Display");
        string stateText = _controller.GetStateSummary();

        string fullStatus = $"{targetName}: {stateText}";
        string truncatedStatus = TruncateWithEllipsis(fullStatus, 58);
        bool statusTextChanged = !string.Equals(_statusItem.Text, truncatedStatus, StringComparison.Ordinal);
        if (statusTextChanged)
        {
            _statusItem.Text = truncatedStatus;
        }

        // NotifyIcon.Text has a 63-character limit in Win32 shells; truncate cleanly at word boundaries.
        _notifyIcon.Text = TruncateWithEllipsis($"DimMyOLED — {fullStatus}", 63);

        Icon desiredIcon = _controller.CurrentState switch
        {
            DimmingState.Disabled => _iconPaused,
            DimmingState.NormalDim or DimmingState.ProgressiveDim or DimmingState.DeepBlackout => _iconDimmed,
            _ => _iconBright
        };

        if (!ReferenceEquals(_currentIcon, desiredIcon))
        {
            _currentIcon = desiredIcon;
            _notifyIcon.Icon = desiredIcon;
        }

        if (_menu.Visible && statusTextChanged)
        {
            ApplyMenuMetrics(_menu);
            _menu.Invalidate();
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
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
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
            _boldMenuFont.Dispose();

            _iconBright.Dispose();
            _iconDimmed.Dispose();
            _iconPaused.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Icon CreateTrayIcon(TrayIconState state, bool isDarkTaskbar)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.Transparent);

        Color bezelFill = isDarkTaskbar ? Color.FromArgb(24, 24, 27) : Color.FromArgb(250, 250, 252);
        Color bezelStroke = isDarkTaskbar ? Color.FromArgb(228, 228, 231) : Color.FromArgb(31, 31, 35);

        using var bezelBrush = new SolidBrush(bezelFill);
        using var bezelPen = new Pen(bezelStroke, 2.2f);
        using var standPen = new Pen(bezelStroke, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        var monitorRect = new RectangleF(2f, 3f, 28f, 20f);
        using (GraphicsPath monitorPath = ThemeManager.CreateRoundedRectPath(monitorRect, 3.5f))
        {
            g.FillPath(bezelBrush, monitorPath);
            g.DrawPath(bezelPen, monitorPath);
        }
        g.DrawLine(standPen, 16, 23, 16, 28);
        g.DrawLine(standPen, 9, 28, 23, 28);

        var screenRect = new RectangleF(5f, 6f, 22f, 14f);
        using GraphicsPath screenPath = ThemeManager.CreateRoundedRectPath(screenRect, 1.5f);

        switch (state)
        {
            case TrayIconState.Bright:
            {
                using var screenGlow = new SolidBrush(Color.FromArgb(0, 95, 184));
                using var coreGlow = new SolidBrush(Color.FromArgb(96, 205, 255));
                using var centerDot = new SolidBrush(Color.FromArgb(232, 243, 252));
                g.FillPath(screenGlow, screenPath);
                g.FillEllipse(coreGlow, 10, 7, 12, 12);
                g.FillEllipse(centerDot, 13, 10, 6, 6);
                break;
            }
            case TrayIconState.Dimmed:
            {
                using var obsidianBrush = new SolidBrush(Color.Black);
                using var moonBrush = new SolidBrush(Color.FromArgb(252, 205, 42));
                g.FillPath(obsidianBrush, screenPath);
                g.FillEllipse(moonBrush, 10, 7, 12, 12);
                g.FillEllipse(obsidianBrush, 14, 6, 11, 11);
                break;
            }
            case TrayIconState.Paused:
            {
                using var screenBg = new SolidBrush(isDarkTaskbar ? Color.FromArgb(32, 32, 36) : Color.FromArgb(234, 234, 238));
                using var barBrush = new SolidBrush(bezelStroke);
                g.FillPath(screenBg, screenPath);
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

    private sealed class FluentColorTable : ProfessionalColorTable
    {
        public ThemePalette Palette { get; set; }

        public FluentColorTable(ThemePalette palette)
        {
            Palette = palette;
        }

        public override Color MenuBorder => Palette.MenuBorder;
        public override Color MenuItemBorder => Palette.MenuItemHover;
        public override Color MenuItemSelected => Palette.MenuItemHover;
        public override Color MenuItemSelectedGradientBegin => Palette.MenuItemHover;
        public override Color MenuItemSelectedGradientEnd => Palette.MenuItemHover;
        public override Color MenuStripGradientBegin => Palette.MenuBackground;
        public override Color MenuStripGradientEnd => Palette.MenuBackground;
        public override Color ToolStripDropDownBackground => Palette.MenuBackground;
        public override Color ImageMarginGradientBegin => Palette.MenuBackground;
        public override Color ImageMarginGradientMiddle => Palette.MenuBackground;
        public override Color ImageMarginGradientEnd => Palette.MenuBackground;
        public override Color SeparatorDark => Palette.Divider;
        public override Color SeparatorLight => Palette.Divider;
        public override Color CheckBackground => Palette.MenuBackground;
        public override Color CheckSelectedBackground => Palette.MenuItemHover;
        public override Color CheckPressedBackground => Palette.MenuItemHover;
    }

    private sealed class FluentMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly FluentColorTable _table;
        private readonly ToolStripMenuItem _statusItem;
        private readonly HashSet<ToolStripMenuItem> _radioItems;
        private readonly Func<DimmingState> _getState;

        public ThemePalette Palette
        {
            get => _table.Palette;
            set => _table.Palette = value;
        }

        public FluentMenuRenderer(
            ThemePalette palette,
            ToolStripMenuItem statusItem,
            HashSet<ToolStripMenuItem> radioItems,
            Func<DimmingState> getState)
            : this(new FluentColorTable(palette), statusItem, radioItems, getState)
        {
        }

        private FluentMenuRenderer(
            FluentColorTable table,
            ToolStripMenuItem statusItem,
            HashSet<ToolStripMenuItem> radioItems,
            Func<DimmingState> getState)
            : base(table)
        {
            _table = table;
            _statusItem = statusItem;
            _radioItems = radioItems;
            _getState = getState;
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Palette.MenuBackground);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Palette.MenuBackground);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (ThemeManager.IsWindows11OrLater)
            {
                return;
            }

            Rectangle bounds = e.AffectedBounds;
            if (bounds.Width <= 1 || bounds.Height <= 1)
            {
                return;
            }
            using var pen = new Pen(Palette.MenuBorder, 1f);
            e.Graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        }

        private static int GetVisibleItemWidth(ToolStrip? strip, ToolStripItem item) =>
            strip is not null && strip.ClientSize.Width > 0
                ? Math.Min(item.Width, Math.Max(1, strip.ClientSize.Width - item.Bounds.X))
                : item.Width;

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item is null)
            {
                return;
            }

            ToolStrip? strip = e.ToolStrip ?? e.Item.Owner;
            float scale = GetEffectiveScale(strip);

            if (ReferenceEquals(e.Item, _statusItem))
            {
                Color dotColor = _getState() switch
                {
                    DimmingState.Disabled or DimmingState.Lingering => Palette.TextSecondary,
                    DimmingState.NormalDim or DimmingState.ProgressiveDim or DimmingState.DeepBlackout => Palette.PillDimFg,
                    _ => Palette.Accent
                };

                float cx = GetGutterCenterX(scale);
                float dotSize = 6.5f * scale;
                float dotX = cx - dotSize / 2f;
                float dotY = (e.Item.Height - dotSize) / 2f;

                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var dotBrush = new SolidBrush(dotColor);
                e.Graphics.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);
                return;
            }

            if (e.Item.Enabled && (e.Item.Selected || e.Item.Pressed))
            {
                int itemWidth = GetVisibleItemWidth(strip, e.Item);
                float insetX = GetHoverInsetX(scale);
                float insetY = 1f * scale;
                var rect = new RectangleF(
                    insetX,
                    insetY,
                    Math.Max(1f, itemWidth - insetX * 2f),
                    Math.Max(1f, e.Item.Height - insetY * 2f));
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using GraphicsPath path = ThemeManager.CreateRoundedRectPath(rect, 4f * scale);
                Color fill = e.Item.Pressed ? Palette.ControlPressedFill : Palette.MenuItemHover;
                using var brush = new SolidBrush(fill);
                e.Graphics.FillPath(brush, path);
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            float scale = GetEffectiveScale(e.ToolStrip);
            int itemWidth = GetVisibleItemWidth(e.ToolStrip, e.Item);
            float inset = 10f * scale;
            float y = e.Item.Height / 2f;
            using var pen = new Pen(Palette.Divider, Math.Max(1f, scale * 0.75f));
            e.Graphics.DrawLine(pen, inset, y, Math.Max(inset, itemWidth - inset), y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item is null)
            {
                e.TextColor = Palette.TextPrimary;
                base.OnRenderItemText(e);
                return;
            }

            Color textColor = ReferenceEquals(e.Item, _statusItem)
                ? Palette.TextSecondary
                : (e.Item.Enabled ? Palette.TextPrimary : Palette.TextDisabled);

            ToolStrip? strip = e.ToolStrip ?? e.Item.Owner;
            float scale = GetEffectiveScale(strip);
            int itemWidth = GetVisibleItemWidth(strip, e.Item);
            bool hasDropDown = e.Item is ToolStripMenuItem mi && mi.HasDropDownItems;
            int textLeft = (int)Math.Round(GetTextLeft(scale));
            int rightReserve = (int)Math.Round(GetRightReservedWidth(hasDropDown, scale));
            var textRect = new Rectangle(
                textLeft,
                0,
                Math.Max(1, itemWidth - textLeft - rightReserve),
                e.Item.Height);

            TextFormatFlags format = (e.TextFormat & ~(TextFormatFlags.Top | TextFormatFlags.Bottom | TextFormatFlags.HorizontalCenter | TextFormatFlags.Right))
                | TextFormatFlags.Left
                | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis;

            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, textRect, textColor, format);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            Rectangle rect = e.ArrowRectangle;
            if (e.Item is null && (rect.Width <= 0 || rect.Height <= 0))
            {
                return;
            }

            ToolStrip? strip = e.Item?.Owner;
            float scale = GetEffectiveScale(strip);
            float cx = e.Item is not null
                ? GetVisibleItemWidth(strip, e.Item) - GetArrowCenterOffsetFromRight(scale)
                : rect.X + rect.Width / 2f;
            float cy = e.Item is not null
                ? e.Item.Height / 2f
                : rect.Y + rect.Height / 2f;
            float halfH = 3.6f * scale;
            float halfW = 2.2f * scale;
            Color color = e.Item?.Enabled == false
                ? Palette.TextDisabled
                : Palette.TextSecondary;

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(color, Math.Max(1.3f, 1.35f * scale))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            e.Graphics.DrawLines(pen,
            [
                new PointF(cx - halfW * 0.5f, cy - halfH),
                new PointF(cx + halfW * 0.7f, cy),
                new PointF(cx - halfW * 0.5f, cy + halfH)
            ]);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle rect = e.ImageRectangle;
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            ToolStrip? strip = e.ToolStrip ?? e.Item?.Owner;
            float scale = GetEffectiveScale(strip);
            float cx = GetGutterCenterX(scale);
            float cy = e.Item is not null ? e.Item.Height / 2f : rect.Y + rect.Height / 2f;

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            if (e.Item is ToolStripMenuItem mi && _radioItems.Contains(mi))
            {
                float dotSize = 5.5f * scale;
                float dx = cx - dotSize / 2f;
                float dy = cy - dotSize / 2f;
                using var dotBrush = new SolidBrush(Palette.Accent);
                e.Graphics.FillEllipse(dotBrush, dx, dy, dotSize, dotSize);
                return;
            }

            float r = 4.2f * scale;
            using var pen = new Pen(Palette.Accent, Math.Max(1.6f, 1.7f * scale))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            e.Graphics.DrawLines(pen,
            [
                new PointF(cx - r, cy + r * 0.05f),
                new PointF(cx - r * 0.25f, cy + r * 0.78f),
                new PointF(cx + r, cy - r * 0.65f)
            ]);
        }
    }
}
