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
    ProgressiveDim,
    DeepBlackout
}

internal enum ActiveWakeReason
{
    None,
    Paused,
    TimedPause,
    SingleMonitorStandby,
    TargetDisconnected,
    CursorOnTarget,
    KeyboardFocus,
    FullscreenApp,
    PreviewActive
}

internal enum PreviewMode
{
    None,
    NormalDim,
    DeepBlackout,
    ProgressiveRamp
}

internal sealed class DimmingController : IDisposable
{
    private const int SteadyIntervalMs = 33;
    private const int FadeIntervalMs = 16;
    private const int SaveDebounceMs = 300;
    private const double WakeFadeMs = 150.0;
    private const double NormalDimFadeMs = 350.0;
    private const double DeepBlackoutFadeMs = 800.0;
    private const double WindowScanPollIntervalMs = 1000.0;
    private const int MinOpenWindowSizePx = 32;
    private const int KeyboardWakeMouseClearDistanceSq = 15 * 15;

    private static readonly HashSet<string> IgnoredFullscreenClasses = new(StringComparer.Ordinal)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        OledOverlayWindow.OverlayClassName
    };

    private static readonly HashSet<string> IgnoredOpenWindowClasses = new(StringComparer.Ordinal)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        OledOverlayWindow.OverlayClassName
    };

    private readonly SynchronizationContext _uiContext;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly System.Windows.Forms.Timer _saveDebounceTimer;
    private readonly NativeMethods.WinEventDelegate _winEventDelegate;
    private IntPtr _winEventHook;

    private AppSettings _settings;
    private List<MonitorInfo> _monitors = [];
    private TargetResolutionResult _targetResolution = new(
        null,
        TargetSelectionKind.NoMonitors,
        OledDetectionConfidence.None,
        "Initializing...");
    private MonitorInfo? _targetMonitor;
    private OledOverlayWindow? _overlay;
    private MonitorIdentifyForm? _identifyForm;

    private DimmingState _state = DimmingState.ActiveBright;
    private ActiveWakeReason _wakeReason = ActiveWakeReason.None;
    private DateTime _lastActiveUtc = DateTime.UtcNow;
    private DateTime _blackoutCountdownStartUtc = DateTime.UtcNow;
    private DateTime _lastWindowScanUtc = DateTime.MinValue;
    private bool _hasFullscreenOnTarget;
    private bool _hasOpenWindowOnTarget;
    private bool _isProgressiveBlackoutDeferred;

    private DateTime? _pausedUntilUtc;
    private int _lastReportedPauseMinutes = -1;
    private PreviewMode _previewMode = PreviewMode.None;
    private DateTime _previewStartUtc = DateTime.MinValue;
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
    public TargetResolutionResult TargetResolution => _targetResolution;
    public IReadOnlyList<MonitorInfo> Monitors => _monitors;
    public AppSettings Settings => _settings;
    public bool IsSingleMonitorMode => _monitors.Count <= 1;
    public DateTime? PausedUntilUtc => _pausedUntilUtc;
    public TimeSpan? RemainingPauseTime => _pausedUntilUtc is DateTime u && u > DateTime.UtcNow ? u - DateTime.UtcNow : null;
    public bool IsTimedPauseActive => _pausedUntilUtc is DateTime u && u > DateTime.UtcNow;
    public bool IsPreviewActive => _previewMode != PreviewMode.None && DateTime.UtcNow < _previewUntilUtc;
    public PreviewMode CurrentPreviewMode => IsPreviewActive ? _previewMode : PreviewMode.None;
    public bool IsBlackoutDeferredByOpenWindow =>
        _wakeReason == ActiveWakeReason.None &&
        _settings.SkipBlackoutWhenWindowOpen &&
        _hasOpenWindowOnTarget &&
        ((_settings.DimmingMode == DimmingMode.TwoStage &&
          _state == DimmingState.NormalDim &&
          _settings.DeepBlackoutEnabled) ||
         (_settings.DimmingMode == DimmingMode.ProgressiveBlackout &&
          _state == DimmingState.ProgressiveDim &&
          _isProgressiveBlackoutDeferred));

    public string GetStateSummary() => _state switch
    {
        DimmingState.Disabled when IsTimedPauseActive =>
            $"Paused ({Math.Max(1, (int)Math.Ceiling(RemainingPauseTime!.Value.TotalMinutes))}m left)",
        DimmingState.Disabled => "Paused",
        DimmingState.ActiveBright => _wakeReason switch
        {
            ActiveWakeReason.SingleMonitorStandby => "Standby — Single monitor",
            ActiveWakeReason.TargetDisconnected => "Standby — Display disconnected",
            ActiveWakeReason.FullscreenApp => "Bright — Fullscreen app",
            ActiveWakeReason.KeyboardFocus => "Bright — Keyboard focus",
            ActiveWakeReason.CursorOnTarget => "Bright — Cursor on screen",
            _ => "Bright (0%)"
        },
        DimmingState.Lingering => "Lingering (0%)",
        DimmingState.NormalDim when _wakeReason == ActiveWakeReason.PreviewActive =>
            $"Previewing ({CurrentDimPercent}%)",
        DimmingState.NormalDim when IsBlackoutDeferredByOpenWindow =>
            $"Dimmed ({CurrentDimPercent}%) — Window open",
        DimmingState.NormalDim => $"Dimmed ({CurrentDimPercent}%)",
        DimmingState.ProgressiveDim when _wakeReason == ActiveWakeReason.PreviewActive =>
            $"Previewing Ramp ({CurrentDimPercent}%)",
        DimmingState.ProgressiveDim when IsBlackoutDeferredByOpenWindow =>
            $"Dimmed ({CurrentDimPercent}%) — Window open",
        DimmingState.ProgressiveDim => $"Dimming ({CurrentDimPercent}%)",
        DimmingState.DeepBlackout when _wakeReason == ActiveWakeReason.PreviewActive =>
            $"Previewing Blackout ({CurrentDimPercent}%)",
        DimmingState.DeepBlackout when _settings.DimmingMode == DimmingMode.ProgressiveBlackout =>
            $"Full Blackout ({CurrentDimPercent}%)",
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
            StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                _settings.PreferredMonitorSerial,
                next.PreferredMonitorSerial,
                StringComparison.OrdinalIgnoreCase);
        bool dimmingModeChanged = _settings.DimmingMode != next.DimmingMode;
        bool taskbarCutoutChanged = _settings.TaskbarCutoutEnabled != next.TaskbarCutoutEnabled;
        bool startWithWindowsChanged = _settings.StartWithWindows != next.StartWithWindows;
        bool deepBlackoutEnabledChanged = _settings.DeepBlackoutEnabled != next.DeepBlackoutEnabled;
        bool fullscreenBypassChanged = _settings.FullscreenBypassEnabled != next.FullscreenBypassEnabled;
        bool skipBlackoutChanged = _settings.SkipBlackoutWhenWindowOpen != next.SkipBlackoutWhenWindowOpen;
        bool wasDisabled = !_settings.Enabled;

        if (!next.Enabled || (wasDisabled && next.Enabled))
        {
            _pausedUntilUtc = null;
            _lastReportedPauseMinutes = -1;
        }

        if ((!next.Enabled || dimmingModeChanged) && _previewMode != PreviewMode.None)
        {
            _previewMode = PreviewMode.None;
            _previewStartUtc = DateTime.MinValue;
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

        if (deepBlackoutEnabledChanged && next.DeepBlackoutEnabled)
        {
            _blackoutCountdownStartUtc = DateTime.UtcNow;
        }

        if (dimmingModeChanged)
        {
            DateTime nowUtc = DateTime.UtcNow;
            _lastActiveUtc = nowUtc;
            _blackoutCountdownStartUtc = nowUtc;
            _lastWindowScanUtc = DateTime.MinValue;
        }
        else if (deepBlackoutEnabledChanged || fullscreenBypassChanged || skipBlackoutChanged)
        {
            _lastWindowScanUtc = DateTime.MinValue;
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
        _previewStartUtc = DateTime.MinValue;
        _previewUntilUtc = DateTime.MinValue;

        SettingsChanged?.Invoke();
        EvaluateState(DateTime.UtcNow, forceNotification: true);
    }

    public void ResumeFromPause()
    {
        _pausedUntilUtc = null;
        _lastReportedPauseMinutes = -1;
        DateTime nowUtc = DateTime.UtcNow;
        _lastActiveUtc = nowUtc;
        _blackoutCountdownStartUtc = nowUtc;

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

        DateTime nowUtc = DateTime.UtcNow;
        _previewMode = mode;
        _previewStartUtc = nowUtc;
        _previewUntilUtc = nowUtc.AddSeconds(durationSeconds);
        EvaluateState(nowUtc, forceNotification: true);
    }

    public void CancelPreview()
    {
        if (_previewMode == PreviewMode.None)
        {
            return;
        }

        _previewMode = PreviewMode.None;
        _previewStartUtc = DateTime.MinValue;
        _previewUntilUtc = DateTime.MinValue;
        DateTime nowUtc = DateTime.UtcNow;
        _lastActiveUtc = nowUtc;
        _blackoutCountdownStartUtc = nowUtc;
        EvaluateState(nowUtc, forceNotification: true);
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

        _identifyForm = new MonitorIdentifyForm(_targetMonitor, ThemeManager.GetPalette(_settings.ThemeMode));
        _identifyForm.FormClosed += (_, _) => _identifyForm = null;
        _identifyForm.Show();
    }

    public void RefreshMonitors()
    {
        _monitors = MonitorDetector.GetMonitors();
        _targetResolution = MonitorDetector.ResolveTarget(_settings, _monitors);
        MonitorInfo? nextTarget = _targetResolution.Monitor;

        if (nextTarget is null)
        {
            _overlay?.Dispose();
            _overlay = null;
            _targetMonitor = null;
            _currentAlpha = 0;
            _fadeTargetAlpha = 0;
            _fadeStartAlpha = 0;
            _state = (!_settings.Enabled || IsTimedPauseActive) ? DimmingState.Disabled : DimmingState.ActiveBright;
            _wakeReason = !_settings.Enabled
                ? ActiveWakeReason.Paused
                : (IsTimedPauseActive
                    ? ActiveWakeReason.TimedPause
                    : (_targetResolution.SelectionKind == TargetSelectionKind.ManualDisconnected
                        ? ActiveWakeReason.TargetDisconnected
                        : ActiveWakeReason.None));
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
            _hasOpenWindowOnTarget = false;
            DateTime nowUtc = DateTime.UtcNow;
            _lastActiveUtc = nowUtc;
            _blackoutCountdownStartUtc = nowUtc;
            _lastWindowScanUtc = DateTime.MinValue;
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
            DimmingState prevState = _state;
            ActiveWakeReason prevReason = _wakeReason;
            bool disconnectedPauseExpired = false;
            bool disconnectedPauseMinuteChanged = false;

            if (_pausedUntilUtc is DateTime pausedUntilEmpty)
            {
                TimeSpan remaining = pausedUntilEmpty - nowUtc;
                if (remaining <= TimeSpan.Zero)
                {
                    _pausedUntilUtc = null;
                    _lastReportedPauseMinutes = -1;
                    disconnectedPauseExpired = true;
                }
                else
                {
                    int remainingMinutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
                    if (remainingMinutes != _lastReportedPauseMinutes)
                    {
                        _lastReportedPauseMinutes = remainingMinutes;
                        disconnectedPauseMinuteChanged = true;
                    }
                }
            }

            _state = (!_settings.Enabled || IsTimedPauseActive) ? DimmingState.Disabled : DimmingState.ActiveBright;
            _wakeReason = !_settings.Enabled
                ? ActiveWakeReason.Paused
                : (IsTimedPauseActive
                    ? ActiveWakeReason.TimedPause
                    : (_targetResolution.SelectionKind == TargetSelectionKind.ManualDisconnected
                        ? ActiveWakeReason.TargetDisconnected
                        : ActiveWakeReason.None));

            if (disconnectedPauseExpired || disconnectedPauseMinuteChanged)
            {
                SettingsChanged?.Invoke();
            }

            if (forceNotification ||
                disconnectedPauseExpired ||
                disconnectedPauseMinuteChanged ||
                _state != prevState ||
                _wakeReason != prevReason)
            {
                StatusChanged?.Invoke();
            }
            return;
        }

        DimmingState previousState = _state;
        ActiveWakeReason previousWakeReason = _wakeReason;
        byte previousAlpha = _currentAlpha;
        bool previousBlackoutDeferred = IsBlackoutDeferredByOpenWindow;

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
                _blackoutCountdownStartUtc = nowUtc;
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
            _previewStartUtc = DateTime.MinValue;
            _previewUntilUtc = DateTime.MinValue;
            _lastActiveUtc = nowUtc;
            _blackoutCountdownStartUtc = nowUtc;
            previewExpired = true;
        }

        bool keepFastInterval = false;

        if (!_settings.Enabled)
        {
            _state = DimmingState.Disabled;
            _wakeReason = ActiveWakeReason.Paused;
            _keyboardWakeLatched = false;
            _blackoutCountdownStartUtc = nowUtc;
            SetFadeTarget(0, WakeFadeMs);
        }
        else if (IsTimedPauseActive)
        {
            _state = DimmingState.Disabled;
            _wakeReason = ActiveWakeReason.TimedPause;
            _keyboardWakeLatched = false;
            _blackoutCountdownStartUtc = nowUtc;
            SetFadeTarget(0, WakeFadeMs);
        }
        else if (_previewMode != PreviewMode.None)
        {
            _wakeReason = ActiveWakeReason.PreviewActive;
            if (_previewMode == PreviewMode.ProgressiveRamp)
            {
                double totalDuration = Math.Max(0.5, (_previewUntilUtc - _previewStartUtc).TotalSeconds);
                double rampDuration = totalDuration * 0.75;
                double elapsed = Math.Max(0.0, (nowUtc - _previewStartUtc).TotalSeconds);
                double progress = Math.Clamp(elapsed / rampDuration, 0.0, 1.0);
                byte alpha = (byte)Math.Clamp((int)Math.Round(progress * 255.0), 0, 255);
                _state = progress >= 1.0 ? DimmingState.DeepBlackout : DimmingState.ProgressiveDim;
                keepFastInterval = progress < 1.0;
                ApplyDirectAlpha(alpha, useFastInterval: keepFastInterval);
            }
            else if (_previewMode == PreviewMode.DeepBlackout)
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
            _hasOpenWindowOnTarget = false;
            _lastActiveUtc = nowUtc;
            _blackoutCountdownStartUtc = nowUtc;
            _lastWindowScanUtc = DateTime.MinValue;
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

            bool needFullscreenScan = _settings.FullscreenBypassEnabled;
            bool needOpenWindowScan = _settings.SkipBlackoutWhenWindowOpen &&
                                      (_settings.DimmingMode == DimmingMode.ProgressiveBlackout ||
                                       _settings.DeepBlackoutEnabled);

            if (needFullscreenScan || needOpenWindowScan)
            {
                if ((nowUtc - _lastWindowScanUtc).TotalMilliseconds >= WindowScanPollIntervalMs)
                {
                    _lastWindowScanUtc = nowUtc;
                    (bool hasFullscreen, bool hasOpenWindow) = ScanTargetMonitorWindows(
                        _targetMonitor,
                        needFullscreenScan,
                        needOpenWindowScan);
                    _hasFullscreenOnTarget = needFullscreenScan && hasFullscreen;
                    _hasOpenWindowOnTarget = needOpenWindowScan && hasOpenWindow;
                }
                else
                {
                    if (!needFullscreenScan)
                    {
                        _hasFullscreenOnTarget = false;
                    }
                    if (!needOpenWindowScan)
                    {
                        _hasOpenWindowOnTarget = false;
                    }
                }
            }
            else
            {
                _hasFullscreenOnTarget = false;
                _hasOpenWindowOnTarget = false;
            }

            bool fullscreenWake = _settings.FullscreenBypassEnabled && _hasFullscreenOnTarget;
            bool keyboardWake = _settings.SmartKeyboardWakeEnabled && _keyboardWakeLatched;

            if (isCursorOnTarget || fullscreenWake || keyboardWake)
            {
                _state = DimmingState.ActiveBright;
                _wakeReason = isCursorOnTarget
                    ? ActiveWakeReason.CursorOnTarget
                    : (fullscreenWake ? ActiveWakeReason.FullscreenApp : ActiveWakeReason.KeyboardFocus);
                _isProgressiveBlackoutDeferred = false;
                _lastActiveUtc = nowUtc;
                _blackoutCountdownStartUtc = nowUtc;
                SetFadeTarget(0, WakeFadeMs);
            }
            else
            {
                _wakeReason = ActiveWakeReason.None;
                if (_settings.DimmingMode == DimmingMode.ProgressiveBlackout)
                {
                    (DimmingState nextState, byte targetAlpha, _, DateTime nextAnchorUtc, bool blackoutDeferred) =
                        EvaluateProgressiveDimming(
                            nowUtc,
                            _lastActiveUtc,
                            _settings.LingerDelaySeconds,
                            _settings.ProgressiveDurationSeconds,
                            _settings.SkipBlackoutWhenWindowOpen,
                            _hasOpenWindowOnTarget,
                            _settings.NormalDimPercent);

                    _lastActiveUtc = nextAnchorUtc;
                    _isProgressiveBlackoutDeferred = blackoutDeferred;
                    _state = nextState;
                    if (nextState == DimmingState.Lingering)
                    {
                        SetFadeTarget(0, WakeFadeMs);
                    }
                    else if (nextState == DimmingState.DeepBlackout)
                    {
                        ApplyDirectAlpha(255, useFastInterval: false);
                    }
                    else if (targetAlpha < _currentAlpha)
                    {
                        SetFadeTarget(targetAlpha, WakeFadeMs);
                    }
                    else
                    {
                        bool fastRamp = !blackoutDeferred && _settings.ProgressiveDurationSeconds <= 15;
                        keepFastInterval = fastRamp;
                        ApplyDirectAlpha(targetAlpha, useFastInterval: fastRamp);
                    }
                }
                else
                {
                    _isProgressiveBlackoutDeferred = false;
                    (DimmingState nextState, DateTime nextBlackoutStart, _) = EvaluateIdleDimming(
                        nowUtc,
                        _lastActiveUtc,
                        _blackoutCountdownStartUtc,
                        _settings.LingerDelaySeconds,
                        _settings.DeepBlackoutEnabled,
                        _settings.DeepBlackoutTimeoutMinutes,
                        _settings.SkipBlackoutWhenWindowOpen,
                        _hasOpenWindowOnTarget);

                    _blackoutCountdownStartUtc = nextBlackoutStart;
                    _state = nextState;

                    switch (nextState)
                    {
                        case DimmingState.Lingering:
                            SetFadeTarget(0, WakeFadeMs);
                            break;
                        case DimmingState.DeepBlackout:
                            SetFadeTarget(PercentToAlpha(_settings.DeepBlackoutPercent), DeepBlackoutFadeMs);
                            break;
                        default:
                            SetFadeTarget(PercentToAlpha(_settings.NormalDimPercent), NormalDimFadeMs);
                            break;
                    }
                }
            }
        }

        AdvanceFade(keepFastInterval);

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
            _currentAlpha != previousAlpha ||
            IsBlackoutDeferredByOpenWindow != previousBlackoutDeferred)
        {
            StatusChanged?.Invoke();
        }
    }

    internal static (DimmingState State, DateTime NextBlackoutCountdownStartUtc, bool BlackoutDeferred) EvaluateIdleDimming(
        DateTime nowUtc,
        DateTime lastActiveUtc,
        DateTime blackoutCountdownStartUtc,
        double lingerDelaySeconds,
        bool deepBlackoutEnabled,
        int deepBlackoutTimeoutMinutes,
        bool skipBlackoutWhenWindowOpen,
        bool hasOpenWindowOnTarget)
    {
        bool deferBlackout = deepBlackoutEnabled && skipBlackoutWhenWindowOpen && hasOpenWindowOnTarget;
        DateTime nextBlackoutStart = deferBlackout ? nowUtc : blackoutCountdownStartUtc;

        double inactiveSeconds = (nowUtc - lastActiveUtc).TotalSeconds;
        if (inactiveSeconds < lingerDelaySeconds)
        {
            return (DimmingState.Lingering, nextBlackoutStart, false);
        }

        if (deferBlackout)
        {
            return (DimmingState.NormalDim, nextBlackoutStart, true);
        }

        double blackoutElapsedSeconds = (nowUtc - nextBlackoutStart).TotalSeconds;
        if (deepBlackoutEnabled && blackoutElapsedSeconds >= deepBlackoutTimeoutMinutes * 60.0)
        {
            return (DimmingState.DeepBlackout, nextBlackoutStart, false);
        }

        return (DimmingState.NormalDim, nextBlackoutStart, false);
    }

    internal static (DimmingState State, byte TargetAlpha, double Progress, DateTime NextAnchorUtc, bool BlackoutDeferred)
        EvaluateProgressiveDimming(
            DateTime nowUtc,
            DateTime lastActiveUtc,
            double lingerDelaySeconds,
            int progressiveDurationSeconds,
            bool skipBlackoutWhenWindowOpen = false,
            bool hasOpenWindowOnTarget = false,
            int normalDimPercent = 70)
    {
        double inactiveSeconds = (nowUtc - lastActiveUtc).TotalSeconds;
        if (inactiveSeconds < lingerDelaySeconds)
        {
            return (DimmingState.Lingering, 0, 0.0, lastActiveUtc, false);
        }

        double rampElapsedSeconds = inactiveSeconds - lingerDelaySeconds;
        double duration = Math.Max(1.0, progressiveDurationSeconds);
        double progress = Math.Clamp(rampElapsedSeconds / duration, 0.0, 1.0);

        if (skipBlackoutWhenWindowOpen && hasOpenWindowOnTarget)
        {
            int clampedCapPercent = Math.Clamp(normalDimPercent, 10, 95);
            double capProgress = clampedCapPercent / 100.0;
            if (progress >= capProgress)
            {
                byte capAlpha = PercentToAlpha(clampedCapPercent);
                DateTime nextAnchorUtc = nowUtc - TimeSpan.FromSeconds(lingerDelaySeconds + (capProgress * duration));
                return (DimmingState.ProgressiveDim, capAlpha, capProgress, nextAnchorUtc, true);
            }
        }

        byte alpha = (byte)Math.Clamp((int)Math.Round(progress * 255.0), 0, 255);

        if (progress >= 1.0)
        {
            return (DimmingState.DeepBlackout, 255, 1.0, lastActiveUtc, false);
        }

        return (DimmingState.ProgressiveDim, alpha, progress, lastActiveUtc, false);
    }

    private void ApplyDirectAlpha(byte alpha, bool useFastInterval)
    {
        _fadeStartAlpha = alpha;
        _fadeTargetAlpha = alpha;
        _fadeDurationMs = 0.0;
        _currentAlpha = alpha;
        _overlay?.SetAlpha(alpha);

        int desiredInterval = useFastInterval ? FadeIntervalMs : SteadyIntervalMs;
        if (_timer.Interval != desiredInterval)
        {
            _timer.Interval = desiredInterval;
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

    private void AdvanceFade(bool keepFastInterval = false)
    {
        if (_overlay is null)
        {
            return;
        }

        if (_currentAlpha == _fadeTargetAlpha)
        {
            if (!keepFastInterval && _timer.Interval != SteadyIntervalMs)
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

    private (bool HasFullscreen, bool HasOpenWindow) ScanTargetMonitorWindows(
        MonitorInfo target,
        bool checkFullscreen,
        bool checkOpenWindow)
    {
        bool hasFullscreen = false;
        bool hasOpenWindow = false;
        IntPtr overlayHandle = _overlay?.Handle ?? IntPtr.Zero;
        IntPtr identifyHandle = _identifyForm is not null && !_identifyForm.IsDisposed && _identifyForm.IsHandleCreated
            ? _identifyForm.Handle
            : IntPtr.Zero;
        NativeMethods.RECT b = target.Bounds;

        NativeMethods.EnumWindowsProc enumProc = (IntPtr hwnd, IntPtr _) =>
        {
            if (hwnd == overlayHandle || hwnd == identifyHandle)
            {
                return true;
            }

            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsWindowCloaked(hwnd))
            {
                return true;
            }

            if (NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONULL) != target.HMonitor)
            {
                return true;
            }

            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (!NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT rc))
            {
                return true;
            }

            bool needFsCheck = checkFullscreen && !hasFullscreen;
            bool needOpenCheck = checkOpenWindow && !hasOpenWindow;
            if (!needFsCheck && !needOpenCheck)
            {
                return false;
            }

            uint exStyle = unchecked((uint)NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_EXSTYLE));
            bool isZeroAlphaLayered = (exStyle & NativeMethods.WS_EX_LAYERED) != 0 &&
                                      NativeMethods.GetLayeredWindowAttributes(hwnd, out uint _, out byte alpha, out uint flags) &&
                                      (flags & NativeMethods.LWA_ALPHA) != 0 &&
                                      alpha == 0;

            if (needFsCheck &&
                rc.Left <= b.Left &&
                rc.Top <= b.Top &&
                rc.Right >= b.Right &&
                rc.Bottom >= b.Bottom)
            {
                uint style = unchecked((uint)NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_STYLE));
                bool isZoomed = NativeMethods.IsZoomed(hwnd);
                if (IsFullscreenWindow(cls, style, exStyle, isZoomed, rc, b, isZeroAlphaLayered))
                {
                    hasFullscreen = true;
                }
            }

            if (needOpenCheck &&
                IsEligibleOpenWindowOnTarget(hwnd, cls, exStyle, isZeroAlphaLayered, rc, b))
            {
                hasOpenWindow = true;
            }

            return (!checkFullscreen || hasFullscreen) && (!checkOpenWindow || hasOpenWindow)
                ? false
                : true;
        };

        NativeMethods.EnumWindows(enumProc, IntPtr.Zero);
        GC.KeepAlive(enumProc);
        return (hasFullscreen, hasOpenWindow);
    }

    internal static bool IsFullscreenWindow(
        string cls,
        uint style,
        uint exStyle,
        bool isZoomed,
        NativeMethods.RECT rc,
        NativeMethods.RECT targetBounds,
        bool isZeroAlphaLayered = false)
    {
        if (IgnoredOpenWindowClasses.Contains(cls))
        {
            return false;
        }

        if (rc.Left > targetBounds.Left ||
            rc.Top > targetBounds.Top ||
            rc.Right < targetBounds.Right ||
            rc.Bottom < targetBounds.Bottom)
        {
            return false;
        }

        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
        {
            return false;
        }

        if ((exStyle & (NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT)) ==
            (NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT))
        {
            return false;
        }

        if (isZeroAlphaLayered)
        {
            return false;
        }

        bool hasCaption = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
        bool hasThickFrame = (style & NativeMethods.WS_THICKFRAME) != 0;
        bool hasWindowChrome = hasCaption || hasThickFrame;

        // Maximized desktop windows with standard chrome fill the entire monitor when
        // WorkArea == Bounds (no taskbar on secondary display) and are not fullscreen apps.
        if (isZoomed && hasWindowChrome)
        {
            return false;
        }

        // Reject non-zoomed standard titled resizable windows stretched over the monitor,
        // while still allowing UWP ApplicationFrameWindow in true fullscreen (isZoomed == false).
        if (hasCaption && hasThickFrame &&
            !string.Equals(cls, "ApplicationFrameWindow", StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private static bool IsEligibleOpenWindowOnTarget(
        IntPtr hwnd,
        string cls,
        uint exStyle,
        bool isZeroAlphaLayered,
        NativeMethods.RECT rc,
        NativeMethods.RECT targetBounds)
    {
        if (IgnoredOpenWindowClasses.Contains(cls))
        {
            return false;
        }

        if (rc.Width < MinOpenWindowSizePx || rc.Height < MinOpenWindowSizePx || !rc.Intersects(targetBounds))
        {
            return false;
        }

        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
        {
            return false;
        }

        bool isAppWindow = (exStyle & NativeMethods.WS_EX_APPWINDOW) != 0;
        if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0 && !isAppWindow)
        {
            return false;
        }

        if ((exStyle & (NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT)) ==
            (NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT))
        {
            return false;
        }

        if (isZeroAlphaLayered)
        {
            return false;
        }

        return isAppWindow || NativeMethods.GetWindowTextLengthW(hwnd) > 0;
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
        private readonly ThemePalette _palette;
        private readonly double _dpiScale;

        public MonitorIdentifyForm(MonitorInfo target, ThemePalette palette)
        {
            _palette = palette;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = palette.CardSurface;
            ForeColor = palette.TextPrimary;
            AutoScaleMode = AutoScaleMode.None;

            double dpiScale = 1.0;
            if (target.HMonitor != IntPtr.Zero &&
                NativeMethods.GetDpiForMonitor(target.HMonitor, 0, out uint dpiX, out uint _) == 0 &&
                dpiX >= 96)
            {
                dpiScale = dpiX / 96.0;
            }
            _dpiScale = dpiScale;

            int width = (int)Math.Round(400 * dpiScale);
            int height = (int)Math.Round(108 * dpiScale);
            int left = target.Bounds.Left + (target.Bounds.Width - width) / 2;
            int top = target.Bounds.Top + (target.Bounds.Height - height) / 2;
            Bounds = new Rectangle(left, top, width, height);

            _titleFont = ThemeManager.CreateDisplayFont(14f, FontStyle.Bold);
            _detailFont = ThemeManager.CreateBodyFont(10f);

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
                BackColor = palette.CardSurface
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

            var titleLabel = new Label
            {
                Text = $"Target Display: {target.ShortName}",
                Font = _titleFont,
                ForeColor = palette.AccentText,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            string role = target.IsPrimary ? "Primary" : "Secondary";
            var detailLabel = new Label
            {
                Text = $"{target.Bounds.Width} × {target.Bounds.Height}  ·  {role}  ·  DimMyOLED Target",
                Font = _detailFont,
                ForeColor = palette.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            layout.Controls.Add(titleLabel, 0, 0);
            layout.Controls.Add(detailLabel, 0, 1);
            Controls.Add(layout);

            Paint += (_, e) =>
            {
                float stroke = Math.Max(2f, (float)(2.0 * _dpiScale));
                float radius = (float)(8.0 * _dpiScale);
                var rect = new RectangleF(stroke / 2f, stroke / 2f, ClientSize.Width - stroke - 1f, ClientSize.Height - stroke - 1f);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using GraphicsPath path = ThemeManager.CreateRoundedRectPath(rect, radius);
                using var pen = new Pen(_palette.Accent, stroke);
                e.Graphics.DrawPath(pen, path);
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
            ThemeManager.ApplyWindowChrome(Handle, _palette, applyCaptionColor: false);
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
