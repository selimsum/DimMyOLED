using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;

namespace DimMyOLED;

internal sealed class DoubleBufferedTableLayoutPanel : TableLayoutPanel
{
    public DoubleBufferedTableLayoutPanel()
    {
        DoubleBuffered = true;
    }
}

internal sealed class FluentCardPanel : Panel, IFluentThemed
{
    private ThemePalette _palette = ThemeManager.LightPalette;

    public FluentCardPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        BackColor = palette.CardSurface;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (Controls.Count == 1)
        {
            int innerWidth = proposedSize.Width > 0
                ? Math.Max(0, proposedSize.Width - Padding.Horizontal)
                : 0;
            Size childPref = Controls[0].GetPreferredSize(new Size(innerWidth, 0));
            return new Size(childPref.Width + Padding.Horizontal, childPref.Height + Padding.Vertical);
        }

        return base.GetPreferredSize(proposedSize);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using (var outerBrush = new SolidBrush(_palette.WindowBackground))
        {
            e.Graphics.FillRectangle(outerBrush, ClientRectangle);
        }

        if (ClientSize.Width <= 2 || ClientSize.Height <= 2)
        {
            return;
        }

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float radius = LogicalToDeviceUnits(8);
        var bounds = new RectangleF(0f, 0f, ClientSize.Width - 1f, ClientSize.Height - 1f);
        using GraphicsPath path = ThemeManager.CreateRoundedRectPath(bounds, radius);
        using var cardBrush = new SolidBrush(_palette.CardSurface);
        e.Graphics.FillPath(cardBrush, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ClientSize.Width <= 2 || ClientSize.Height <= 2)
        {
            return;
        }

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float radius = LogicalToDeviceUnits(8);
        var bounds = new RectangleF(0f, 0f, ClientSize.Width - 1f, ClientSize.Height - 1f);
        using GraphicsPath path = ThemeManager.CreateRoundedRectPath(bounds, radius);
        using var borderPen = new Pen(_palette.CardBorder, 1f);
        e.Graphics.DrawPath(borderPen, path);
    }
}

internal sealed class FluentDivider : Control, IFluentThemed
{
    private ThemePalette _palette = ThemeManager.LightPalette;

    public FluentDivider()
    {
        TabStop = false;
        Height = 1;
        Dock = DockStyle.Top;
        SetStyle(ControlStyles.Selectable, false);
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        BackColor = palette.Divider;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = proposedSize.Width > 0 ? proposedSize.Width : Width;
        return new Size(width, Math.Max(1, LogicalToDeviceUnits(1)));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Height = Math.Max(1, LogicalToDeviceUnits(1));
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Height = Math.Max(1, LogicalToDeviceUnits(1));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var brush = new SolidBrush(_palette.Divider);
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }
}

internal sealed class FluentStatusPill : Control, IFluentThemed
{
    private ThemePalette _palette = ThemeManager.LightPalette;
    private Color _pillForeColor = Color.Empty;
    private Color _pillBackColor = Color.Empty;

