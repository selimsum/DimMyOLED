using System.Drawing.Drawing2D;

namespace DimMyOLED;

internal sealed class SettingsForm : Form
{
    private static readonly Color BgColor = Color.FromArgb(20, 20, 23);           // #141417
    private static readonly Color HeroColor = Color.FromArgb(9, 9, 11);           // #09090B
    private static readonly Color CardColor = Color.FromArgb(31, 31, 36);         // #1F1F24
    private static readonly Color CardBorderColor = Color.FromArgb(100, 100, 110); // #64646E (>=3.1:1 on BgColor)
    private static readonly Color ControlBorderColor = Color.FromArgb(110, 110, 120); // #6E6E78 (>=3.15:1 on CardColor)
    private static readonly Color HoverBgColor = Color.FromArgb(46, 46, 54);      // #2E2E36
    private static readonly Color DividerColor = Color.FromArgb(63, 63, 70);      // #3F3F46
    private static readonly Color TextColor = Color.FromArgb(244, 244, 245);      // #F4F4F5
    private static readonly Color MutedColor = Color.FromArgb(161, 161, 170);     // #A1A1AA
    private static readonly Color DisabledTextColor = Color.FromArgb(113, 113, 122); // #71717A
    private static readonly Color AccentColor = Color.FromArgb(56, 189, 248);     // #38BDF8
    private static readonly Color ErrorColor = Color.FromArgb(248, 113, 113);     // #F87171

    private readonly DimmingController _controller;
    private readonly List<string?> _monitorValues = [];
    private readonly ToolTip _toolTip;
    private readonly System.Windows.Forms.Timer _feedbackTimer;
    private readonly Icon _formIcon;

    private readonly Font _bodyFont;
    private readonly Font _boldFont;
    private readonly Font _titleFont;
    private readonly Font _smallFont;
    private readonly Font _badgeFont;

    private TableLayoutPanel _root = null!;
    private Label _stateBadge = null!;
    private Label _statusBanner = null!;
    private Label _inlineErrorLabel = null!;
    private Button _resumePauseBtn = null!;
    private CheckBox _enabledCheck = null!;

    private ComboBox _monitorCombo = null!;
    private Button _identifyBtn = null!;
    private Button _refreshMonitorsBtn = null!;

    private TrackBar _normalDimTrack = null!;
    private Label _normalDimValueLabel = null!;
    private Button _previewDimBtn = null!;

    private TrackBar _lingerTrack = null!;
    private Label _lingerValueLabel = null!;

    private CheckBox _blackoutCheck = null!;
    private Button _previewBlackoutBtn = null!;
    private TableLayoutPanel _blackoutDetailsPanel = null!;
    private Label _blackoutTimeoutLabel = null!;
    private NumericUpDown _blackoutTimeoutNumeric = null!;
    private Label _blackoutOpacityTitle = null!;
    private TrackBar _blackoutOpacityTrack = null!;
    private Label _blackoutOpacityValueLabel = null!;
    private Label _blackoutHintLabel = null!;

    private CheckBox _keyboardWakeCheck = null!;
    private CheckBox _fullscreenBypassCheck = null!;
    private CheckBox _taskbarCutoutCheck = null!;
    private CheckBox _startWithWindowsCheck = null!;

    private Label _feedbackLabel = null!;
    private Button _resetBtn = null!;
    private Button _closeBtn = null!;

    private bool _suppressApply;
    private bool _blackoutDetailsExpanded = true;

    public event Action? SettingsApplied;

    internal int DisplayedNormalDimPercent => _normalDimTrack.Value;
    internal double DisplayedLingerSeconds => _lingerTrack.Value / 10.0;
    internal bool IsBlackoutDetailsVisible => _blackoutDetailsExpanded;

    public SettingsForm(DimmingController controller)
    {
        _controller = controller;

        _bodyFont = new Font("Segoe UI", 9.5f);
        _boldFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        _titleFont = new Font("Segoe UI", 12.5f, FontStyle.Bold);
        _smallFont = new Font("Segoe UI", 8.5f);
        _badgeFont = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        _formIcon = TrayApplicationContext.CreateAppIcon();

        _toolTip = new ToolTip
        {
            AutoPopDelay = 7000,
            InitialDelay = 400,
            ReshowDelay = 200,
            ShowAlways = true
        };

        _feedbackTimer = new System.Windows.Forms.Timer { Interval = 2600 };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            if (!IsDisposed)
            {
                _feedbackLabel.Text = "Changes save automatically";
                _feedbackLabel.ForeColor = MutedColor;
            }
        };

        SuspendLayout();
        Text = "DimMyOLED Settings";
        Icon = _formIcon;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = BgColor;
        ForeColor = TextColor;
        Font = _bodyFont;
        ClientSize = new Size(520, 480);

