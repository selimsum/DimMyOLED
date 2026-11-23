namespace DimMyOLED;

internal sealed class SettingsForm : Form
{
    private static readonly Color BgColor = Color.FromArgb(24, 24, 27);      // #18181B
    private static readonly Color CardColor = Color.FromArgb(39, 39, 42);    // #27272A
    private static readonly Color BorderColor = Color.FromArgb(63, 63, 70);  // #3F3F46
    private static readonly Color TextColor = Color.FromArgb(228, 228, 231); // #E4E4E7
    private static readonly Color MutedColor = Color.FromArgb(161, 161, 170);// #A1A1AA
    private static readonly Color AccentColor = Color.FromArgb(56, 189, 248);// #38BDF8

    private readonly DimmingController _controller;
    private bool _suppressApply;

    private Label _statusBanner = null!;
    private CheckBox _enabledCheck = null!;
    private ComboBox _monitorCombo = null!;
    private Button _refreshMonitorsBtn = null!;

    private TrackBar _normalDimTrack = null!;
    private Label _normalDimValueLabel = null!;

    private TrackBar _lingerTrack = null!;
    private Label _lingerValueLabel = null!;

    private CheckBox _blackoutCheck = null!;
    private TrackBar _blackoutOpacityTrack = null!;
    private Label _blackoutOpacityValueLabel = null!;
    private NumericUpDown _blackoutTimeoutNumeric = null!;

    private CheckBox _keyboardWakeCheck = null!;
    private CheckBox _fullscreenBypassCheck = null!;
    private CheckBox _taskbarCutoutCheck = null!;
    private CheckBox _startWithWindowsCheck = null!;

    private readonly List<string?> _monitorValues = [];

    public event Action? SettingsApplied;

    public SettingsForm(DimmingController controller)
    {
        _controller = controller;

        SuspendLayout();
        Text = "DimMyOLED Settings";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = BgColor;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(510, 620);

        TableLayoutPanel root = BuildUi();
        ResumeLayout(performLayout: true);

        PopulateMonitors();
        LoadFromSettings(_controller.Settings);
        UpdateStatusBanner();

        Size preferred = root.GetPreferredSize(new Size(ClientSize.Width, 0));
        if (preferred.Height > ClientSize.Height)
        {
            ClientSize = new Size(ClientSize.Width, preferred.Height);
        }

        _controller.StatusChanged += OnControllerStatusChanged;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int useDark = 1;
        _ = NativeMethods.DwmSetWindowAttribute(
            Handle,
            NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref useDark,
            sizeof(int));
    }

