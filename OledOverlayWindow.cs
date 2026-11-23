using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DimMyOLED;

internal sealed unsafe class OledOverlayWindow : IDisposable
{
    public const string OverlayClassName = "DimMyOLEDOverlayClass";
    private const string StuckRects3SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3";

    private readonly IntPtr _hInstance;
    private readonly NativeMethods.WndProcDelegate _wndProc;
    private IntPtr _hwnd;
    private bool _classRegistered;
    private bool _isVisible;
    private byte _currentAlpha;
    private NativeMethods.RECT _bounds;
    private bool _disposed;

    public IntPtr Handle => _hwnd;
    public byte CurrentAlpha => _currentAlpha;
    public bool IsVisible => _hwnd != IntPtr.Zero && NativeMethods.IsWindowVisible(_hwnd);

    public OledOverlayWindow(MonitorInfo targetMonitor)
    {
        _hInstance = NativeMethods.GetModuleHandleW(null);
        _wndProc = WndProc;
        _bounds = targetMonitor.Bounds;

        RegisterWindowClass();
        CreateOverlayWindow(targetMonitor.Bounds);
    }

    private void RegisterWindowClass()
    {
        fixed (char* pClassName = OverlayClassName)
        {
            var wc = new NativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(NativeMethods.WNDCLASSEXW),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                cbClsExtra = 0,
                cbWndExtra = 0,
                hInstance = _hInstance,
                hIcon = IntPtr.Zero,
                hCursor = IntPtr.Zero,
                hbrBackground = NativeMethods.GetStockObject(NativeMethods.BLACK_BRUSH),
                lpszMenuName = null,
                lpszClassName = pClassName,
                hIconSm = IntPtr.Zero
            };

            ushort atom = NativeMethods.RegisterClassExW(ref wc);
            if (atom == 0)
            {
                int err = Marshal.GetLastWin32Error();
                const int ERROR_CLASS_ALREADY_EXISTS = 1410;
                if (err != ERROR_CLASS_ALREADY_EXISTS)
                {
                    throw new InvalidOperationException($"RegisterClassExW failed with error {err}.");
                }
            }
            else
            {
                _classRegistered = true;
            }
        }
    }

    private void CreateOverlayWindow(NativeMethods.RECT bounds)
    {
        uint exStyle =
            NativeMethods.WS_EX_LAYERED |
            NativeMethods.WS_EX_TRANSPARENT |
            NativeMethods.WS_EX_TOPMOST |
            NativeMethods.WS_EX_TOOLWINDOW |
            NativeMethods.WS_EX_NOACTIVATE;

        _hwnd = NativeMethods.CreateWindowExW(
            exStyle,
            OverlayClassName,
            "DimMyOLED Overlay",
            NativeMethods.WS_POPUP,
            bounds.Left,
            bounds.Top,
            Math.Max(1, bounds.Width),
            Math.Max(1, bounds.Height),
            IntPtr.Zero,
            IntPtr.Zero,
            _hInstance,
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"CreateWindowExW failed with error {err}.");
        }

        NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 0, NativeMethods.LWA_ALPHA);
        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_HIDE);
        _currentAlpha = 0;
        _isVisible = false;
    }

    public void UpdateBounds(MonitorInfo monitor)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.RECT b = monitor.Bounds;
        if (b.Left == _bounds.Left &&
            b.Top == _bounds.Top &&
            b.Right == _bounds.Right &&
            b.Bottom == _bounds.Bottom)
        {
            return;
        }

        _bounds = b;
        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            b.Left,
            b.Top,
            Math.Max(1, b.Width),
            Math.Max(1, b.Height),
            NativeMethods.SWP_NOACTIVATE);
    }

    public void SetAlpha(byte alpha)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        if (alpha == 0)
        {
            if (_currentAlpha == 0 && !_isVisible)
            {
                return;
            }

            NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 0, NativeMethods.LWA_ALPHA);
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_HIDE);
            _currentAlpha = 0;
            _isVisible = false;
            return;
        }

        if (_currentAlpha == alpha && _isVisible)
        {
            return;
        }

        NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, alpha, NativeMethods.LWA_ALPHA);
        _currentAlpha = alpha;

        if (!_isVisible)
        {
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                _bounds.Left,
                _bounds.Top,
                Math.Max(1, _bounds.Width),
                Math.Max(1, _bounds.Height),
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            _isVisible = true;
        }
    }

    public void EnsureTopMostIfVisible()
    {
        if (_hwnd == IntPtr.Zero || !_isVisible)
        {
            return;
        }

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public void UpdateRegion(MonitorInfo monitor, bool taskbarCutoutEnabled)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!taskbarCutoutEnabled)
        {
            NativeMethods.SetWindowRgn(_hwnd, IntPtr.Zero, true);
            return;
        }

        NativeMethods.RECT b = monitor.Bounds;
        int width = Math.Max(1, b.Width);
        int height = Math.Max(1, b.Height);

        List<NativeMethods.RECT> cutoutRects = DetectTaskbarRectsOnMonitor(monitor);
        if (cutoutRects.Count == 0)
        {
            NativeMethods.SetWindowRgn(_hwnd, IntPtr.Zero, true);
            return;
        }

        IntPtr hFull = NativeMethods.CreateRectRgn(0, 0, width, height);
        if (hFull == IntPtr.Zero)
        {
            return;
        }

        foreach (NativeMethods.RECT screenRect in cutoutRects)
        {
            int relLeft = Math.Clamp(screenRect.Left - b.Left, 0, width);
            int relTop = Math.Clamp(screenRect.Top - b.Top, 0, height);
            int relRight = Math.Clamp(screenRect.Right - b.Left, 0, width);
            int relBottom = Math.Clamp(screenRect.Bottom - b.Top, 0, height);

            if (relRight <= relLeft || relBottom <= relTop)
            {
                continue;
            }

            IntPtr hTaskbar = NativeMethods.CreateRectRgn(relLeft, relTop, relRight, relBottom);
            if (hTaskbar != IntPtr.Zero)
            {
                NativeMethods.CombineRgn(hFull, hFull, hTaskbar, NativeMethods.RGN_DIFF);
                NativeMethods.DeleteObject(hTaskbar);
            }
        }

        if (NativeMethods.SetWindowRgn(_hwnd, hFull, true) == 0)
        {
            NativeMethods.DeleteObject(hFull);
        }
    }

    private static List<NativeMethods.RECT> DetectTaskbarRectsOnMonitor(MonitorInfo monitor)
    {
        var rects = new List<NativeMethods.RECT>();
        NativeMethods.RECT b = monitor.Bounds;
        NativeMethods.RECT w = monitor.WorkArea;

        // 1. Check standard docked WorkArea difference.
        if (w.Top > b.Top)
        {
            rects.Add(new NativeMethods.RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = w.Top });
        }
        if (w.Bottom < b.Bottom)
        {
            rects.Add(new NativeMethods.RECT { Left = b.Left, Top = w.Bottom, Right = b.Right, Bottom = b.Bottom });
        }
        if (w.Left > b.Left)
        {
            rects.Add(new NativeMethods.RECT { Left = b.Left, Top = b.Top, Right = w.Left, Bottom = b.Bottom });
        }
        if (w.Right < b.Right)
        {
            rects.Add(new NativeMethods.RECT { Left = w.Right, Top = b.Top, Right = b.Right, Bottom = b.Bottom });
        }

        // 2. Check live visible Shell_SecondaryTrayWnd / Shell_TrayWnd windows intersecting this monitor.
        foreach (string cls in new[] { "Shell_SecondaryTrayWnd", "Shell_TrayWnd" })
        {
            IntPtr hTray = IntPtr.Zero;
            while ((hTray = NativeMethods.FindWindowExW(IntPtr.Zero, hTray, cls, null)) != IntPtr.Zero)
            {
                if (!NativeMethods.IsWindowVisible(hTray))
                {
                    continue;
                }

                if (NativeMethods.GetWindowRect(hTray, out NativeMethods.RECT rc) && rc.Intersects(b))
                {
                    rects.Add(rc);
                }
            }
        }

        // 3. Fallback when WorkArea == Bounds (e.g. auto-hide taskbar or secondary taskbar disabled):
        //    read edge from StuckRects3 and reserve a DPI-scaled taskbar strip.
        if (rects.Count == 0)
        {
            int stripPx = GetDpiScaledTaskbarThickness(monitor.HMonitor);
            int edge = ReadStuckRects3Edge();
            NativeMethods.RECT fallback = edge switch
            {
                0 => new NativeMethods.RECT { Left = b.Left, Top = b.Top, Right = b.Left + stripPx, Bottom = b.Bottom },
                1 => new NativeMethods.RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Top + stripPx },
                2 => new NativeMethods.RECT { Left = b.Right - stripPx, Top = b.Top, Right = b.Right, Bottom = b.Bottom },
                _ => new NativeMethods.RECT { Left = b.Left, Top = b.Bottom - stripPx, Right = b.Right, Bottom = b.Bottom }
            };
            rects.Add(fallback);
        }

        return rects;
    }

    private static int GetDpiScaledTaskbarThickness(IntPtr hMonitor)
    {
        double dpiScale = 1.0;
        if (hMonitor != IntPtr.Zero &&
            NativeMethods.GetDpiForMonitor(hMonitor, 0, out uint dpiX, out uint _) == 0 &&
            dpiX >= 96)
        {
            dpiScale = dpiX / 96.0;
        }
        return (int)Math.Round(48.0 * dpiScale);
    }

    private static int ReadStuckRects3Edge()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StuckRects3SubKey);
            if (key?.GetValue("Settings") is byte[] data && data.Length > 12)
            {
                int edge = data[12];
                if (edge >= 0 && edge <= 3)
                {
                    return edge;
                }
            }
        }
        catch
        {
            // Default to bottom taskbar edge.
        }
        return 3;
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        return msg switch
        {
            NativeMethods.WM_NCHITTEST => new IntPtr(NativeMethods.HTTRANSPARENT),
            NativeMethods.WM_MOUSEACTIVATE => new IntPtr(NativeMethods.MA_NOACTIVATE),
            _ => NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam)
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        if (_classRegistered)
        {
            NativeMethods.UnregisterClassW(OverlayClassName, _hInstance);
            _classRegistered = false;
        }
    }
}