        _root = BuildUi();
        CancelButton = _closeBtn;
        ResumeLayout(performLayout: true);

        PopulateMonitors(_controller.Settings.PreferredMonitorId);
        LoadFromSettings(_controller.Settings);
        UpdateStatusBanner();
        FitHeightToContent();

        _controller.StatusChanged += OnControllerStatusChanged;
        _controller.SettingsChanged += OnControllerSettingsChanged;
        FormClosing += (_, _) =>
        {
            if (_controller.IsPreviewActive)
            {
                _controller.CancelPreview();
            }
        };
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

        int roundCorner = NativeMethods.DWMWCP_ROUND;
        _ = NativeMethods.DwmSetWindowAttribute(
            Handle,
            NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref roundCorner,
            sizeof(int));
    }

    private TableLayoutPanel BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12, 10, 12, 10),
            BackColor = BgColor
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        root.Controls.Add(BuildHeroCard(), 0, 0);
        root.Controls.Add(BuildScheduleCard(), 0, 1);
        root.Controls.Add(BuildBehaviorCard(), 0, 2);
        root.Controls.Add(BuildFooterBar(), 0, 3);

        return root;
    }

    private Control BuildHeroCard()
    {
        var heroCard = CreateCardPanel(HeroColor);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titleGroup = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        var titleLabel = new Label
        {
            Text = "DimMyOLED",
            Font = _titleFont,
            ForeColor = AccentColor,
            AutoSize = true,
            Margin = new Padding(0, 0, 8, 0)
        };

        _stateBadge = new Label
        {
            Text = "BRIGHT",
            Font = _badgeFont,
            ForeColor = AccentColor,
            BackColor = Color.FromArgb(8, 47, 73),
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2),
            Margin = new Padding(0, 4, 0, 0)
        };

        titleGroup.Controls.Add(titleLabel);
        titleGroup.Controls.Add(_stateBadge);

        var rightHeaderFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right | AnchorStyles.Top,
            Margin = new Padding(0)
        };

        _resumePauseBtn = CreateActionButton("&Resume Now", isAccent: true);
        _resumePauseBtn.Margin = new Padding(0, 0, 8, 0);
        _resumePauseBtn.Visible = false;
        _resumePauseBtn.AccessibleName = "Resume dimming now";
        _resumePauseBtn.Click += (_, _) =>
        {
            _controller.ResumeFromPause();
            ShowFeedback("Dimming resumed", isPositive: true);
        };

        _enabledCheck = CreateCheckBox("&Dimming Enabled");
        _enabledCheck.Font = _boldFont;
        _enabledCheck.Margin = new Padding(0, 3, 0, 0);
        _enabledCheck.AccessibleName = "Dimming Enabled";
        _enabledCheck.AccessibleDescription = "Master toggle to enable or pause automatic OLED dimming";
        _enabledCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _toolTip.SetToolTip(_enabledCheck, "Enable or pause automatic dimming on your target OLED monitor.");

        rightHeaderFlow.Controls.Add(_resumePauseBtn);
        rightHeaderFlow.Controls.Add(_enabledCheck);

        _statusBanner = new Label
        {
            Text = "Initializing...",
            ForeColor = MutedColor,
            Dock = DockStyle.Fill,
            AutoSize = false,
            AutoEllipsis = true,
            Height = _bodyFont.Height + 4,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 2, 0, 4)
        };

        _inlineErrorLabel = new Label
        {
            Text = string.Empty,
            ForeColor = ErrorColor,
            Font = _smallFont,
            AutoSize = true,
            Visible = false,
            Margin = new Padding(0, 0, 0, 4)
        };

        var monitorHeader = new Label
        {
            Text = "Target &OLED Display",
            Font = _boldFont,
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 3)
        };

        var monitorRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0)
        };
        monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _monitorCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            BackColor = BgColor,
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat,
            AccessibleName = "Target OLED display",
            AccessibleDescription = "Select which monitor DimMyOLED protects"
        };
        HookDarkTheme(_monitorCombo, "DarkMode_CFD");
        _monitorCombo.SelectedIndexChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _toolTip.SetToolTip(_monitorCombo, "Choose which connected display gets dimmed when inactive.");

        _identifyBtn = CreateActionButton("&Identify", isAccent: true);
        _identifyBtn.Margin = new Padding(8, 0, 0, 0);
        _identifyBtn.AccessibleName = "Identify target monitor";
        _identifyBtn.AccessibleDescription = "Briefly displays an identification banner on the currently selected monitor";
        _identifyBtn.Click += (_, _) =>
        {
            _controller.IdentifyTargetMonitor();
            ShowFeedback("Identifying target display...", isPositive: true);
        };
        _toolTip.SetToolTip(_identifyBtn, "Flash a brief banner on the targeted display to confirm it physically.");

        _refreshMonitorsBtn = CreateActionButton("&Refresh", isAccent: false);
        _refreshMonitorsBtn.Margin = new Padding(6, 0, 0, 0);
        _refreshMonitorsBtn.AccessibleName = "Refresh monitors";
        _refreshMonitorsBtn.AccessibleDescription = "Re-scan connected displays";
        _refreshMonitorsBtn.Click += (_, _) =>
        {
            _controller.RefreshMonitors();
            PopulateMonitors(_controller.Settings.PreferredMonitorId);
            LoadFromSettings(_controller.Settings);
            UpdateStatusBanner();
            ShowFeedback("Display list refreshed", isPositive: true);
        };
        _toolTip.SetToolTip(_refreshMonitorsBtn, "Re-scan connected monitors after docking or plugging in a display.");

        monitorRow.Controls.Add(_monitorCombo, 0, 0);
        monitorRow.Controls.Add(_identifyBtn, 1, 0);
        monitorRow.Controls.Add(_refreshMonitorsBtn, 2, 0);

        layout.Controls.Add(titleGroup, 0, 0);
        layout.Controls.Add(rightHeaderFlow, 1, 0);
        layout.Controls.Add(_statusBanner, 0, 1);
        layout.SetColumnSpan(_statusBanner, 2);
        layout.Controls.Add(_inlineErrorLabel, 0, 2);
        layout.SetColumnSpan(_inlineErrorLabel, 2);
        layout.Controls.Add(monitorHeader, 0, 3);
        layout.SetColumnSpan(monitorHeader, 2);
        layout.Controls.Add(monitorRow, 0, 4);
        layout.SetColumnSpan(monitorRow, 2);

        heroCard.Controls.Add(layout);
        return heroCard;
    }

    private Control BuildScheduleCard()
    {
        var scheduleCard = CreateCardPanel(CardColor);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 8,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var sectionHeader = new Label
        {
            Text = "Dimming Schedule",
            Font = _boldFont,
            ForeColor = TextColor,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 1, 0, 4)
        };

        _previewDimBtn = CreateActionButton("&Preview (3s)", isAccent: true);
        _previewDimBtn.Anchor = AnchorStyles.Right;
        _previewDimBtn.Margin = new Padding(0, 0, 0, 4);
        _previewDimBtn.AccessibleName = "Preview normal dim opacity for 3 seconds";
        _previewDimBtn.Click += (_, _) =>
        {
            if (_controller.CurrentPreviewMode == PreviewMode.NormalDim)
            {
                _controller.CancelPreview();
                ShowFeedback("Preview stopped", isPositive: false);
            }
            else
            {
                _controller.TriggerPreview(PreviewMode.NormalDim, 3.0);
                ShowFeedback($"Previewing {_normalDimTrack.Value}% dim for 3s...", isPositive: true);
            }
            UpdatePreviewButtons();
        };
        _toolTip.SetToolTip(_previewDimBtn, "Temporarily preview Normal Dim Opacity on the target display for 3 seconds.");

        var normalDimTitle = new Label
        {
            Text = "Normal Dim Opacity (10% – 95%)",
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0)
        };
        _normalDimValueLabel = new Label
        {
            Text = "70%",
            ForeColor = AccentColor,
            Font = _boldFont,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };
        _normalDimTrack = CreateTrackBar(10, 95, 5, "Normal Dim Opacity", "70 percent");
        _normalDimTrack.ValueChanged += (_, _) =>
        {
            _normalDimValueLabel.Text = $"{_normalDimTrack.Value}%";
            _normalDimTrack.AccessibleDescription = $"{_normalDimTrack.Value} percent";
            ApplyChanges(deferDiskSave: true);
        };
        _normalDimTrack.MouseUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _normalDimTrack.KeyUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _toolTip.SetToolTip(_normalDimTrack, "Initial darkness applied once your cursor leaves the OLED display.");

        var lingerTitle = new Label
        {
            Text = "Linger Delay Before Dimming (0.2s – 15.0s)",
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 0)
        };
        _lingerValueLabel = new Label
        {
            Text = "1.5 s",
            ForeColor = AccentColor,
            Font = _boldFont,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 2, 0, 0)
        };
        _lingerTrack = CreateTrackBar(2, 150, 10, "Linger Delay Before Dimming", "1.5 seconds");
        _lingerTrack.ValueChanged += (_, _) =>
        {
            string formatted = $"{_lingerTrack.Value / 10.0:0.0} seconds";
            _lingerValueLabel.Text = $"{_lingerTrack.Value / 10.0:0.0} s";
            _lingerTrack.AccessibleDescription = formatted;
            ApplyChanges(deferDiskSave: true);
        };
        _lingerTrack.MouseUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _lingerTrack.KeyUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _toolTip.SetToolTip(_lingerTrack, "Grace period after leaving the OLED before Normal Dim fades in.");

        var divider = new Panel
        {
            Height = 1,
            Dock = DockStyle.Fill,
            BackColor = DividerColor,
            Margin = new Padding(0, 4, 0, 6)
        };

        _blackoutCheck = CreateCheckBox("Progressive &Deep-Blackout");
        _blackoutCheck.Font = _boldFont;
        _blackoutCheck.Anchor = AnchorStyles.Left;
        _blackoutCheck.Margin = new Padding(0, 2, 0, 2);
        _blackoutCheck.AccessibleName = "Progressive Deep-Blackout";
        _blackoutCheck.AccessibleDescription = "Gradually deepens dimming after extended inactivity on the OLED monitor";
        _blackoutCheck.CheckedChanged += (_, _) =>
        {
            UpdateBlackoutControlsEnabled();
            ApplyChanges(deferDiskSave: false);
            FitHeightToContent();
        };
        _toolTip.SetToolTip(_blackoutCheck, "Deepen dimming further when the OLED stays idle for several minutes.");

        var blackoutRightControls = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };

        _blackoutTimeoutLabel = new Label
        {
            Text = "After (min):",
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0, 4, 4, 0)
        };
        _blackoutTimeoutNumeric = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 60,
            Value = 3,
            Width = 56,
            BackColor = BgColor,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 1, 6, 0),
            AccessibleName = "Deep-blackout timeout in minutes",
            AccessibleDescription = "3 minutes after leaving the OLED display"
        };
        HookNumericDarkTheme(_blackoutTimeoutNumeric);
        _blackoutTimeoutNumeric.ValueChanged += (_, _) =>
        {
            _blackoutTimeoutNumeric.AccessibleDescription = $"{(int)_blackoutTimeoutNumeric.Value} minutes after leaving the OLED display";
            ApplyChanges(deferDiskSave: false);
        };
        _toolTip.SetToolTip(_blackoutTimeoutNumeric, "Minutes of continuous inactivity after leaving the OLED display before Deep-Blackout begins.");

        _previewBlackoutBtn = CreateActionButton("Test (&3s)", isAccent: false);
        _previewBlackoutBtn.Margin = new Padding(0);
        _previewBlackoutBtn.AccessibleName = "Test deep-blackout opacity for 3 seconds";
        _previewBlackoutBtn.Click += (_, _) =>
        {
            if (_controller.CurrentPreviewMode == PreviewMode.DeepBlackout)
            {
                _controller.CancelPreview();
                ShowFeedback("Preview stopped", isPositive: false);
            }
            else
            {
                _controller.TriggerPreview(PreviewMode.DeepBlackout, 3.0);
                ShowFeedback($"Testing {_blackoutOpacityTrack.Value}% blackout for 3s...", isPositive: true);
            }
            UpdatePreviewButtons();
        };
        _toolTip.SetToolTip(_previewBlackoutBtn, "Safely test Deep-Blackout opacity for 3 seconds before leaving it unattended.");

        blackoutRightControls.Controls.Add(_blackoutTimeoutLabel);
        blackoutRightControls.Controls.Add(_blackoutTimeoutNumeric);
        blackoutRightControls.Controls.Add(_previewBlackoutBtn);

        _blackoutDetailsPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 3, 0, 0)
        };
        _blackoutDetailsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _blackoutDetailsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _blackoutOpacityTitle = new Label
        {
            Text = "Deep-Blackout Opacity (80% – 100%)",
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0)
        };
        _blackoutOpacityValueLabel = new Label
        {
            Text = "98%",
            ForeColor = AccentColor,
            Font = _boldFont,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };
        _blackoutOpacityTrack = CreateTrackBar(80, 100, 5, "Deep-Blackout Opacity", "98 percent");
        _blackoutOpacityTrack.ValueChanged += (_, _) =>
        {
            _blackoutOpacityValueLabel.Text = $"{_blackoutOpacityTrack.Value}%";
            _blackoutOpacityTrack.AccessibleDescription = $"{_blackoutOpacityTrack.Value} percent";
            ApplyChanges(deferDiskSave: true);
        };
        _blackoutOpacityTrack.MouseUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _blackoutOpacityTrack.KeyUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _toolTip.SetToolTip(_blackoutOpacityTrack, "Near-black opacity for long idle periods (100% turns pixels completely black).");

        _blackoutHintLabel = new Label
        {
            Text = "Countdown starts when leaving the OLED; move cursor or Alt+Tab to wake.",
            ForeColor = MutedColor,
            Font = _smallFont,
            AutoSize = true,
            Margin = new Padding(0)
        };

        _blackoutDetailsPanel.Controls.Add(_blackoutOpacityTitle, 0, 0);
        _blackoutDetailsPanel.Controls.Add(_blackoutOpacityValueLabel, 1, 0);
        _blackoutDetailsPanel.Controls.Add(_blackoutOpacityTrack, 0, 1);
        _blackoutDetailsPanel.SetColumnSpan(_blackoutOpacityTrack, 2);
        _blackoutDetailsPanel.Controls.Add(_blackoutHintLabel, 0, 2);
        _blackoutDetailsPanel.SetColumnSpan(_blackoutHintLabel, 2);

        layout.Controls.Add(sectionHeader, 0, 0);
        layout.Controls.Add(_previewDimBtn, 1, 0);
        layout.Controls.Add(normalDimTitle, 0, 1);
        layout.Controls.Add(_normalDimValueLabel, 1, 1);
        layout.Controls.Add(_normalDimTrack, 0, 2);
        layout.SetColumnSpan(_normalDimTrack, 2);
        layout.Controls.Add(lingerTitle, 0, 3);
        layout.Controls.Add(_lingerValueLabel, 1, 3);
        layout.Controls.Add(_lingerTrack, 0, 4);
        layout.SetColumnSpan(_lingerTrack, 2);
        layout.Controls.Add(divider, 0, 5);
        layout.SetColumnSpan(divider, 2);
        layout.Controls.Add(_blackoutCheck, 0, 6);
        layout.Controls.Add(blackoutRightControls, 1, 6);
        layout.Controls.Add(_blackoutDetailsPanel, 0, 7);
        layout.SetColumnSpan(_blackoutDetailsPanel, 2);

        scheduleCard.Controls.Add(layout);
        return scheduleCard;
    }

    private Control BuildBehaviorCard()
    {
        var behaviorCard = CreateCardPanel(CardColor);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var header = new Label
        {
            Text = "Behavior & Startup",
            Font = _boldFont,
            ForeColor = TextColor,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        _keyboardWakeCheck = CreateCheckBox("Smart &Keyboard Focus Wake (Alt+Tab to OLED screen)");
        _fullscreenBypassCheck = CreateCheckBox("&Fullscreen / Video Bypass on OLED screen");
        _taskbarCutoutCheck = CreateCheckBox("Keep &Taskbar Undimmed");
        _startWithWindowsCheck = CreateCheckBox("Start with &Windows (minimized to tray)");

        _keyboardWakeCheck.AccessibleName = "Smart Keyboard Focus Wake";
        _fullscreenBypassCheck.AccessibleName = "Fullscreen and Video Bypass";
        _taskbarCutoutCheck.AccessibleName = "Keep Taskbar Undimmed";
        _startWithWindowsCheck.AccessibleName = "Start with Windows minimized to tray";

        _keyboardWakeCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _fullscreenBypassCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _taskbarCutoutCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _startWithWindowsCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);

        _toolTip.SetToolTip(_keyboardWakeCheck, "Keep the OLED bright when you Alt+Tab to a window on it, until focus leaves or the mouse moves.");
        _toolTip.SetToolTip(_fullscreenBypassCheck, "Automatically suspend dimming while a fullscreen video or app is visible on the OLED screen.");
        _toolTip.SetToolTip(_taskbarCutoutCheck, "Exclude the Windows taskbar strip from the dimming overlay.");
        _toolTip.SetToolTip(_startWithWindowsCheck, "Launch DimMyOLED automatically in the system tray when signing in to Windows.");

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_keyboardWakeCheck, 0, 1);
        layout.Controls.Add(_fullscreenBypassCheck, 0, 2);
        layout.Controls.Add(_taskbarCutoutCheck, 0, 3);
        layout.Controls.Add(_startWithWindowsCheck, 0, 4);

        behaviorCard.Controls.Add(layout);
        return behaviorCard;
    }

    private Control BuildFooterBar()
    {
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _feedbackLabel = new Label
        {
            Text = "Changes save automatically",
            Font = _smallFont,
            ForeColor = MutedColor,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(2, 6, 8, 0)
        };

        _resetBtn = CreateActionButton("R&eset Defaults", isAccent: false);
        _resetBtn.Margin = new Padding(0, 0, 8, 0);
        _resetBtn.AccessibleName = "Reset settings to defaults";
        _resetBtn.Click += (_, _) =>
        {
            AppSettings defaults = AppSettings.CreateDefaults();
            _controller.UpdateSettings(defaults, out string? errorMessage, persist: true, deferDiskSave: false);
            PopulateMonitors(_controller.Settings.PreferredMonitorId);
            LoadFromSettings(_controller.Settings);
            UpdateStatusBanner();
            if (!string.IsNullOrWhiteSpace(errorMessage))
            {
                ShowInlineError(errorMessage);
            }
            else
            {
                ClearInlineError();
                ShowFeedback("Defaults restored", isPositive: true);
            }
            SettingsApplied?.Invoke();
        };
        _toolTip.SetToolTip(_resetBtn, "Restore all dimming timings, toggles, and monitor preference to factory defaults.");

        _closeBtn = CreateActionButton("&Close", isAccent: false);
        _closeBtn.AccessibleName = "Close Settings";
        _closeBtn.Click += (_, _) => Close();
        _toolTip.SetToolTip(_closeBtn, "Close Settings (Esc). DimMyOLED keeps running in the system tray.");

        footer.Controls.Add(_feedbackLabel, 0, 0);
        footer.Controls.Add(_resetBtn, 1, 0);
        footer.Controls.Add(_closeBtn, 2, 0);
        return footer;
    }

    private TrackBar CreateTrackBar(int min, int max, int tickFrequency, string accessibleName, string initialDescription)
    {
        var track = new TrackBar
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = tickFrequency,
            SmallChange = 1,
            LargeChange = Math.Max(2, tickFrequency),
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            AutoSize = false,
            Height = 25,
            Margin = new Padding(0, 0, 0, 2),
            AccessibleName = accessibleName,
            AccessibleDescription = initialDescription,
            AccessibleRole = AccessibleRole.Slider
        };
        HookDarkTheme(track, "DarkMode_Explorer");
        return track;
    }

    private static BorderedCardPanel CreateCardPanel(Color backColor) => new(CardBorderColor)
    {
        Dock = DockStyle.Fill,
        BackColor = backColor,
        Padding = new Padding(12, 9, 12, 9),
        Margin = new Padding(0, 0, 0, 8),
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink
    };

    private CheckBox CreateCheckBox(string text)
    {
        var cb = new CheckBox
        {
            Text = text,
            AutoSize = true,
            ForeColor = TextColor,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 2)
        };
        HookDarkTheme(cb, "DarkMode_Explorer");
        return cb;
    }

    private Button CreateActionButton(string text, bool isAccent)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = BgColor,
            ForeColor = isAccent ? AccentColor : TextColor,
            Padding = new Padding(8, 1, 8, 1),
            Margin = new Padding(0)
        };
        btn.FlatAppearance.BorderColor = ControlBorderColor;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = HoverBgColor;
        btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(63, 63, 72);
        HookDarkTheme(btn, "DarkMode_Explorer");
        return btn;
    }

    private static void HookDarkTheme(Control control, string themeName)
    {
        void Apply()
        {
            if (!control.IsDisposed && control.IsHandleCreated)
            {
                _ = NativeMethods.SetWindowTheme(control.Handle, themeName, null);
            }
        }

        control.HandleCreated += (_, _) => Apply();
        if (control.IsHandleCreated)
        {
            Apply();
        }
    }

    private static void HookNumericDarkTheme(NumericUpDown numeric)
    {
        void ApplyAll()
        {
            if (numeric.IsDisposed || !numeric.IsHandleCreated)
            {
                return;
            }
            _ = NativeMethods.SetWindowTheme(numeric.Handle, "DarkMode_Explorer", null);
            foreach (Control child in numeric.Controls)
            {
                if (child.IsHandleCreated)
                {
                    _ = NativeMethods.SetWindowTheme(child.Handle, "DarkMode_Explorer", null);
                }
            }
        }

        numeric.HandleCreated += (_, _) => ApplyAll();
        if (numeric.IsHandleCreated)
        {
            ApplyAll();
        }
    }

    private void PopulateMonitors(string? preferredMonitorId = null)
    {
        _suppressApply = true;
        try
        {
            _monitorCombo.Items.Clear();
            _monitorValues.Clear();

            _monitorCombo.Items.Add("Auto-detect OLED / Secondary display");
            _monitorValues.Add(null);

            foreach (MonitorInfo m in _controller.Monitors)
            {
                _monitorCombo.Items.Add(m.DisplayLabel);
                _monitorValues.Add(!string.IsNullOrWhiteSpace(m.HardwareId) ? m.HardwareId : m.DeviceName);
            }

            if (!string.IsNullOrWhiteSpace(preferredMonitorId))
            {
                bool found = false;
                for (int i = 1; i < _monitorValues.Count; i++)
                {
                    if (string.Equals(_monitorValues[i], preferredMonitorId, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    _monitorCombo.Items.Add($"Saved display [{preferredMonitorId}] (Disconnected)");
                    _monitorValues.Add(preferredMonitorId);
                }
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
            _normalDimTrack.AccessibleDescription = $"{_normalDimTrack.Value} percent";

            int lingerTenths = Math.Clamp((int)Math.Round(s.LingerDelaySeconds * 10.0), 2, 150);
            _lingerTrack.Value = lingerTenths;
            _lingerValueLabel.Text = $"{lingerTenths / 10.0:0.0} s";
            _lingerTrack.AccessibleDescription = $"{lingerTenths / 10.0:0.0} seconds";

            _blackoutCheck.Checked = s.DeepBlackoutEnabled;
            _blackoutOpacityTrack.Value = Math.Clamp(s.DeepBlackoutPercent, 80, 100);
            _blackoutOpacityValueLabel.Text = $"{_blackoutOpacityTrack.Value}%";
            _blackoutOpacityTrack.AccessibleDescription = $"{_blackoutOpacityTrack.Value} percent";
            _blackoutTimeoutNumeric.Value = Math.Clamp(s.DeepBlackoutTimeoutMinutes, 1, 60);
            _blackoutTimeoutNumeric.AccessibleDescription = $"{(int)_blackoutTimeoutNumeric.Value} minutes after leaving the OLED display";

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
            UpdatePreviewButtons();
        }
        finally
        {
            _suppressApply = false;
        }
    }

    private void UpdateBlackoutControlsEnabled()
    {
        bool enabled = _blackoutCheck.Checked;
        _blackoutDetailsExpanded = enabled;
        _blackoutDetailsPanel.Visible = enabled;
        _blackoutTimeoutLabel.Visible = enabled;
        _blackoutTimeoutNumeric.Visible = enabled;
        _previewBlackoutBtn.Visible = enabled;
        _previewBlackoutBtn.Enabled = enabled;

        _blackoutOpacityTrack.Enabled = enabled;
        _blackoutTimeoutNumeric.Enabled = enabled;
        _blackoutTimeoutLabel.ForeColor = enabled ? TextColor : DisabledTextColor;
        _blackoutOpacityTitle.ForeColor = enabled ? TextColor : DisabledTextColor;
        _blackoutOpacityValueLabel.ForeColor = enabled ? AccentColor : DisabledTextColor;
        _blackoutHintLabel.ForeColor = enabled ? MutedColor : DisabledTextColor;

        _blackoutDetailsPanel.Parent?.PerformLayout(_blackoutDetailsPanel, nameof(Visible));
    }

    private void UpdatePreviewButtons()
    {
        PreviewMode mode = _controller.CurrentPreviewMode;
        _previewDimBtn.Text = mode == PreviewMode.NormalDim ? "Stop &Preview" : "&Preview (3s)";
        _previewBlackoutBtn.Text = mode == PreviewMode.DeepBlackout ? "Stop (&3s)" : "Test (&3s)";
    }

    private void ApplyChanges(bool deferDiskSave)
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

        bool ok = _controller.UpdateSettings(next, out string? errorMessage, persist: true, deferDiskSave: deferDiskSave);
        if (!ok && !string.IsNullOrWhiteSpace(errorMessage))
        {
            ShowInlineError(errorMessage);
        }
        else if (!deferDiskSave)
        {
            ClearInlineError();
        }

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
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                {
                    UpdateStatusBanner();
                    UpdatePreviewButtons();
                }
            });
        }
        else
        {
            UpdateStatusBanner();
            UpdatePreviewButtons();
        }
    }

    private void OnControllerSettingsChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        void Sync()
        {
            if (IsDisposed)
            {
                return;
            }

            bool blackoutWasVisible = _blackoutDetailsExpanded;
            PopulateMonitors(_controller.Settings.PreferredMonitorId);
            LoadFromSettings(_controller.Settings);
            UpdateStatusBanner();
            if (blackoutWasVisible != _blackoutDetailsExpanded)
            {
                FitHeightToContent();
            }
        }

        if (InvokeRequired)
        {
            BeginInvoke(Sync);
        }
        else
        {
            Sync();
        }
    }

    private void UpdateStatusBanner()
    {
        MonitorInfo? target = _controller.TargetMonitor;
        string targetDesc = target is null
            ? "No monitor detected"
            : $"{target.ShortName} ({target.Bounds.Width}×{target.Bounds.Height})";

        string stateDesc = _controller.GetStateSummary();
        _statusBanner.Text = $"{targetDesc}  ·  {stateDesc}";

        bool isTimedPaused = _controller.IsTimedPauseActive;
        _resumePauseBtn.Visible = isTimedPaused;

        (string badgeText, Color fg, Color bg) = _controller.CurrentState switch
        {
            DimmingState.Disabled when isTimedPaused => (
                $"PAUSED {Math.Max(1, (int)Math.Ceiling(_controller.RemainingPauseTime!.Value.TotalMinutes))}M",
                TextColor,
                Color.FromArgb(39, 39, 42)),
            DimmingState.Disabled => (
                "PAUSED",
                TextColor,
                Color.FromArgb(39, 39, 42)),
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.SingleMonitorStandby => (
                "STANDBY",
                AccentColor,
                Color.FromArgb(30, 41, 59)),
            DimmingState.ActiveBright => (
                "BRIGHT",
                Color.FromArgb(125, 211, 252),
                Color.FromArgb(8, 47, 73)),
            DimmingState.Lingering => (
                "LINGERING",
                Color.FromArgb(253, 230, 138),
                Color.FromArgb(39, 39, 42)),
            DimmingState.NormalDim => (
                _controller.WakeReason == ActiveWakeReason.PreviewActive
                    ? $"PREVIEW {_controller.CurrentDimPercent}%"
                    : $"DIMMED {_controller.CurrentDimPercent}%",
                Color.FromArgb(252, 211, 77),
                Color.FromArgb(69, 26, 3)),
            DimmingState.DeepBlackout => (
                _controller.WakeReason == ActiveWakeReason.PreviewActive
                    ? $"TEST {_controller.CurrentDimPercent}%"
                    : $"BLACKOUT {_controller.CurrentDimPercent}%",
                Color.FromArgb(251, 191, 36),
                Color.FromArgb(69, 26, 3)),
            _ => ("ACTIVE", AccentColor, Color.FromArgb(8, 47, 73))
        };

        _stateBadge.Text = badgeText;
        _stateBadge.ForeColor = fg;
        _stateBadge.BackColor = bg;
    }

    private void ShowFeedback(string message, bool isPositive)
    {
        _feedbackTimer.Stop();
        _feedbackLabel.Text = message;
        _feedbackLabel.ForeColor = isPositive ? AccentColor : MutedColor;
        _feedbackTimer.Start();
    }

    private void ShowInlineError(string message)
    {
        _inlineErrorLabel.MaximumSize = new Size(Math.Max(220, ClientSize.Width - LogicalToDeviceUnits(60)), 0);
        _inlineErrorLabel.Text = message;
        if (!_inlineErrorLabel.Visible)
        {
            _inlineErrorLabel.Visible = true;
            FitHeightToContent();
        }
    }

    private void ClearInlineError()
    {
        if (_inlineErrorLabel.Visible)
        {
            _inlineErrorLabel.Visible = false;
            _inlineErrorLabel.Text = string.Empty;
            FitHeightToContent();
        }
    }

    private void FitHeightToContent()
    {
        SuspendLayout();
        foreach (Control card in _root.Controls)
        {
            foreach (Control inner in card.Controls)
            {
                inner.PerformLayout(inner, nameof(Visible));
            }
            card.PerformLayout(card, nameof(Bounds));
        }
        _root.PerformLayout(_root, nameof(Bounds));
        Size preferred = _root.GetPreferredSize(new Size(ClientSize.Width, 0));
        int targetWidth = Math.Max(ClientSize.Width, preferred.Width);
        if (targetWidth != ClientSize.Width)
        {
            preferred = _root.GetPreferredSize(new Size(targetWidth, 0));
        }

        if (targetWidth != ClientSize.Width || preferred.Height != ClientSize.Height)
        {
            ClientSize = new Size(targetWidth, preferred.Height);
        }

        if (_inlineErrorLabel.Visible)
        {
            _inlineErrorLabel.MaximumSize = new Size(Math.Max(220, ClientSize.Width - LogicalToDeviceUnits(60)), 0);
        }

        ResumeLayout(performLayout: true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller.StatusChanged -= OnControllerStatusChanged;
            _controller.SettingsChanged -= OnControllerSettingsChanged;

            _feedbackTimer.Stop();
            _feedbackTimer.Dispose();
            _toolTip.Dispose();
            _formIcon.Dispose();

            _bodyFont.Dispose();
            _boldFont.Dispose();
            _titleFont.Dispose();
            _smallFont.Dispose();
            _badgeFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class BorderedCardPanel : Panel
    {
        private readonly Color _borderColor;

        public BorderedCardPanel(Color borderColor)
        {
            _borderColor = borderColor;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(_borderColor, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, ClientSize.Width - 1), Math.Max(0, ClientSize.Height - 1));
        }
    }
}
