using System.Diagnostics;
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

internal sealed class DimmingController : IDisposable
{
    private const int SteadyIntervalMs = 33;
    private const int FadeIntervalMs = 16;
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
    private readonly NativeMethods.WinEventDelegate _winEventDelegate;
    private IntPtr _winEventHook;

    private AppSettings _settings;
    private List<MonitorInfo> _monitors = [];
    private MonitorInfo? _targetMonitor;
    private OledOverlayWindow? _overlay;

    private DimmingState _state = DimmingState.ActiveBright;
    private DateTime _lastActiveUtc = DateTime.UtcNow;
    private DateTime _lastFullscreenCheckUtc = DateTime.MinValue;
    private bool _hasFullscreenOnTarget;

    private bool _keyboardWakeLatched;
    private NativeMethods.POINT _mousePosAtKeyboardWake;

    private byte _fadeStartAlpha;
    private byte _fadeTargetAlpha;
    private byte _currentAlpha;
    private long _fadeStartTimestamp;
    private double _fadeDurationMs;

    private bool _disposed;

    public event Action? StatusChanged;

    public DimmingState CurrentState => _state;
    public int CurrentDimPercent => (int)Math.Round(_currentAlpha / 255.0 * 100.0);
    public MonitorInfo? TargetMonitor => _targetMonitor;
    public IReadOnlyList<MonitorInfo> Monitors => _monitors;
    public AppSettings Settings => _settings;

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

        RefreshMonitors();

        _timer = new System.Windows.Forms.Timer
        {
            Interval = SteadyIntervalMs
        };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void UpdateSettings(AppSettings updatedSettings, bool persist = true)
    {
        bool monitorPreferenceChanged = !string.Equals(
            _settings.PreferredMonitorId,
            updatedSettings.PreferredMonitorId,
            StringComparison.OrdinalIgnoreCase);
        bool taskbarCutoutChanged = _settings.TaskbarCutoutEnabled != updatedSettings.TaskbarCutoutEnabled;
        bool startWithWindowsChanged = _settings.StartWithWindows != updatedSettings.StartWithWindows;

        _settings = updatedSettings.Clone();
        if (persist)
        {
            _settings.Save();
        }

        if (startWithWindowsChanged)
        {
            _settings.SyncStartWithWindows();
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

        EvaluateState(DateTime.UtcNow, forceNotification: true);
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
        byte previousAlpha = _currentAlpha;

        if (!_settings.Enabled)
        {
            _state = DimmingState.Disabled;
            _keyboardWakeLatched = false;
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

            bool shouldBeBright =
                isCursorOnTarget ||
                (_settings.SmartKeyboardWakeEnabled && _keyboardWakeLatched) ||
                (_settings.FullscreenBypassEnabled && _hasFullscreenOnTarget);

            if (shouldBeBright)
            {
                _state = DimmingState.ActiveBright;
                _lastActiveUtc = nowUtc;
                SetFadeTarget(0, WakeFadeMs);
            }
            else
            {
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

        if (forceNotification || _state != previousState || _currentAlpha != previousAlpha)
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

        _timer.Stop();
        _timer.Dispose();

        if (_winEventHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }

        _overlay?.Dispose();
        _overlay = null;
    }
}