    public FluentStatusPill()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        TabStop = false;
        AutoSize = true;
    }

    public Color PillForeColor
    {
        get => _pillForeColor.IsEmpty ? _palette.PillBrightFg : _pillForeColor;
        set
        {
            if (_pillForeColor != value)
            {
                _pillForeColor = value;
                Invalidate();
            }
        }
    }

    public Color PillBackColor
    {
        get => _pillBackColor.IsEmpty ? _palette.PillBrightBg : _pillBackColor;
        set
        {
            if (_pillBackColor != value)
            {
                _pillBackColor = value;
                Invalidate();
            }
        }
    }

    [AllowNull]
    public override string Text
    {
        get => base.Text;
        set
        {
            string next = value ?? string.Empty;
            if (!string.Equals(base.Text, next, StringComparison.Ordinal))
            {
                base.Text = next;
                SyncAutoSize();
                Invalidate();
            }
        }
    }

    public void SetState(string text, Color foreColor, Color backColor)
    {
        string nextText = text ?? string.Empty;
        bool textChanged = !string.Equals(base.Text, nextText, StringComparison.Ordinal);
        bool colorChanged = _pillForeColor != foreColor || _pillBackColor != backColor;
        if (!textChanged && !colorChanged)
        {
            return;
        }

        _pillForeColor = foreColor;
        _pillBackColor = backColor;
        if (textChanged)
        {
            base.Text = nextText;
            SyncAutoSize();
        }
        Invalidate();
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    private void SyncAutoSize()
    {
        if (AutoSize)
        {
            Size nextSize = GetPreferredSize(Size.Empty);
            if (Size != nextSize)
            {
                Size = nextSize;
                Parent?.PerformLayout();
            }
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        SyncAutoSize();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        SyncAutoSize();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        Size textSize = TextRenderer.MeasureText(
            string.IsNullOrEmpty(Text) ? " " : Text,
            Font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int padX = LogicalToDeviceUnits(18);
        int padY = LogicalToDeviceUnits(6);
        return new Size(textSize.Width + padX, textSize.Height + padY);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using var brush = new SolidBrush(parentBg);
        pevent.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ClientSize.Width <= 2 || ClientSize.Height <= 2)
        {
            return;
        }

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new RectangleF(0.5f, 0.5f, ClientSize.Width - 2f, ClientSize.Height - 2f);
        float radius = bounds.Height / 2f;
        using GraphicsPath path = ThemeManager.CreateRoundedRectPath(bounds, radius);
        using var bgBrush = new SolidBrush(PillBackColor);
        e.Graphics.FillPath(bgBrush, path);

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            ClientRectangle,
            PillForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

internal sealed class FluentButton : Button, IFluentThemed
{
    private ThemePalette _palette = ThemeManager.LightPalette;
    private bool _hovered;
    private bool _pressed;

    public bool IsAccent { get; set; }

    public FluentButton()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        Size textSize = TextRenderer.MeasureText(
            string.IsNullOrEmpty(Text) ? "Ag" : Text,
            Font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine);
        int padX = Math.Max(LogicalToDeviceUnits(22), Padding.Horizontal);
        int padY = LogicalToDeviceUnits(10);
        int height = Math.Max(LogicalToDeviceUnits(26), textSize.Height + padY);
        return new Size(textSize.Width + padX, height);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        base.OnMouseDown(mevent);
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        _pressed = false;
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using var brush = new SolidBrush(parentBg);
        pevent.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 2 || h <= 2)
        {
            return;
        }

        Graphics g = pevent.Graphics;
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using (var bgBrush = new SolidBrush(parentBg))
        {
            g.FillRectangle(bgBrush, ClientRectangle);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;

        float radius = LogicalToDeviceUnits(4);
        var bounds = new RectangleF(0.5f, 0.5f, w - 2f, h - 2f);

        Color fill;
        Color fg;
        Color border;

        if (!Enabled)
        {
            fill = _palette.ControlDisabledFill;
            fg = _palette.TextDisabled;
            border = _palette.ControlBorder;
        }
        else if (IsAccent)
        {
            fill = _pressed ? _palette.AccentPressed : (_hovered ? _palette.AccentHover : _palette.Accent);
            fg = _palette.TextOnAccent;
            border = fill;
        }
        else
        {
            fill = _pressed ? _palette.ControlPressedFill : (_hovered ? _palette.ControlHoverFill : _palette.ControlFill);
            fg = _palette.TextPrimary;
            border = _palette.ControlBorder;
        }

        using (GraphicsPath path = ThemeManager.CreateRoundedRectPath(bounds, radius))
        using (var fillBrush = new SolidBrush(fill))
        {
            g.FillPath(fillBrush, path);

            if (Enabled && !IsAccent && !_pressed)
            {
                float edgeY = _palette.IsDark ? bounds.Top + 0.5f : bounds.Bottom - 0.5f;
                using var edgePen = new Pen(_palette.ControlElevationEdge, 1f);
                g.DrawLine(edgePen, bounds.Left + radius * 0.7f, edgeY, bounds.Right - radius * 0.7f, edgeY);
            }

            using var borderPen = new Pen(border, 1f);
            g.DrawPath(borderPen, path);
        }

        if (Focused && ShowFocusCues)
        {
            var focusRect = new RectangleF(bounds.X + 2f, bounds.Y + 2f, Math.Max(1f, bounds.Width - 4f), Math.Max(1f, bounds.Height - 4f));
            using GraphicsPath focusPath = ThemeManager.CreateRoundedRectPath(focusRect, Math.Max(1f, radius - 1f));
            using var focusPen = new Pen(IsAccent ? _palette.TextOnAccent : _palette.Accent, 1.25f);
            g.DrawPath(focusPen, focusPath);
        }

        TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        if (!ShowKeyboardCues)
        {
            flags |= TextFormatFlags.HidePrefix;
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg, flags);
    }
}

internal sealed class FluentToggleSwitch : CheckBox, IFluentThemed
{
    private ThemePalette _palette = ThemeManager.LightPalette;
    private bool _hovered;
    private bool _pressed;

    public bool SwitchOnRight { get; set; }

    public FluentToggleSwitch()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        AutoSize = true;
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        ForeColor = Enabled ? palette.TextPrimary : palette.TextDisabled;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int trackW = LogicalToDeviceUnits(40);
        int trackH = LogicalToDeviceUnits(20);
        int gap = LogicalToDeviceUnits(10);
        int padX = LogicalToDeviceUnits(4);
        int padY = LogicalToDeviceUnits(6);

        Size textSize = TextRenderer.MeasureText(
            string.IsNullOrEmpty(Text) ? "Ag" : Text,
            Font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine);

        int width = textSize.Width + gap + trackW + padX;
        int height = Math.Max(textSize.Height, trackH) + padY;
        return new Size(width, height);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        base.OnMouseDown(mevent);
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        _pressed = false;
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using var brush = new SolidBrush(parentBg);
        pevent.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 4 || h <= 4)
        {
            return;
        }

        Graphics g = pevent.Graphics;
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using (var bgBrush = new SolidBrush(parentBg))
        {
            g.FillRectangle(bgBrush, ClientRectangle);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;

        int trackW = LogicalToDeviceUnits(40);
        int trackH = LogicalToDeviceUnits(20);
        int gap = LogicalToDeviceUnits(10);
        int rightPad = LogicalToDeviceUnits(2);

        float trackX = Math.Max(0f, w - trackW - rightPad);
        float trackY = (h - trackH) / 2f;
        var trackRect = new RectangleF(trackX, trackY, trackW, trackH);

        var textRect = new Rectangle(
            0,
            0,
            Math.Max(0, (int)trackX - gap),
            h);

        Color textColor = Enabled ? _palette.TextPrimary : _palette.TextDisabled;
        TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        if (!ShowKeyboardCues)
        {
            flags |= TextFormatFlags.HidePrefix;
        }
        TextRenderer.DrawText(g, Text, Font, textRect, textColor, flags);

        float trackRadius = trackH / 2f;
        using (GraphicsPath trackPath = ThemeManager.CreateRoundedRectPath(trackRect, trackRadius))
        {
            if (!Enabled)
            {
                Color disabledFill = Checked ? _palette.ControlBorder : _palette.ControlDisabledFill;
                using var fillBrush = new SolidBrush(disabledFill);
                g.FillPath(fillBrush, trackPath);
                if (!Checked)
                {
                    using var borderPen = new Pen(_palette.ControlBorder, Math.Max(1f, LogicalToDeviceUnits(1)));
                    g.DrawPath(borderPen, trackPath);
                }
            }
            else if (Checked)
            {
                Color accentFill = _pressed ? _palette.AccentPressed : (_hovered ? _palette.AccentHover : _palette.Accent);
                using var fillBrush = new SolidBrush(accentFill);
                g.FillPath(fillBrush, trackPath);
            }
            else
            {
                Color restFill = _pressed
                    ? _palette.ControlPressedFill
                    : (_hovered ? _palette.ControlHoverFill : Color.Transparent);
                if (restFill != Color.Transparent)
                {
                    using var fillBrush = new SolidBrush(restFill);
                    g.FillPath(fillBrush, trackPath);
                }

                float stroke = Math.Max(1.25f, LogicalToDeviceUnits(1));
                var borderRect = new RectangleF(trackRect.X + stroke / 2f, trackRect.Y + stroke / 2f, trackRect.Width - stroke, trackRect.Height - stroke);
                using GraphicsPath borderPath = ThemeManager.CreateRoundedRectPath(borderRect, Math.Max(1f, trackRadius - stroke / 2f));
                using var borderPen = new Pen(_palette.ControlStrongBorder, stroke);
                g.DrawPath(borderPen, borderPath);
            }
        }

        float knobH = !Enabled
            ? LogicalToDeviceUnits(12)
            : (_hovered || _pressed ? LogicalToDeviceUnits(14) : LogicalToDeviceUnits(12));
        float knobW = _pressed && Enabled ? knobH + LogicalToDeviceUnits(3) : knobH;
        float knobMargin = (trackH - knobH) / 2f;
        float knobX = Checked
            ? trackRect.Right - knobMargin - knobW
            : trackRect.Left + knobMargin;
        float knobY = trackRect.Top + knobMargin;

        Color knobColor = !Enabled
            ? _palette.TextDisabled
            : (Checked ? _palette.TextOnAccent : _palette.TextSecondary);

        var knobRect = new RectangleF(knobX, knobY, knobW, knobH);
        using (GraphicsPath knobPath = ThemeManager.CreateRoundedRectPath(knobRect, knobH / 2f))
        using (var knobBrush = new SolidBrush(knobColor))
        {
            g.FillPath(knobBrush, knobPath);
        }

        if (Focused && ShowFocusCues && textRect.Width > 4)
        {
            using var focusPen = new Pen(_palette.Accent, 1f) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(focusPen, 1, 1, Math.Max(1, textRect.Width - 2), Math.Max(1, h - 3));
        }
    }
}

internal sealed class FluentSlider : Control, IFluentThemed
{
    private ThemePalette _palette = ThemeManager.LightPalette;
    private int _minimum;
    private int _maximum = 100;
    private int _value;
    private int _smallChange = 1;
    private int _largeChange = 5;
    private int _step = 1;
    private bool _hovered;
    private bool _dragging;

    public event EventHandler? ValueChanged;

    public FluentSlider()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
    }

    public int Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            if (_maximum < _minimum)
            {
                _maximum = _minimum;
            }
            Value = _value;
            Invalidate();
        }
    }

    public int Maximum
    {
        get => _maximum;
        set
        {
            _maximum = Math.Max(_minimum, value);
            Value = _value;
            Invalidate();
        }
    }

    public int SmallChange
    {
        get => _smallChange;
        set => _smallChange = Math.Max(1, value);
    }

    public int LargeChange
    {
        get => _largeChange;
        set => _largeChange = Math.Max(1, value);
    }

    public int Step
    {
        get => _step;
        set => _step = Math.Max(1, value);
    }

    public int Value
    {
        get => _value;
        set
        {
            int clamped = Math.Clamp(value, _minimum, _maximum);
            if (_value != clamped)
            {
                _value = clamped;
                Invalidate();
                if (_dragging && IsHandleCreated)
                {
                    Update();
                }
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = proposedSize.Width > 0 ? proposedSize.Width : LogicalToDeviceUnits(200);
        return new Size(width, LogicalToDeviceUnits(26));
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) switch
        {
            Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown => true,
            _ => base.IsInputKey(keyData)
        };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled)
        {
            return;
        }

        int next = e.KeyCode switch
        {
            Keys.Left or Keys.Down => StepDown(_value),
            Keys.Right or Keys.Up => StepUp(_value),
            Keys.PageDown => _value - _largeChange,
            Keys.PageUp => _value + _largeChange,
            Keys.Home => _minimum,
            Keys.End => _maximum,
            _ => _value
        };

        if (next != _value || e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown)
        {
            Value = next;
            e.Handled = true;
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left)
        {
            return;
        }

        Focus();
        _dragging = true;
        Capture = true;
        UpdateValueFromX(e.X);
        Invalidate();
        if (IsHandleCreated)
        {
            Update();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging && Enabled)
        {
            UpdateValueFromX(e.X);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
            if (IsHandleCreated)
            {
                Update();
            }
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Enabled)
        {
            return;
        }

        int deltaSteps = Math.Sign(e.Delta);
        if (deltaSteps != 0)
        {
            Value = deltaSteps > 0 ? StepUp(_value) : StepDown(_value);
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    private int StepUp(int current)
    {
        if (_step <= 1)
        {
            return current + _smallChange;
        }
        int next = (current % _step != 0)
            ? ((current / _step) + 1) * _step
            : current + _step;
        return Math.Clamp(next, _minimum, _maximum);
    }

    private int StepDown(int current)
    {
        if (_step <= 1)
        {
            return current - _smallChange;
        }
        int next = (current % _step != 0)
            ? (current / _step) * _step
            : current - _step;
        return Math.Clamp(next, _minimum, _maximum);
    }

    private void UpdateValueFromX(int x)
    {
        int thumbDiam = LogicalToDeviceUnits(18);
        int padX = thumbDiam / 2 + LogicalToDeviceUnits(2);
        int trackWidth = Math.Max(1, ClientSize.Width - padX * 2);
        double ratio = Math.Clamp((double)(x - padX) / trackWidth, 0.0, 1.0);
        double raw = _minimum + ratio * (_maximum - _minimum);
        int target = _step > 1
            ? Math.Clamp((int)Math.Round(raw / _step) * _step, _minimum, _maximum)
            : _minimum + (int)Math.Round(ratio * (_maximum - _minimum));
        Value = target;
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using var brush = new SolidBrush(parentBg);
        pevent.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 8 || h <= 8)
        {
            return;
        }

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float thumbDiam = LogicalToDeviceUnits(18);
        float trackH = Math.Max(3f, LogicalToDeviceUnits(4));
        float padX = thumbDiam / 2f + LogicalToDeviceUnits(2);
        float trackW = Math.Max(1f, w - padX * 2f);
        float centerY = h / 2f;
        float trackY = centerY - trackH / 2f;

        double ratio = _maximum > _minimum
            ? (double)(_value - _minimum) / (_maximum - _minimum)
            : 0.0;
        float thumbCenterX = padX + (float)(ratio * trackW);

        var fullTrackRect = new RectangleF(padX, trackY, trackW, trackH);
        using (GraphicsPath restPath = ThemeManager.CreateRoundedRectPath(fullTrackRect, trackH / 2f))
        using (var restBrush = new SolidBrush(Enabled ? _palette.TrackRest : _palette.ControlBorder))
        {
            g.FillPath(restBrush, restPath);
        }

        float filledW = Math.Max(0f, thumbCenterX - padX);
        if (filledW > 1f)
        {
            var activeTrackRect = new RectangleF(padX, trackY, filledW, trackH);
            using GraphicsPath activePath = ThemeManager.CreateRoundedRectPath(activeTrackRect, trackH / 2f);
            using var activeBrush = new SolidBrush(Enabled ? _palette.Accent : _palette.TextDisabled);
            g.FillPath(activeBrush, activePath);
        }

        var outerThumbRect = new RectangleF(
            thumbCenterX - thumbDiam / 2f,
            centerY - thumbDiam / 2f,
            thumbDiam,
            thumbDiam);

        using (var thumbBrush = new SolidBrush(Enabled ? _palette.SliderThumbFill : _palette.ControlDisabledFill))
        using (var thumbPen = new Pen(Enabled ? _palette.SliderThumbBorder : _palette.ControlBorder, 1f))
        {
            g.FillEllipse(thumbBrush, outerThumbRect);
            g.DrawEllipse(thumbPen, outerThumbRect);
        }

        float innerDiam = !Enabled
            ? LogicalToDeviceUnits(8)
            : (_dragging ? LogicalToDeviceUnits(8) : (_hovered ? LogicalToDeviceUnits(12) : LogicalToDeviceUnits(10)));
        var innerThumbRect = new RectangleF(
            thumbCenterX - innerDiam / 2f,
            centerY - innerDiam / 2f,
            innerDiam,
            innerDiam);

        Color dotColor = !Enabled
            ? _palette.TextDisabled
            : (_dragging ? _palette.AccentPressed : (_hovered ? _palette.AccentHover : _palette.Accent));
        using (var dotBrush = new SolidBrush(dotColor))
        {
            g.FillEllipse(dotBrush, innerThumbRect);
        }

        if (Focused && ShowFocusCues)
        {
            using var focusPen = new Pen(_palette.Accent, 1f) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(focusPen, 1, 1, Math.Max(1, w - 3), Math.Max(1, h - 3));
        }
    }
}