    private TableLayoutPanel BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(14),
            BackColor = BgColor
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        // Header card
        var headerCard = CreateCardPanel();
        var headerLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            AutoSize = true
        };
        headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titleLabel = new Label
        {
            Text = "DimMyOLED",
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            ForeColor = AccentColor,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        _enabledCheck = CreateCheckBox("Dimming Enabled");
        _enabledCheck.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _enabledCheck.CheckedChanged += (_, _) => ApplyChanges();

        _statusBanner = new Label
        {
            Text = "Status: Initializing...",
            ForeColor = MutedColor,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 0)
        };

        headerLayout.Controls.Add(titleLabel, 0, 0);
        headerLayout.Controls.Add(_enabledCheck, 1, 0);
        headerLayout.Controls.Add(_statusBanner, 0, 1);
        headerLayout.SetColumnSpan(_statusBanner, 2);
        headerCard.Controls.Add(headerLayout);
        root.Controls.Add(headerCard, 0, 0);

        // Target Monitor card
        var monitorCard = CreateCardPanel();
        var monitorLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            AutoSize = true
        };
        monitorLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        monitorLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var monitorHeader = new Label
        {
            Text = "Target OLED Monitor",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };

        _monitorCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            BackColor = BgColor,
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat
        };
        _monitorCombo.SelectedIndexChanged += (_, _) => ApplyChanges();

        _refreshMonitorsBtn = new Button
        {
            Text = "Refresh",
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = BgColor,
            ForeColor = AccentColor,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(8, 0, 0, 0)
        };
        _refreshMonitorsBtn.FlatAppearance.BorderColor = BorderColor;
        _refreshMonitorsBtn.Click += (_, _) =>
        {
            _controller.RefreshMonitors();
            PopulateMonitors();
            LoadFromSettings(_controller.Settings);
            UpdateStatusBanner();
        };

        monitorLayout.Controls.Add(monitorHeader, 0, 0);
        monitorLayout.SetColumnSpan(monitorHeader, 2);
        monitorLayout.Controls.Add(_monitorCombo, 0, 1);
        monitorLayout.Controls.Add(_refreshMonitorsBtn, 1, 1);
        monitorCard.Controls.Add(monitorLayout);
        root.Controls.Add(monitorCard, 0, 1);

        // Dimming & Linger card
        var dimCard = CreateCardPanel();
        var dimLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            AutoSize = true
        };
        dimLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        dimLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var normalDimTitle = new Label
        {
            Text = "Normal Dim Opacity (10% - 95%)",
            ForeColor = TextColor,
            AutoSize = true
        };
        _normalDimValueLabel = new Label
        {
            Text = "70%",
            ForeColor = AccentColor,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Anchor = AnchorStyles.Right
        };
        _normalDimTrack = new TrackBar
        {
            Minimum = 10,
            Maximum = 95,
            TickFrequency = 5,
            SmallChange = 1,
            LargeChange = 5,
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            AutoSize = false,
            Height = 32
        };
        _normalDimTrack.ValueChanged += (_, _) =>
        {
            _normalDimValueLabel.Text = $"{_normalDimTrack.Value}%";
            ApplyChanges();
        };

        var lingerTitle = new Label
        {
            Text = "Linger Delay Before Dimming (0.2s - 10.0s)",
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 0)
        };
        _lingerValueLabel = new Label
        {
            Text = "1.5 s",
            ForeColor = AccentColor,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 6, 0, 0)
        };
        _lingerTrack = new TrackBar
        {
            Minimum = 2,
            Maximum = 100,
            TickFrequency = 10,
            SmallChange = 1,
            LargeChange = 5,
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            AutoSize = false,
            Height = 32
        };
        _lingerTrack.ValueChanged += (_, _) =>
        {
            _lingerValueLabel.Text = $"{_lingerTrack.Value / 10.0:0.0} s";
            ApplyChanges();
        };

        dimLayout.Controls.Add(normalDimTitle, 0, 0);
        dimLayout.Controls.Add(_normalDimValueLabel, 1, 0);
        dimLayout.Controls.Add(_normalDimTrack, 0, 1);
        dimLayout.SetColumnSpan(_normalDimTrack, 2);
        dimLayout.Controls.Add(lingerTitle, 0, 2);
        dimLayout.Controls.Add(_lingerValueLabel, 1, 2);
        dimLayout.Controls.Add(_lingerTrack, 0, 3);
        dimLayout.SetColumnSpan(_lingerTrack, 2);
        dimCard.Controls.Add(dimLayout);
        root.Controls.Add(dimCard, 0, 2);

        // Deep-Blackout card
        var blackoutCard = CreateCardPanel();
        var blackoutLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 3,
            AutoSize = true
        };
        blackoutLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        blackoutLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        blackoutLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _blackoutCheck = CreateCheckBox("Progressive Deep-Blackout");
        _blackoutCheck.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        _blackoutCheck.CheckedChanged += (_, _) =>
        {
            UpdateBlackoutControlsEnabled();
            ApplyChanges();
        };

        var timeoutLabel = new Label
        {
            Text = "After (min):",
            ForeColor = MutedColor,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(8, 4, 4, 0)
        };
        _blackoutTimeoutNumeric = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 60,
            Value = 3,
            Width = 58,
            BackColor = BgColor,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        _blackoutTimeoutNumeric.ValueChanged += (_, _) => ApplyChanges();

        var blackoutOpacityTitle = new Label
        {
            Text = "Deep-Blackout Opacity (80% - 100%)",
            ForeColor = MutedColor,
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 0)
        };
        _blackoutOpacityValueLabel = new Label
        {
            Text = "98%",
            ForeColor = AccentColor,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 6, 0, 0)
        };
        _blackoutOpacityTrack = new TrackBar
        {
            Minimum = 80,
            Maximum = 100,
            TickFrequency = 5,
            SmallChange = 1,
            LargeChange = 5,
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            AutoSize = false,
            Height = 32
        };
        _blackoutOpacityTrack.ValueChanged += (_, _) =>
        {
            _blackoutOpacityValueLabel.Text = $"{_blackoutOpacityTrack.Value}%";
            ApplyChanges();
        };

        blackoutLayout.Controls.Add(_blackoutCheck, 0, 0);
        blackoutLayout.Controls.Add(timeoutLabel, 1, 0);
        blackoutLayout.Controls.Add(_blackoutTimeoutNumeric, 2, 0);
        blackoutLayout.Controls.Add(blackoutOpacityTitle, 0, 1);
        blackoutLayout.SetColumnSpan(blackoutOpacityTitle, 2);
        blackoutLayout.Controls.Add(_blackoutOpacityValueLabel, 2, 1);
        blackoutLayout.Controls.Add(_blackoutOpacityTrack, 0, 2);
        blackoutLayout.SetColumnSpan(_blackoutOpacityTrack, 3);
        blackoutCard.Controls.Add(blackoutLayout);
        root.Controls.Add(blackoutCard, 0, 3);

        // Behavior options card
        var behaviorCard = CreateCardPanel();
        var behaviorLayout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true
        };

        _keyboardWakeCheck = CreateCheckBox("Smart Keyboard Focus Wake (Alt+Tab to OLED screen)");
        _fullscreenBypassCheck = CreateCheckBox("Fullscreen / Video Bypass on OLED Screen");
        _taskbarCutoutCheck = CreateCheckBox("Keep Taskbar Undimmed (Taskbar Cutout)");
        _startWithWindowsCheck = CreateCheckBox("Start with Windows");

        _keyboardWakeCheck.CheckedChanged += (_, _) => ApplyChanges();
        _fullscreenBypassCheck.CheckedChanged += (_, _) => ApplyChanges();
        _taskbarCutoutCheck.CheckedChanged += (_, _) => ApplyChanges();
        _startWithWindowsCheck.CheckedChanged += (_, _) => ApplyChanges();

        behaviorLayout.Controls.Add(_keyboardWakeCheck);
        behaviorLayout.Controls.Add(_fullscreenBypassCheck);
        behaviorLayout.Controls.Add(_taskbarCutoutCheck);
        behaviorLayout.Controls.Add(_startWithWindowsCheck);
        behaviorCard.Controls.Add(behaviorLayout);
        root.Controls.Add(behaviorCard, 0, 4);

        return root;
    }

    private static Panel CreateCardPanel() => new()
    {
        Dock = DockStyle.Fill,
        BackColor = CardColor,
        Padding = new Padding(12, 10, 12, 10),
        Margin = new Padding(0, 0, 0, 10),
        AutoSize = true
    };

    private static CheckBox CreateCheckBox(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = TextColor,
        BackColor = Color.Transparent,
        Margin = new Padding(0, 3, 0, 3)
    };

    private void PopulateMonitors()
    {
        _suppressApply = true;
        try
        {
            _monitorCombo.Items.Clear();
            _monitorValues.Clear();

            _monitorCombo.Items.Add("Auto-detect ASUS OLED (SDC41A0 / Secondary)");
            _monitorValues.Add(null);

            foreach (MonitorInfo m in _controller.Monitors)
            {
                _monitorCombo.Items.Add(m.DisplayLabel);
                _monitorValues.Add(!string.IsNullOrWhiteSpace(m.HardwareId) ? m.HardwareId : m.DeviceName);
            }
        }
        finally
        {
            _suppressApply = false;
        }
    }

    private void LoadFromSettings(AppSettings s)
    {
        _suppressApply = true;
        try
        {
            _enabledCheck.Checked = s.Enabled;
            _normalDimTrack.Value = Math.Clamp(s.NormalDimPercent, 10, 95);
            _normalDimValueLabel.Text = $"{_normalDimTrack.Value}%";

            int lingerTenths = Math.Clamp((int)Math.Round(s.LingerDelaySeconds * 10.0), 2, 100);
            _lingerTrack.Value = lingerTenths;
            _lingerValueLabel.Text = $"{lingerTenths / 10.0:0.0} s";

            _blackoutCheck.Checked = s.DeepBlackoutEnabled;
            _blackoutOpacityTrack.Value = Math.Clamp(s.DeepBlackoutPercent, 80, 100);
            _blackoutOpacityValueLabel.Text = $"{_blackoutOpacityTrack.Value}%";
            _blackoutTimeoutNumeric.Value = Math.Clamp(s.DeepBlackoutTimeoutMinutes, 1, 60);

            _keyboardWakeCheck.Checked = s.SmartKeyboardWakeEnabled;
            _fullscreenBypassCheck.Checked = s.FullscreenBypassEnabled;
            _taskbarCutoutCheck.Checked = s.TaskbarCutoutEnabled;
            _startWithWindowsCheck.Checked = s.StartWithWindows;

            int selectedIdx = 0;
            if (!string.IsNullOrWhiteSpace(s.PreferredMonitorId))
            {
                for (int i = 1; i < _monitorValues.Count; i++)
                {
                    if (string.Equals(_monitorValues[i], s.PreferredMonitorId, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIdx = i;
                        break;
                    }
                }
            }
            _monitorCombo.SelectedIndex = selectedIdx;

            UpdateBlackoutControlsEnabled();
        }
        finally
        {
            _suppressApply = false;
        }
    }

    private void UpdateBlackoutControlsEnabled()
    {
        bool enabled = _blackoutCheck.Checked;
        _blackoutOpacityTrack.Enabled = enabled;
        _blackoutTimeoutNumeric.Enabled = enabled;
    }

    private void ApplyChanges()
    {
        if (_suppressApply)
        {
            return;
        }

        var next = _controller.Settings.Clone();
        next.Enabled = _enabledCheck.Checked;
        next.PreferredMonitorId = _monitorCombo.SelectedIndex >= 0 && _monitorCombo.SelectedIndex < _monitorValues.Count
            ? _monitorValues[_monitorCombo.SelectedIndex]
            : null;
        next.NormalDimPercent = _normalDimTrack.Value;
        next.LingerDelaySeconds = _lingerTrack.Value / 10.0;
        next.DeepBlackoutEnabled = _blackoutCheck.Checked;
        next.DeepBlackoutPercent = _blackoutOpacityTrack.Value;
        next.DeepBlackoutTimeoutMinutes = (int)_blackoutTimeoutNumeric.Value;
        next.SmartKeyboardWakeEnabled = _keyboardWakeCheck.Checked;
        next.FullscreenBypassEnabled = _fullscreenBypassCheck.Checked;
        next.TaskbarCutoutEnabled = _taskbarCutoutCheck.Checked;
        next.StartWithWindows = _startWithWindowsCheck.Checked;

        _controller.UpdateSettings(next);
        SettingsApplied?.Invoke();
    }

    private void OnControllerStatusChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(UpdateStatusBanner);
        }
        else
        {
            UpdateStatusBanner();
        }
    }

    private void UpdateStatusBanner()
    {
        MonitorInfo? target = _controller.TargetMonitor;
        string targetDesc = target is null
            ? "No monitor detected"
            : $"{target.DeviceName} [{(string.IsNullOrWhiteSpace(target.HardwareId) ? "Unknown" : target.HardwareId)}] {target.Bounds.Width}x{target.Bounds.Height}";

        string stateDesc = _controller.CurrentState switch
        {
            DimmingState.Disabled => "Paused",
            DimmingState.ActiveBright => "Active / Bright (0%)",
            DimmingState.Lingering => "Lingering (0%)",
            DimmingState.NormalDim => $"Normal Dim ({_controller.CurrentDimPercent}%)",
            DimmingState.DeepBlackout => $"Deep Blackout ({_controller.CurrentDimPercent}%)",
            _ => _controller.CurrentState.ToString()
        };

        _statusBanner.Text = $"Target: {targetDesc}  |  State: {stateDesc}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller.StatusChanged -= OnControllerStatusChanged;
        }
        base.Dispose(disposing);
    }
}
