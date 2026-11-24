using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace DimMyOLED;

internal enum DimmingState
{
    Disabled,
    ActiveBright,
    Lingering,
    NormalDim,
    DeepBlackout
}

internal enum ActiveWakeReason
{
    None,
    Paused,
    TimedPause,
    SingleMonitorStandby,
    CursorOnTarget,
    KeyboardFocus,
    FullscreenApp,
    PreviewActive
}

internal enum PreviewMode
{
    None,
    NormalDim,
    DeepBlackout
}

internal sealed class DimmingController : IDisposable
{
    private const int SteadyIntervalMs = 33;
    private const int FadeIntervalMs = 16;
    private const int SaveDebounceMs = 300;
    private const double WakeFadeMs = 150.0;
    private const double NormalDimFadeMs = 350.0;
    private const double DeepBlackoutFadeMs = 800.0;
    private const double FullscreenPollIntervalMs = 1000.0;
    private const int KeyboardWakeMouseClearDistanceSq = 15 * 15;

    private static readonly HashSet<string> IgnoredFullscreenClasses = new(StringComparer.Ordinal)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        OledOverlayWindow.OverlayClassName
    };

    private readonly SynchronizationContext _uiContext;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly System.Windows.Forms.Timer _saveDebounceTimer;
    private readonly NativeMethods.WinEventDelegate _winEventDelegate;
    private IntPtr _winEventHook;

    private AppSettings _settings;
    private List<MonitorInfo> _monitors = [];
    private MonitorInfo? _targetMonitor;
    private OledOverlayWindow? _overlay;
    private MonitorIdentifyForm? _identifyForm;

    private DimmingState _state = DimmingState.ActiveBright;
    private ActiveWakeReason _wakeReason = ActiveWakeReason.None;
    private DateTime _lastActiveUtc = DateTime.UtcNow;
    private DateTime _lastFullscreenCheckUtc = DateTime.MinValue;
    private bool _hasFullscreenOnTarget;

    private DateTime? _pausedUntilUtc;
    private int _lastReportedPauseMinutes = -1;
    private PreviewMode _previewMode = PreviewMode.None;
    private DateTime _previewUntilUtc = DateTime.MinValue;
    private bool _hasPendingDiskSave;

    private bool _keyboardWakeLatched;
    private NativeMethods.POINT _mousePosAtKeyboardWake;

    private byte _fadeStartAlpha;
    private byte _fadeTargetAlpha;
    private byte _currentAlpha;
    private long _fadeStartTimestamp;
    private double _fadeDurationMs;

    private bool _disposed;

    public event Action? StatusChanged;
    public event Action? SettingsChanged;

    public DimmingState CurrentState => _state;
    public ActiveWakeReason WakeReason => _wakeReason;
    public int CurrentDimPercent => (int)Math.Round(_currentAlpha / 255.0 * 100.0);
    public MonitorInfo? TargetMonitor => _targetMonitor;
    public IReadOnlyList<MonitorInfo> Monitors => _monitors;
    public AppSettings Settings => _settings;
    public bool IsSingleMonitorMode => _monitors.Count <= 1;
    public DateTime? PausedUntilUtc => _pausedUntilUtc;
    public TimeSpan? RemainingPauseTime => _pausedUntilUtc is DateTime u && u > DateTime.UtcNow ? u - DateTime.UtcNow : null;
    public bool IsTimedPauseActive => _pausedUntilUtc is DateTime u && u > DateTime.UtcNow;
    public bool IsPreviewActive => _previewMode != PreviewMode.None && DateTime.UtcNow < _previewUntilUtc;
    public PreviewMode CurrentPreviewMode => IsPreviewActive ? _previewMode : PreviewMode.None;

    public string GetStateSummary() => _state switch
    {
        DimmingState.Disabled when IsTimedPauseActive =>
            $"Paused ({Math.Max(1, (int)Math.Ceiling(RemainingPauseTime!.Value.TotalMinutes))}m left)",
        DimmingState.Disabled => "Paused",
        DimmingState.ActiveBright => _wakeReason switch
        {
            ActiveWakeReason.SingleMonitorStandby => "Standby — Single monitor",
            ActiveWakeReason.FullscreenApp => "Bright — Fullscreen app",
            ActiveWakeReason.KeyboardFocus => "Bright — Keyboard focus",
            ActiveWakeReason.CursorOnTarget => "Bright — Cursor on screen",
            _ => "Bright (0%)"
        },
        DimmingState.Lingering => "Lingering (0%)",
        DimmingState.NormalDim when _wakeReason == ActiveWakeReason.PreviewActive =>
            $"Previewing ({CurrentDimPercent}%)",
        DimmingState.NormalDim => $"Dimmed ({CurrentDimPercent}%)",
        DimmingState.DeepBlackout when _wakeReason == ActiveWakeReason.PreviewActive =>
            $"Previewing Blackout ({CurrentDimPercent}%)",
        DimmingState.DeepBlackout => $"Blackout ({CurrentDimPercent}%)",
        _ => "Active"
    };

    public DimmingController(AppSettings settings)
    {
        _settings = settings.Clone();
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _winEventDelegate = OnWinEvent;
        _winEventHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _saveDebounceTimer = new System.Windows.Forms.Timer
        {
            Interval = SaveDebounceMs
        };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            FlushPendingDiskSave();
        };

        RefreshMonitors();

        _timer = new System.Windows.Forms.Timer
        {
            Interval = SteadyIntervalMs
        };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public bool UpdateSettings(AppSettings updatedSettings, bool persist = true, bool deferDiskSave = false) =>
        UpdateSettings(updatedSettings, out _, persist, deferDiskSave);

    public bool UpdateSettings(
        AppSettings updatedSettings,
        out string? errorMessage,
        bool persist = true,
        bool deferDiskSave = false)
    {
        errorMessage = null;
        AppSettings next = updatedSettings.Clone();

        bool monitorPreferenceChanged = !string.Equals(
            _settings.PreferredMonitorId,
            next.PreferredMonitorId,
            StringComparison.OrdinalIgnoreCase);
        bool taskbarCutoutChanged = _settings.TaskbarCutoutEnabled != next.TaskbarCutoutEnabled;
        bool startWithWindowsChanged = _settings.StartWithWindows != next.StartWithWindows;
        bool wasDisabled = !_settings.Enabled;

        if (!next.Enabled || (wasDisabled && next.Enabled))
        {
            _pausedUntilUtc = null;
            _lastReportedPauseMinutes = -1;
        }

        if (!next.Enabled && _previewMode != PreviewMode.None)
        {
            _previewMode = PreviewMode.None;
            _previewUntilUtc = DateTime.MinValue;
        }

        bool success = true;
        if (startWithWindowsChanged && !next.SyncStartWithWindows(out string? regError))
        {
            next.StartWithWindows = _settings.StartWithWindows;
            errorMessage = regError;
            success = false;
        }

        _settings = next;
        if (persist)
        {
            if (deferDiskSave)
            {
                _hasPendingDiskSave = true;
                _saveDebounceTimer.Stop();
                _saveDebounceTimer.Start();
            }
            else
            {
                _saveDebounceTimer.Stop();
                _hasPendingDiskSave = false;
                if (!_settings.TrySave(out string? saveErr) && errorMessage is null)
                {
                    errorMessage = saveErr;
                    success = false;
                }
            }
        }

        if (monitorPreferenceChanged)
        {
            RefreshMonitors();
        }
        else if (taskbarCutoutChanged && _overlay is not null && _targetMonitor is not null)
        {
            _overlay.UpdateRegion(_targetMonitor, _settings.TaskbarCutoutEnabled);
        }

        if (!_settings.SmartKeyboardWakeEnabled)
        {
            _keyboardWakeLatched = false;
        }

        SettingsChanged?.Invoke();
        EvaluateState(DateTime.UtcNow, forceNotification: true);
        return success;
    }

    public void PauseFor(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            ResumeFromPause();
            return;
        }

        _pausedUntilUtc = DateTime.UtcNow + duration;
        _lastReportedPauseMinutes = Math.Max(1, (int)Math.Ceiling(duration.TotalMinutes));
        _previewMode = PreviewMode.None;
        _previewUntilUtc = DateTime.MinValue;

        SettingsChanged?.Invoke();
        EvaluateState(DateTime.UtcNow, forceNotification: true);
    }

    public void ResumeFromPause()
    {
        _pausedUntilUtc = null;
        _lastReportedPauseMinutes = -1;
        _lastActiveUtc = DateTime.UtcNow;

        if (!_settings.Enabled)
        {
            var next = _settings.Clone();
            next.Enabled = true;
            UpdateSettings(next, persist: true, deferDiskSave: false);
            return;
        }

        SettingsChanged?.Invoke();
        EvaluateState(DateTime.UtcNow, forceNotification: true);
    }

    public void TriggerPreview(PreviewMode mode, double durationSeconds = 3.0)
    {
        if (mode == PreviewMode.None || durationSeconds <= 0.0)
        {
            CancelPreview();
            return;
        }

        _previewMode = mode;
        _previewUntilUtc = DateTime.UtcNow.AddSeconds(durationSeconds);
        EvaluateState(DateTime.UtcNow, forceNotification: true);
    }

    public void CancelPreview()
    {
        if (_previewMode == PreviewMode.None)
        {
            return;
        }

        _previewMode = PreviewMode.None;
        _previewUntilUtc = DateTime.MinValue;
        _lastActiveUtc = DateTime.UtcNow;
        EvaluateState(DateTime.UtcNow, forceNotification: true);
    }

    public void IdentifyTargetMonitor()
    {
        if (_disposed || _targetMonitor is null)
        {
            return;
        }

        if (_identifyForm is not null && !_identifyForm.IsDisposed)
        {
            _identifyForm.Close();
            _identifyForm.Dispose();
        }

        _identifyForm = new MonitorIdentifyForm(_targetMonitor);
        _identifyForm.FormClosed += (_, _) => _identifyForm = null;
        _identifyForm.Show();
    }

    public void RefreshMonitors()
    {
        _monitors = MonitorDetector.GetMonitors();
        MonitorInfo? nextTarget = MonitorDetector.ResolveTargetMonitor(_settings, _monitors);

        if (nextTarget is null)
        {
            _overlay?.Dispose();
            _overlay = null;
            _targetMonitor = null;
            _currentAlpha = 0;
            _fadeTargetAlpha = 0;
            StatusChanged?.Invoke();
            return;
        }

        bool recreated = false;
        if (_overlay is null)
        {
            _overlay = new OledOverlayWindow(nextTarget);
            recreated = true;
        }
        else
        {
            _overlay.UpdateBounds(nextTarget);
        }

        bool targetChanged = _targetMonitor is null ||
                             _targetMonitor.HMonitor != nextTarget.HMonitor ||
                             !string.Equals(_targetMonitor.DeviceName, nextTarget.DeviceName, StringComparison.OrdinalIgnoreCase);

        _targetMonitor = nextTarget;
        _overlay.UpdateRegion(nextTarget, _settings.TaskbarCutoutEnabled);

        if (recreated || targetChanged)
        {
            _keyboardWakeLatched = false;
            _hasFullscreenOnTarget = false;
            _lastActiveUtc = DateTime.UtcNow;
            _lastFullscreenCheckUtc = DateTime.MinValue;
        }

        StatusChanged?.Invoke();
    }

    private void FlushPendingDiskSave()
    {
        if (_hasPendingDiskSave)
        {
            _hasPendingDiskSave = false;
            _settings.TrySave(out _);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _uiContext.Post(_ =>
        {
            if (!_disposed)
            {
                RefreshMonitors();
                SettingsChanged?.Invoke();
                EvaluateState(DateTime.UtcNow, forceNotification: true);
            }
        }, null);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || eventType != NativeMethods.EVENT_SYSTEM_FOREGROUND || _targetMonitor is null)
        {
            return;
        }

        if (hwnd == IntPtr.Zero || (_overlay is not null && hwnd == _overlay.Handle))
        {
            return;
        }

        IntPtr fgMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONULL);
        bool fgOnTarget = fgMonitor == _targetMonitor.HMonitor && !IsIgnoredForegroundWindow(hwnd);

        NativeMethods.GetCursorPos(out NativeMethods.POINT pt);
        bool cursorOnTarget = _targetMonitor.Bounds.Contains(pt.X, pt.Y);

        if (fgOnTarget && !cursorOnTarget && _settings.SmartKeyboardWakeEnabled)
        {
            _keyboardWakeLatched = true;
            _mousePosAtKeyboardWake = pt;
        }
        else
        {
            _keyboardWakeLatched = false;
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        EvaluateState(DateTime.UtcNow, forceNotification: false);
    }

    private void EvaluateState(DateTime nowUtc, bool forceNotification)
    {
        if (_targetMonitor is null || _overlay is null)
        {
            return;
        }

        DimmingState previousState = _state;
        ActiveWakeReason previousWakeReason = _wakeReason;
        byte previousAlpha = _currentAlpha;

        bool pauseExpired = false;
        bool pauseMinuteChanged = false;
        if (_pausedUntilUtc is DateTime pausedUntil)
        {
            TimeSpan remaining = pausedUntil - nowUtc;
            if (remaining <= TimeSpan.Zero)
            {
                _pausedUntilUtc = null;
                _lastReportedPauseMinutes = -1;
                _lastActiveUtc = nowUtc;
                pauseExpired = true;
            }
            else
            {
                int remainingMinutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
                if (remainingMinutes != _lastReportedPauseMinutes)
                {
                    _lastReportedPauseMinutes = remainingMinutes;
                    pauseMinuteChanged = true;
                }
            }
        }

        bool previewExpired = false;
        if (_previewMode != PreviewMode.None && nowUtc >= _previewUntilUtc)
        {
            _previewMode = PreviewMode.None;
            _previewUntilUtc = DateTime.MinValue;
            _lastActiveUtc = nowUtc;
            previewExpired = true;
        }

        if (!_settings.Enabled)
        {
            _state = DimmingState.Disabled;
            _wakeReason = ActiveWakeReason.Paused;
            _keyboardWakeLatched = false;
            SetFadeTarget(0, WakeFadeMs);
        }
        else if (IsTimedPauseActive)
        {
            _state = DimmingState.Disabled;
            _wakeReason = ActiveWakeReason.TimedPause;
            _keyboardWakeLatched = false;
            SetFadeTarget(0, WakeFadeMs);
        }
        else if (_previewMode != PreviewMode.None)
        {
            _wakeReason = ActiveWakeReason.PreviewActive;
            if (_previewMode == PreviewMode.DeepBlackout)
            {
                _state = DimmingState.DeepBlackout;
                SetFadeTarget(PercentToAlpha(_settings.DeepBlackoutPercent), WakeFadeMs);
            }
            else
            {
                _state = DimmingState.NormalDim;
                SetFadeTarget(PercentToAlpha(_settings.NormalDimPercent), WakeFadeMs);
            }
        }
        else if (_monitors.Count <= 1)
        {
            _state = DimmingState.ActiveBright;
            _wakeReason = ActiveWakeReason.SingleMonitorStandby;
            _keyboardWakeLatched = false;
            _hasFullscreenOnTarget = false;
            _lastActiveUtc = nowUtc;
            SetFadeTarget(0, WakeFadeMs);
        }
        else
        {
            NativeMethods.GetCursorPos(out NativeMethods.POINT pt);
            bool isCursorOnTarget = _targetMonitor.Bounds.Contains(pt.X, pt.Y);

            if (isCursorOnTarget)
            {
                // Cursor tracking is directly in control while on the OLED screen.
                _keyboardWakeLatched = false;
            }
            else if (_keyboardWakeLatched)
            {
                if (!_settings.SmartKeyboardWakeEnabled || !IsForegroundStillOnTarget(_targetMonitor.HMonitor))
                {
                    _keyboardWakeLatched = false;
                }
                else
                {
                    int dx = pt.X - _mousePosAtKeyboardWake.X;
                    int dy = pt.Y - _mousePosAtKeyboardWake.Y;
                    if ((dx * dx) + (dy * dy) > KeyboardWakeMouseClearDistanceSq)
                    {
                        _keyboardWakeLatched = false;
                    }
                }
            }

            if (_settings.FullscreenBypassEnabled)
            {
                if ((nowUtc - _lastFullscreenCheckUtc).TotalMilliseconds >= FullscreenPollIntervalMs)
                {
                    _lastFullscreenCheckUtc = nowUtc;
                    _hasFullscreenOnTarget = CheckFullscreenWindowOnTarget(_targetMonitor);
                }
            }
            else
            {
                _hasFullscreenOnTarget = false;
            }

            bool fullscreenWake = _settings.FullscreenBypassEnabled && _hasFullscreenOnTarget;
            bool keyboardWake = _settings.SmartKeyboardWakeEnabled && _keyboardWakeLatched;

            if (isCursorOnTarget || fullscreenWake || keyboardWake)
            {
                _state = DimmingState.ActiveBright;
                _wakeReason = isCursorOnTarget
                    ? ActiveWakeReason.CursorOnTarget
                    : (fullscreenWake ? ActiveWakeReason.FullscreenApp : ActiveWakeReason.KeyboardFocus);
                _lastActiveUtc = nowUtc;
                SetFadeTarget(0, WakeFadeMs);
            }
            else
            {
                _wakeReason = ActiveWakeReason.None;
                double inactiveSeconds = (nowUtc - _lastActiveUtc).TotalSeconds;
                if (inactiveSeconds < _settings.LingerDelaySeconds)
                {
                    _state = DimmingState.Lingering;
                    SetFadeTarget(0, WakeFadeMs);
                }
                else if (_settings.DeepBlackoutEnabled &&
                         inactiveSeconds >= _settings.DeepBlackoutTimeoutMinutes * 60.0)
                {
                    _state = DimmingState.DeepBlackout;
                    SetFadeTarget(PercentToAlpha(_settings.DeepBlackoutPercent), DeepBlackoutFadeMs);
                }
                else
                {
                    _state = DimmingState.NormalDim;
                    SetFadeTarget(PercentToAlpha(_settings.NormalDimPercent), NormalDimFadeMs);
                }
            }
        }

        AdvanceFade();

        if (pauseExpired || pauseMinuteChanged)
        {
            SettingsChanged?.Invoke();
        }

        if (forceNotification ||
            pauseExpired ||
            pauseMinuteChanged ||
            previewExpired ||
            _state != previousState ||
            _wakeReason != previousWakeReason ||
            _currentAlpha != previousAlpha)
        {
            StatusChanged?.Invoke();
        }
    }

    private void SetFadeTarget(byte targetAlpha, double durationMs)
    {
        if (_fadeTargetAlpha == targetAlpha)
        {
            return;
        }

        _fadeStartAlpha = _currentAlpha;
        _fadeTargetAlpha = targetAlpha;
        _fadeStartTimestamp = Stopwatch.GetTimestamp();
        _fadeDurationMs = durationMs;

        if (_timer.Interval != FadeIntervalMs)
        {
            _timer.Interval = FadeIntervalMs;
        }
    }

    private void AdvanceFade()
    {
        if (_overlay is null)
        {
            return;
        }

        if (_currentAlpha == _fadeTargetAlpha)
        {
            if (_timer.Interval != SteadyIntervalMs)
            {
                _timer.Interval = SteadyIntervalMs;
            }
            return;
        }

        double elapsedMs = Stopwatch.GetElapsedTime(_fadeStartTimestamp).TotalMilliseconds;
        double t = _fadeDurationMs <= 0.0 ? 1.0 : Math.Clamp(elapsedMs / _fadeDurationMs, 0.0, 1.0);
        // Smooth ease-out curve for quick, natural transitions.
        double eased = 1.0 - Math.Pow(1.0 - t, 2.0);
        byte nextAlpha = (byte)Math.Round(_fadeStartAlpha + (_fadeTargetAlpha - _fadeStartAlpha) * eased);

        if (t >= 1.0)
        {
            nextAlpha = _fadeTargetAlpha;
        }

        _currentAlpha = nextAlpha;
        _overlay.SetAlpha(nextAlpha);

        if (_currentAlpha == _fadeTargetAlpha && _timer.Interval != SteadyIntervalMs)
        {
            _timer.Interval = SteadyIntervalMs;
        }
        else if (_currentAlpha != _fadeTargetAlpha && _timer.Interval != FadeIntervalMs)
        {
            _timer.Interval = FadeIntervalMs;
        }
    }

    private bool IsForegroundStillOnTarget(IntPtr targetHMonitor)
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || (_overlay is not null && fg == _overlay.Handle))
        {
            return false;
        }

        if (!NativeMethods.IsWindowVisible(fg) || NativeMethods.IsIconic(fg) || NativeMethods.IsWindowCloaked(fg))
        {
            return false;
        }

        if (IsIgnoredForegroundWindow(fg))
        {
            return false;
        }

        return NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONULL) == targetHMonitor;
    }

    private static bool IsIgnoredForegroundWindow(IntPtr hwnd)
    {
        string cls = NativeMethods.GetWindowClassName(hwnd);
        return IgnoredFullscreenClasses.Contains(cls);
    }

    private bool CheckFullscreenWindowOnTarget(MonitorInfo target)
    {
        bool found = false;
        IntPtr overlayHandle = _overlay?.Handle ?? IntPtr.Zero;
        NativeMethods.RECT b = target.Bounds;

        NativeMethods.EnumWindowsProc enumProc = (IntPtr hwnd, IntPtr _) =>
        {
            if (hwnd == overlayHandle)
            {
                return true;
            }

            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsWindowCloaked(hwnd))
            {
                return true;
            }

            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (IgnoredFullscreenClasses.Contains(cls))
            {
                return true;
            }

            if (NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONULL) != target.HMonitor)
            {
                return true;
            }

            if (NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT rc) &&
                rc.Left <= b.Left &&
                rc.Top <= b.Top &&
                rc.Right >= b.Right &&
                rc.Bottom >= b.Bottom)
            {
                found = true;
                return false;
            }

            return true;
        };

        NativeMethods.EnumWindows(enumProc, IntPtr.Zero);
        GC.KeepAlive(enumProc);
        return found;
    }

    private static byte PercentToAlpha(int percent) =>
        (byte)Math.Clamp((int)Math.Round(percent / 100.0 * 255.0), 0, 255);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        _saveDebounceTimer.Stop();
        FlushPendingDiskSave();
        _saveDebounceTimer.Dispose();

        _timer.Stop();
        _timer.Dispose();

        if (_identifyForm is not null && !_identifyForm.IsDisposed)
        {
            _identifyForm.Close();
            _identifyForm.Dispose();
            _identifyForm = null;
        }

        if (_winEventHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }

        _overlay?.Dispose();
        _overlay = null;
    }

    private sealed class MonitorIdentifyForm : Form
    {
        private readonly System.Windows.Forms.Timer _closeTimer;
        private readonly Font _titleFont;
        private readonly Font _detailFont;

        public MonitorIdentifyForm(MonitorInfo target)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(9, 9, 11);
            ForeColor = Color.FromArgb(244, 244, 245);
            AutoScaleMode = AutoScaleMode.None;

            double dpiScale = 1.0;
            if (target.HMonitor != IntPtr.Zero &&
                NativeMethods.GetDpiForMonitor(target.HMonitor, 0, out uint dpiX, out uint _) == 0 &&
                dpiX >= 96)
            {
                dpiScale = dpiX / 96.0;
            }

            int width = (int)Math.Round(400 * dpiScale);
            int height = (int)Math.Round(108 * dpiScale);
            int left = target.Bounds.Left + (target.Bounds.Width - width) / 2;
            int top = target.Bounds.Top + (target.Bounds.Height - height) / 2;
            Bounds = new Rectangle(left, top, width, height);

            _titleFont = new Font("Segoe UI", 14f, FontStyle.Bold);
            _detailFont = new Font("Segoe UI", 10f);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(
                    (int)Math.Round(18 * dpiScale),
                    (int)Math.Round(16 * dpiScale),
                    (int)Math.Round(18 * dpiScale),
                    (int)Math.Round(16 * dpiScale)),
                BackColor = BackColor
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

            var titleLabel = new Label
            {
                Text = $"Target Display: {target.ShortName}",
                Font = _titleFont,
                ForeColor = Color.FromArgb(56, 189, 248),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            string role = target.IsPrimary ? "Primary" : "Secondary";
            var detailLabel = new Label
            {
                Text = $"{target.Bounds.Width} × {target.Bounds.Height}  ·  {role}  ·  DimMyOLED Target",
                Font = _detailFont,
                ForeColor = Color.FromArgb(228, 228, 231),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            layout.Controls.Add(titleLabel, 0, 0);
            layout.Controls.Add(detailLabel, 0, 1);
            Controls.Add(layout);

            Paint += (_, e) =>
            {
                using var pen = new Pen(Color.FromArgb(56, 189, 248), Math.Max(2f, (float)(2.0 * dpiScale)));
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.DrawRectangle(pen, 1, 1, ClientSize.Width - 3, ClientSize.Height - 3);
            };

            _closeTimer = new System.Windows.Forms.Timer { Interval = 2200 };
            _closeTimer.Tick += (_, _) =>
            {
                _closeTimer.Stop();
                Close();
            };
            _closeTimer.Start();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= unchecked((int)(
                    NativeMethods.WS_EX_TOPMOST |
                    NativeMethods.WS_EX_TOOLWINDOW |
                    NativeMethods.WS_EX_NOACTIVATE |
                    NativeMethods.WS_EX_TRANSPARENT));
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int corner = NativeMethods.DWMWCP_ROUND;
            _ = NativeMethods.DwmSetWindowAttribute(
                Handle,
                NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                ref corner,
                sizeof(int));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _closeTimer.Stop();
                _closeTimer.Dispose();
                _titleFont.Dispose();
                _detailFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