internal sealed class FluentComboBox : ComboBox, IFluentThemed
{
    private const int WM_PAINT = 0x000F;
    private const int WM_ERASEBKGND = 0x0014;
    private const int WM_PRINTCLIENT = 0x0318;
    private ThemePalette _palette = ThemeManager.LightPalette;
    private bool _hovered;

    public FluentComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        BackColor = palette.ControlFill;
        ForeColor = palette.TextPrimary;
        if (IsHandleCreated)
        {
            _ = NativeMethods.SetWindowTheme(Handle, palette.IsDark ? "DarkMode_CFD" : "Explorer", null);
            Invalidate();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _ = NativeMethods.SetWindowTheme(Handle, _palette.IsDark ? "DarkMode_CFD" : "Explorer", null);
        int itemH = TextRenderer.MeasureText("Ag", Font).Height + LogicalToDeviceUnits(8);
        if (ItemHeight != itemH)
        {
            ItemHeight = itemH;
        }
        int minH = Math.Max(Height, itemH + LogicalToDeviceUnits(6));
        if (MinimumSize.Height != minH)
        {
            MinimumSize = new Size(0, minH);
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateDpiMetrics();
    }

    public void UpdateDpiMetrics()
    {
        int itemH = TextRenderer.MeasureText("Ag", Font).Height + LogicalToDeviceUnits(8);
        int nextDropDownH = Math.Max(LogicalToDeviceUnits(240), itemH * 8 + LogicalToDeviceUnits(8));
        if (DropDownHeight != nextDropDownH)
        {
            DropDownHeight = nextDropDownH;
        }
        if (ItemHeight != itemH)
        {
            ItemHeight = itemH;
        }
        int minH = Math.Max(Height, itemH + LogicalToDeviceUnits(6));
        if (MinimumSize.Height != minH)
        {
            MinimumSize = new Size(0, minH);
        }
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        Size basePref = base.GetPreferredSize(proposedSize);
        int desiredH = ItemHeight + LogicalToDeviceUnits(4);
        return new Size(basePref.Width, Math.Max(basePref.Height, Math.Max(Height, desiredH)));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (!_hovered)
        {
            _hovered = true;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hovered)
        {
            _hovered = false;
            Invalidate();
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0)
        {
            return;
        }

        using BufferedGraphics buffered = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds);
        Graphics g = buffered.Graphics;
        bool selected = (e.State & DrawItemState.Selected) != 0;

        using (var bgBrush = new SolidBrush(_palette.MenuBackground))
        {
            g.FillRectangle(bgBrush, e.Bounds);
        }

        if (selected)
        {
            int insetX = Math.Max(2, LogicalToDeviceUnits(3));
            int insetY = Math.Max(1, LogicalToDeviceUnits(2));
            var pillRect = new RectangleF(
                e.Bounds.X + insetX,
                e.Bounds.Y + insetY,
                Math.Max(1, e.Bounds.Width - insetX * 2),
                Math.Max(1, e.Bounds.Height - insetY * 2));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath pillPath = ThemeManager.CreateRoundedRectPath(pillRect, LogicalToDeviceUnits(4));
            using var hoverBrush = new SolidBrush(_palette.MenuItemHover);
            g.FillPath(hoverBrush, pillPath);
        }

        Color fg = Enabled ? _palette.TextPrimary : _palette.TextDisabled;
        string text = GetItemText(Items[e.Index]) ?? string.Empty;
        int pad = Math.Max(5, LogicalToDeviceUnits(8));
        var textRect = new Rectangle(
            e.Bounds.X + pad,
            e.Bounds.Y,
            Math.Max(0, e.Bounds.Width - pad * 2),
            e.Bounds.Height);

        TextRenderer.DrawText(
            g,
            text,
            Font,
            textRect,
            fg,
            TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine |
            TextFormatFlags.PreserveGraphicsTranslateTransform);

        buffered.Render(e.Graphics);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_ERASEBKGND)
        {
            m.Result = new IntPtr(1);
            return;
        }

        if (m.Msg == WM_PAINT)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            IntPtr hdc = NativeMethods.BeginPaint(Handle, out NativeMethods.PAINTSTRUCT ps);
            try
            {
                int w = ClientSize.Width;
                int h = ClientSize.Height;
                if (hdc != IntPtr.Zero && w > 0 && h > 0)
                {
                    using Graphics target = Graphics.FromHdc(hdc);
                    using BufferedGraphics buffered = BufferedGraphicsManager.Current.Allocate(target, new Rectangle(0, 0, w, h));
                    PaintCollapsedSurface(buffered.Graphics);
                    buffered.Render(target);
                }
            }
            finally
            {
                NativeMethods.EndPaint(Handle, ref ps);
            }
            m.Result = IntPtr.Zero;
            return;
        }

        if (m.Msg == WM_PRINTCLIENT && m.WParam != IntPtr.Zero && !IsDisposed && IsHandleCreated)
        {
            using Graphics g = Graphics.FromHdc(m.WParam);
            PaintCollapsedSurface(g);
            m.Result = new IntPtr(1);
            return;
        }

        base.WndProc(ref m);
    }

    private void PaintCollapsedSurface(Graphics g)
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 4 || h <= 4)
        {
            return;
        }

        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using (var outerBrush = new SolidBrush(parentBg))
        {
            g.FillRectangle(outerBrush, 0, 0, w, h);
        }

        Color fill = !Enabled
            ? _palette.ControlDisabledFill
            : (_hovered ? _palette.ControlHoverFill : _palette.ControlFill);
        Color border = Focused ? _palette.Accent : _palette.ControlBorder;
        Color fg = Enabled ? _palette.TextPrimary : _palette.TextDisabled;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        float radius = LogicalToDeviceUnits(4);
        var bounds = new RectangleF(0.5f, 0.5f, w - 2f, h - 2f);
        using (GraphicsPath path = ThemeManager.CreateRoundedRectPath(bounds, radius))
        using (var fillBrush = new SolidBrush(fill))
        {
            g.FillPath(fillBrush, path);

            if (Enabled && !Focused)
            {
                float edgeY = _palette.IsDark ? bounds.Top + 0.5f : bounds.Bottom - 0.5f;
                using var edgePen = new Pen(_palette.ControlElevationEdge, 1f);
                g.DrawLine(edgePen, bounds.Left + radius * 0.7f, edgeY, bounds.Right - radius * 0.7f, edgeY);
            }

            using var borderPen = new Pen(border, 1f);
            g.DrawPath(borderPen, path);
        }

        if (Focused && Enabled)
        {
            using var accentPen = new Pen(_palette.Accent, Math.Max(1.5f, LogicalToDeviceUnits(2)));
            g.DrawLine(accentPen, bounds.Left + radius * 0.5f, bounds.Bottom - 0.5f, bounds.Right - radius * 0.5f, bounds.Bottom - 0.5f);
        }

        int buttonWidth = Math.Max(LogicalToDeviceUnits(24), (int)Math.Round(Font.Height * 1.15));
        buttonWidth = Math.Min(buttonWidth, Math.Max(16, w / 3));

        string text = SelectedIndex >= 0 && SelectedIndex < Items.Count
            ? GetItemText(Items[SelectedIndex]) ?? string.Empty
            : string.Empty;

        int pad = Math.Max(6, LogicalToDeviceUnits(9));
        var textRect = new Rectangle(pad, 1, Math.Max(0, w - buttonWidth - pad - 2), Math.Max(0, h - 2));
        TextRenderer.DrawText(
            g,
            text,
            Font,
            textRect,
            fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        float cx = w - buttonWidth / 2f;
        float cy = h / 2f;
        float arm = Math.Max(3f, Math.Min(buttonWidth, h) * 0.16f);
        using var arrowPen = new Pen(Enabled ? _palette.TextSecondary : _palette.TextDisabled, Math.Max(1.3f, LogicalToDeviceUnits(1)));
        arrowPen.StartCap = LineCap.Round;
        arrowPen.EndCap = LineCap.Round;
        arrowPen.LineJoin = LineJoin.Round;
        g.DrawLines(arrowPen,
        [
            new PointF(cx - arm, cy - arm * 0.45f),
            new PointF(cx, cy + arm * 0.55f),
            new PointF(cx + arm, cy - arm * 0.45f)
        ]);
    }
}

internal sealed class FluentNumericUpDown : NumericUpDown, IFluentThemed
{
    private const int WM_PAINT = 0x000F;
    private readonly UpDownButtonsPainter _buttonsPainter;
    private ThemePalette _palette = ThemeManager.LightPalette;

    public FluentNumericUpDown()
    {
        BorderStyle = BorderStyle.FixedSingle;
        _buttonsPainter = new UpDownButtonsPainter(this, Controls.Count > 0 ? Controls[0] : null);
    }

    public ThemePalette CurrentPalette => _palette;

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        BackColor = Enabled ? palette.ControlFill : palette.ControlDisabledFill;
        ForeColor = Enabled ? palette.TextPrimary : palette.TextDisabled;

        foreach (Control child in Controls)
        {
            if (child is TextBox)
            {
                child.BackColor = BackColor;
                child.ForeColor = ForeColor;
            }
            if (child.IsHandleCreated)
            {
                _ = NativeMethods.SetWindowTheme(child.Handle, palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
                child.Invalidate();
            }
        }

        if (IsHandleCreated)
        {
            _ = NativeMethods.SetWindowTheme(Handle, palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
            Invalidate(true);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _ = NativeMethods.SetWindowTheme(Handle, _palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        foreach (Control child in Controls)
        {
            if (child.IsHandleCreated)
            {
                _ = NativeMethods.SetWindowTheme(child.Handle, _palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
            }
        }
        _buttonsPainter.EnsureAttached();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        ApplyTheme(_palette);
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        Invalidate();
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT && !IsDisposed && IsHandleCreated && ClientSize.Width > 2 && ClientSize.Height > 2)
        {
            using Graphics g = Graphics.FromHwnd(Handle);
            Color border = ContainsFocus ? _palette.Accent : _palette.ControlBorder;
            using var pen = new Pen(border, 1f);
            g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

            if (ContainsFocus && Enabled)
            {
                using var accentPen = new Pen(_palette.Accent, Math.Max(1.5f, LogicalToDeviceUnits(2)));
                g.DrawLine(accentPen, 1, ClientSize.Height - 1, ClientSize.Width - 2, ClientSize.Height - 1);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _buttonsPainter.Detach();
        }
        base.Dispose(disposing);
    }

    private sealed class UpDownButtonsPainter : NativeWindow
    {
        private readonly FluentNumericUpDown _owner;
        private readonly Control? _target;
        private int _hoveredHalf; // 0 = none, 1 = up, 2 = down

        public UpDownButtonsPainter(FluentNumericUpDown owner, Control? target)
        {
            _owner = owner;
            _target = target;
            if (_target is not null)
            {
                _target.HandleCreated += OnTargetHandleCreated;
                _target.HandleDestroyed += OnTargetHandleDestroyed;
                _target.MouseMove += OnTargetMouseMove;
                _target.MouseLeave += OnTargetMouseLeave;
                EnsureAttached();
            }
        }

        public void EnsureAttached()
        {
            if (_target is not null && _target.IsHandleCreated && Handle != _target.Handle)
            {
                AssignHandle(_target.Handle);
            }
        }

        public void Detach()
        {
            if (_target is not null)
            {
                _target.HandleCreated -= OnTargetHandleCreated;
                _target.HandleDestroyed -= OnTargetHandleDestroyed;
                _target.MouseMove -= OnTargetMouseMove;
                _target.MouseLeave -= OnTargetMouseLeave;
            }
            if (Handle != IntPtr.Zero)
            {
                ReleaseHandle();
            }
        }

        private void OnTargetHandleCreated(object? sender, EventArgs e) => EnsureAttached();

        private void OnTargetHandleDestroyed(object? sender, EventArgs e)
        {
            if (Handle != IntPtr.Zero)
            {
                ReleaseHandle();
            }
        }

        private void OnTargetMouseMove(object? sender, MouseEventArgs e)
        {
            if (_target is null)
            {
                return;
            }
            int nextHalf = e.Y < _target.Height / 2 ? 1 : 2;
            if (nextHalf != _hoveredHalf)
            {
                _hoveredHalf = nextHalf;
                _target.Invalidate();
            }
        }

        private void OnTargetMouseLeave(object? sender, EventArgs e)
        {
            if (_hoveredHalf != 0)
            {
                _hoveredHalf = 0;
                _target?.Invalidate();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_ERASEBKGND)
            {
                m.Result = new IntPtr(1);
                return;
            }

            if (m.Msg != WM_PAINT)
            {
                base.WndProc(ref m);
                return;
            }

            if (_target is null || _owner.IsDisposed || Handle == IntPtr.Zero)
            {
                base.WndProc(ref m);
                return;
            }

            IntPtr hdc = NativeMethods.BeginPaint(Handle, out NativeMethods.PAINTSTRUCT ps);
            try
            {
                int w = _target.ClientSize.Width;
                int h = _target.ClientSize.Height;
                if (hdc != IntPtr.Zero && w > 2 && h > 4)
                {
                    using Graphics target = Graphics.FromHdc(hdc);
                    using BufferedGraphics buffered = BufferedGraphicsManager.Current.Allocate(target, new Rectangle(0, 0, w, h));
                    PaintButtons(buffered.Graphics, w, h);
                    buffered.Render(target);
                }
            }
            finally
            {
                NativeMethods.EndPaint(Handle, ref ps);
            }
            m.Result = IntPtr.Zero;
        }

        private void PaintButtons(Graphics g, int w, int h)
        {
            ThemePalette palette = _owner.CurrentPalette;
            int mid = h / 2;
            Color baseFill = _owner.Enabled ? palette.ControlFill : palette.ControlDisabledFill;
            using (var bgBrush = new SolidBrush(baseFill))
            {
                g.FillRectangle(bgBrush, 0, 0, w, h);
            }

            if (_owner.Enabled && _hoveredHalf == 1)
            {
                using var hoverBrush = new SolidBrush(palette.ControlHoverFill);
                g.FillRectangle(hoverBrush, 0, 0, w, mid);
            }
            else if (_owner.Enabled && _hoveredHalf == 2)
            {
                using var hoverBrush = new SolidBrush(palette.ControlHoverFill);
                g.FillRectangle(hoverBrush, 0, mid, w, h - mid);
            }

            using (var dividerPen = new Pen(palette.Divider, 1f))
            {
                g.DrawLine(dividerPen, 0, 0, 0, h - 1);
                g.DrawLine(dividerPen, 0, mid, w - 1, mid);
            }

            Color fg = _owner.Enabled ? palette.TextSecondary : palette.TextDisabled;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = w / 2f;
            float arm = Math.Max(2.2f, Math.Min(w, mid) * 0.24f);
            using var arrowPen = new Pen(fg, Math.Max(1.25f, _owner.LogicalToDeviceUnits(1)));
            arrowPen.StartCap = LineCap.Round;
            arrowPen.EndCap = LineCap.Round;
            arrowPen.LineJoin = LineJoin.Round;

            float upY = mid / 2f;
            g.DrawLines(arrowPen,
            [
                new PointF(cx - arm, upY + arm * 0.45f),
                new PointF(cx, upY - arm * 0.45f),
                new PointF(cx + arm, upY + arm * 0.45f)
            ]);

            float downY = mid + (h - mid) / 2f;
            g.DrawLines(arrowPen,
            [
                new PointF(cx - arm, downY - arm * 0.45f),
                new PointF(cx, downY + arm * 0.45f),
                new PointF(cx + arm, downY - arm * 0.45f)
            ]);
        }
    }
}

internal sealed class FluentSegmentedControl : Control, IFluentThemed
{
    private readonly string[] _items;
    private ThemePalette _palette = ThemeManager.LightPalette;
    private int _selectedIndex;
    private int _hoveredIndex = -1;

    public event EventHandler? SelectedIndexChanged;

    public FluentSegmentedControl(params string[] items)
    {
        _items = items.Length > 0 ? items : ["System", "Light", "Dark"];
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Grouping;
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = Math.Clamp(value, 0, _items.Length - 1);
            if (_selectedIndex != clamped)
            {
                _selectedIndex = clamped;
                AccessibleDescription = _items[clamped];
                Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.Selection, clamped);
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int maxTextWidth = 0;
        int maxTextHeight = 0;
        foreach (string item in _items)
        {
            Size sz = TextRenderer.MeasureText(item, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            maxTextWidth = Math.Max(maxTextWidth, sz.Width);
            maxTextHeight = Math.Max(maxTextHeight, sz.Height);
        }

        int segmentW = maxTextWidth + LogicalToDeviceUnits(22);
        int pad = LogicalToDeviceUnits(4);
        int height = Math.Max(LogicalToDeviceUnits(28), maxTextHeight + LogicalToDeviceUnits(10));
        return new Size(segmentW * _items.Length + pad, height);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) switch
        {
            Keys.Left or Keys.Right or Keys.Home or Keys.End => true,
            _ => base.IsInputKey(keyData)
        };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled)
        {
            return;
        }

        int next = e.KeyCode switch
        {
            Keys.Left => Math.Max(0, _selectedIndex - 1),
            Keys.Right => Math.Min(_items.Length - 1, _selectedIndex + 1),
            Keys.Home => 0,
            Keys.End => _items.Length - 1,
            _ => _selectedIndex
        };

        if (next != _selectedIndex || e.KeyCode is Keys.Left or Keys.Right or Keys.Home or Keys.End)
        {
            SelectedIndex = next;
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = HitTestSegment(e.X);
        if (idx != _hoveredIndex)
        {
            _hoveredIndex = idx;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left)
        {
            return;
        }

        Focus();
        int idx = HitTestSegment(e.X);
        if (idx >= 0)
        {
            SelectedIndex = idx;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    private int HitTestSegment(int x)
    {
        int inset = LogicalToDeviceUnits(2);
        float usableW = Math.Max(1f, ClientSize.Width - inset * 2f);
        float segW = usableW / _items.Length;
        int idx = (int)((x - inset) / segW);
        return idx >= 0 && idx < _items.Length ? idx : -1;
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using var brush = new SolidBrush(parentBg);
        pevent.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 6 || h <= 6)
        {
            return;
        }

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float outerRadius = LogicalToDeviceUnits(6);
        var outerRect = new RectangleF(0.5f, 0.5f, w - 2f, h - 2f);
        using (GraphicsPath outerPath = ThemeManager.CreateRoundedRectPath(outerRect, outerRadius))
        using (var trackBrush = new SolidBrush(_palette.WindowBackground))
        using (var borderPen = new Pen(_palette.CardBorder, 1f))
        {
            g.FillPath(trackBrush, outerPath);
            g.DrawPath(borderPen, outerPath);
        }

        float inset = LogicalToDeviceUnits(2);
        float usableW = Math.Max(1f, w - inset * 2f);
        float segW = usableW / _items.Length;
        float segH = Math.Max(1f, h - inset * 2f - 1f);
        float pillRadius = LogicalToDeviceUnits(4);

        for (int i = 0; i < _items.Length; i++)
        {
            var segRect = new RectangleF(
                inset + i * segW + 0.5f,
                inset + 0.5f,
                Math.Max(1f, segW - 1f),
                segH);

            bool isSelected = i == _selectedIndex;
            bool isHovered = i == _hoveredIndex && !isSelected;

            if (isSelected)
            {
                using GraphicsPath pillPath = ThemeManager.CreateRoundedRectPath(segRect, pillRadius);
                using var pillBrush = new SolidBrush(_palette.ControlFill);
                using var pillBorder = new Pen(_palette.ControlBorder, 1f);
                g.FillPath(pillBrush, pillPath);

                float edgeY = _palette.IsDark ? segRect.Top + 0.5f : segRect.Bottom - 0.5f;
                using var edgePen = new Pen(_palette.ControlElevationEdge, 1f);
                g.DrawLine(edgePen, segRect.Left + pillRadius * 0.7f, edgeY, segRect.Right - pillRadius * 0.7f, edgeY);

                g.DrawPath(pillBorder, pillPath);
            }
            else if (isHovered)
            {
                using GraphicsPath hoverPath = ThemeManager.CreateRoundedRectPath(segRect, pillRadius);
                using var hoverBrush = new SolidBrush(_palette.MenuItemHover);
                g.FillPath(hoverBrush, hoverPath);
            }

            Color textColor = isSelected ? _palette.TextPrimary : _palette.TextSecondary;
            Font? boldFont = isSelected ? new Font(Font, FontStyle.Bold) : null;
            try
            {
                var textRect = Rectangle.Round(segRect);
                TextRenderer.DrawText(
                    g,
                    _items[i],
                    boldFont ?? Font,
                    textRect,
                    textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            finally
            {
                boldFont?.Dispose();
            }
        }

        if (Focused && ShowFocusCues)
        {
            using GraphicsPath focusPath = ThemeManager.CreateRoundedRectPath(outerRect, outerRadius);
            using var focusPen = new Pen(_palette.Accent, 1.25f);
            g.DrawPath(focusPen, focusPath);
        }
    }
}

internal sealed class FluentInfoBadge : Control, IFluentThemed
{
    private ThemePalette _palette = ThemeManager.LightPalette;
    private bool _hovered;

    public FluentInfoBadge()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.Graphic;
        Size = GetPreferredSize(Size.Empty);
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int edge = LogicalToDeviceUnits(18);
        return new Size(edge, edge);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Size = GetPreferredSize(Size.Empty);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (!_hovered)
        {
            _hovered = true;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hovered)
        {
            _hovered = false;
            Invalidate();
        }
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        Color parentBg = ThemeManager.ResolveOpaqueBackColor(this, _palette.CardSurface);
        using var brush = new SolidBrush(parentBg);
        pevent.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 4 || h <= 4)
        {
            return;
        }

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float stroke = Math.Max(1.1f, LogicalToDeviceUnits(1));
        float diameter = Math.Max(8f, Math.Min(w, h) - LogicalToDeviceUnits(3) - stroke);
        float cx = w / 2f;
        float cy = h / 2f;
        float r = diameter / 2f;
        var circleRect = new RectangleF(cx - r, cy - r, diameter, diameter);

        if (_hovered)
        {
            using var fillBrush = new SolidBrush(_palette.ControlHoverFill);
            g.FillEllipse(fillBrush, circleRect);
        }

        Color fg = _hovered ? _palette.Accent : _palette.TextSecondary;
        using (var borderPen = new Pen(fg, stroke))
        {
            g.DrawEllipse(borderPen, circleRect);
        }

        float dotR = Math.Max(0.9f, r * 0.135f);
        float dotY = cy - r * 0.36f;
        using (var dotBrush = new SolidBrush(fg))
        {
            g.FillEllipse(dotBrush, cx - dotR, dotY - dotR, dotR * 2f, dotR * 2f);
        }

        float stemWidth = Math.Max(1.25f, r * 0.19f);
        using var stemPen = new Pen(fg, stemWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(stemPen, cx, cy - r * 0.06f, cx, cy + r * 0.44f);
    }
}
