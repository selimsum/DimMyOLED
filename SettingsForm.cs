using System.Globalization;
using System.Runtime.InteropServices;

namespace DimMyOLED;

internal sealed class SettingsForm : Form
{
    private readonly DimmingController _controller;
    private readonly List<(string? Id, string? Serial)> _monitorValues = [];
    private readonly List<Label> _primaryLabels = [];
    private readonly List<Label> _secondaryLabels = [];
    private readonly List<Label> _accentLabels = [];
    private readonly List<TableLayoutPanel> _cardTablePanels = [];
    private readonly List<IFluentThemed> _themedControls = [];
    private readonly ToolTip _toolTip;
    private readonly System.Windows.Forms.Timer _feedbackTimer;
    private readonly Icon _formIcon;

    private readonly Font _bodyFont;
    private readonly Font _boldFont;
    private readonly Font _titleFont;
    private readonly Font _smallFont;
    private readonly Font _badgeFont;

    private ThemePalette _palette;

    private TableLayoutPanel _root = null!;
    private TableLayoutPanel _footerPanel = null!;
    private Label _titleLabel = null!;
    private Label _versionLabel = null!;
    private FluentStatusPill _stateBadge = null!;
    private Label _statusBanner = null!;
    private Label _inlineErrorLabel = null!;
    private FluentButton _resumePauseBtn = null!;
    private FluentToggleSwitch _enabledCheck = null!;

    private FluentComboBox _monitorCombo = null!;
    private TableLayoutPanel _monitorRow = null!;
    private TableLayoutPanel _monitorHintRow = null!;
    private Label _monitorDetectionHintLabel = null!;
    private FluentButton _copyDisplayInfoBtn = null!;
    private FluentButton _identifyBtn = null!;
    private FluentButton _refreshMonitorsBtn = null!;

    private FluentComboBox _dimmingModeCombo = null!;
    private TableLayoutPanel _modeRow = null!;
    private TableLayoutPanel _twoStagePanel = null!;
    private TableLayoutPanel _progressivePanel = null!;
    private FluentNumericUpDown _progressiveMinNumeric = null!;
    private FluentNumericUpDown _progressiveSecNumeric = null!;
    private Label _progressiveHintLabel = null!;

    private FluentSlider _normalDimTrack = null!;
    private Label _normalDimValueLabel = null!;
    private FluentButton _previewDimBtn = null!;

    private FluentSlider _lingerTrack = null!;
    private Label _lingerValueLabel = null!;

    private FluentToggleSwitch _blackoutCheck = null!;
    private FluentButton _previewBlackoutBtn = null!;
    private TableLayoutPanel _blackoutDetailsPanel = null!;
    private Label _blackoutTimeoutLabel = null!;
    private FluentNumericUpDown _blackoutTimeoutNumeric = null!;
    private Label _blackoutOpacityTitle = null!;
    private FluentSlider _blackoutOpacityTrack = null!;
    private Label _blackoutOpacityValueLabel = null!;
    private FluentToggleSwitch _skipBlackoutWhenWindowOpenCheck = null!;
    private Label _blackoutHintLabel = null!;

    private FluentToggleSwitch _keyboardWakeCheck = null!;
    private FluentToggleSwitch _fullscreenBypassCheck = null!;
    private FluentToggleSwitch _taskbarCutoutCheck = null!;
    private FluentToggleSwitch _startWithWindowsCheck = null!;
    private FluentSegmentedControl _themeSelector = null!;

    private Label _feedbackLabel = null!;
    private FluentButton _resetBtn = null!;
    private FluentButton _closeBtn = null!;

    private bool _suppressApply;
    private bool _isApplyingFromSelf;
    private bool _blackoutDetailsExpanded = true;
    private bool _isProgressiveModeSelected;
    private bool _feedbackIsPositive;

    public event Action? SettingsApplied;

    internal DimmingMode DisplayedDimmingMode =>
        _dimmingModeCombo.SelectedIndex == 1 ? DimmingMode.ProgressiveBlackout : DimmingMode.TwoStage;
    internal AppThemeMode DisplayedThemeMode => _themeSelector.SelectedIndex switch
    {
        1 => AppThemeMode.Light,
        2 => AppThemeMode.Dark,
        _ => AppThemeMode.System
    };
    internal int DisplayedNormalDimPercent => _normalDimTrack.Value;
    internal double DisplayedLingerSeconds => _lingerTrack.Value / 10.0;
    internal string DisplayedLingerText => _lingerValueLabel.Text;
    internal int DisplayedProgressiveDurationSeconds =>
        ((int)_progressiveMinNumeric.Value * 60) + (int)_progressiveSecNumeric.Value;
    internal bool IsTwoStagePanelVisible => !_isProgressiveModeSelected && _twoStagePanel.Parent is not null;
    internal bool IsProgressivePanelVisible => _isProgressiveModeSelected && _progressivePanel.Parent is not null;
    internal bool IsBlackoutDetailsVisible => _blackoutDetailsExpanded;
    internal bool DisplayedSkipBlackoutWhenWindowOpen => _skipBlackoutWhenWindowOpenCheck.Checked;
    internal string DisplayedVersionText => _versionLabel.Text;
    internal string DisplayedDetectionHint => _monitorDetectionHintLabel.Text;

    public SettingsForm(DimmingController controller)
    {
        _controller = controller;
        _palette = ThemeManager.GetPalette(_controller.Settings.ThemeMode);

        _bodyFont = ThemeManager.CreateBodyFont(9.5f);
        _boldFont = ThemeManager.CreateBodyFont(9.5f, FontStyle.Bold);
        _titleFont = ThemeManager.CreateDisplayFont(13f, FontStyle.Bold);
        _smallFont = ThemeManager.CreateSmallFont(8.5f);
        _badgeFont = ThemeManager.CreateSmallFont(8.25f, FontStyle.Bold);
        _formIcon = TrayApplicationContext.CreateAppIcon();

        _toolTip = new ToolTip
        {
            AutoPopDelay = 14000,
            InitialDelay = 400,
            ReshowDelay = 150,
            ShowAlways = true
        };

        _feedbackTimer = new System.Windows.Forms.Timer { Interval = 2600 };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            if (!IsDisposed)
            {
                _feedbackIsPositive = false;
                _feedbackLabel.Text = "Changes save automatically";
                _feedbackLabel.ForeColor = _palette.TextSecondary;
            }
        };

        SuspendLayout();
        DoubleBuffered = true;
        Text = "DimMyOLED Settings";
        Icon = _formIcon;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = _palette.WindowBackground;
        ForeColor = _palette.TextPrimary;
        Font = _bodyFont;
        ClientSize = new Size(560, 480);

        _root = BuildUi();
        CancelButton = _closeBtn;
        ResumeLayout(performLayout: true);

        PopulateMonitors(_controller.Settings.PreferredMonitorId, _controller.Settings.PreferredMonitorSerial);
        LoadFromSettings(_controller.Settings);
        ApplyTheme(_palette);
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
        ThemeManager.ApplyWindowChrome(Handle, _palette);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitHeightToContent();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitHeightToContent();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == NativeMethods.WM_SETTINGCHANGE &&
            m.LParam != IntPtr.Zero &&
            string.Equals(Marshal.PtrToStringUni(m.LParam), "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase) &&
            _controller.Settings.ThemeMode == AppThemeMode.System &&
            !IsDisposed)
        {
            ThemePalette nextPalette = ThemeManager.GetPalette(AppThemeMode.System);
            if (nextPalette.IsDark != _palette.IsDark)
            {
                ApplyTheme(nextPalette);
            }
        }
    }

    private TableLayoutPanel BuildUi()
    {
        var root = new DoubleBufferedTableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(14, 10, 14, 12),
            BackColor = _palette.WindowBackground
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
        var heroCard = CreateCardPanel();
        var layout = CreateCardTable(columnCount: 2, rowCount: 7, DockStyle.Top);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 7; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var titleGroup = CreateCardTable(columnCount: 3, rowCount: 1, DockStyle.Fill);
        titleGroup.Margin = new Padding(0);
        titleGroup.Padding = new Padding(0);
        titleGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleGroup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        titleGroup.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _titleLabel = CreatePrimaryLabel("DimMyOLED", _titleFont, useMnemonic: false);
        _titleLabel.Anchor = AnchorStyles.Left;
        _titleLabel.Margin = new Padding(0, 0, 8, 0);

        _versionLabel = CreateSecondaryLabel(Program.AppVersion, _smallFont, useMnemonic: false);
        _versionLabel.Anchor = AnchorStyles.Left;
        _versionLabel.Margin = new Padding(0, 3, 10, 0);
        _versionLabel.AccessibleName = $"Version {Program.AppVersion}";

        _stateBadge = new FluentStatusPill
        {
            Text = "BRIGHT",
            Font = _badgeFont,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        };
        _themedControls.Add(_stateBadge);

        titleGroup.Controls.Add(_titleLabel, 0, 0);
        titleGroup.Controls.Add(_versionLabel, 1, 0);
        titleGroup.Controls.Add(_stateBadge, 2, 0);

        var rightHeaderTable = CreateCardTable(columnCount: 2, rowCount: 1, DockStyle.None);
        rightHeaderTable.Anchor = AnchorStyles.Right;
        rightHeaderTable.Margin = new Padding(0);
        rightHeaderTable.Padding = new Padding(0);
        rightHeaderTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rightHeaderTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rightHeaderTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _resumePauseBtn = CreateActionButton("&Resume Now", isAccent: true);
        _resumePauseBtn.Anchor = AnchorStyles.Right;
        _resumePauseBtn.Margin = new Padding(0, 0, 10, 0);
        _resumePauseBtn.Visible = false;
        _resumePauseBtn.AccessibleName = "Resume dimming now";
        _resumePauseBtn.Click += (_, _) =>
        {
            _controller.ResumeFromPause();
            ShowFeedback("Dimming resumed", isPositive: true);
        };
        SetTooltip("End the timed pause early and immediately resume automatic OLED dimming.", _resumePauseBtn);

        _enabledCheck = CreateToggleSwitch("&Dimming Enabled", switchOnRight: false);
        _enabledCheck.Font = _boldFont;
        _enabledCheck.Anchor = AnchorStyles.Right;
        _enabledCheck.Margin = new Padding(0);
        _enabledCheck.AccessibleName = "Dimming Enabled";
        _enabledCheck.AccessibleDescription = "Master toggle to enable or pause automatic OLED dimming";
        _enabledCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        SetTooltip(
            "Master switch for automatic OLED dimming. Turn off to keep the screen bright indefinitely without changing your schedule.",
            _enabledCheck);

        rightHeaderTable.Controls.Add(_resumePauseBtn, 0, 0);
        rightHeaderTable.Controls.Add(_enabledCheck, 1, 0);

        _statusBanner = CreateSecondaryLabel("Initializing...", _bodyFont, useMnemonic: false);
        _statusBanner.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _statusBanner.AutoSize = false;
        _statusBanner.AutoEllipsis = true;
        _statusBanner.TextAlign = ContentAlignment.MiddleLeft;
        _statusBanner.Margin = new Padding(0, 3, 0, 4);

        _inlineErrorLabel = new Label
        {
            Text = string.Empty,
            ForeColor = _palette.ErrorText,
            Font = _smallFont,
            AutoSize = true,
            UseMnemonic = false,
            Visible = false,
            Margin = new Padding(0, 0, 0, 4)
        };

        var heroDivider = CreateDivider(new Padding(0, 2, 0, 8));

        var monitorHeader = CreatePrimaryLabel("Target &OLED Display", _boldFont, useMnemonic: true);
        monitorHeader.Margin = new Padding(0, 0, 0, 4);

        var monitorRow = CreateCardTable(columnCount: 3, rowCount: 1, DockStyle.Top);
        _monitorRow = monitorRow;
        monitorRow.Margin = new Padding(0);
        monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        monitorRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _monitorCombo = new FluentComboBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
            Margin = new Padding(0, 1, 0, 1),
            AccessibleName = "Target OLED display",
            AccessibleDescription = "Select which monitor DimMyOLED protects"
        };
        _themedControls.Add(_monitorCombo);
        _monitorCombo.SelectedIndexChanged += (_, _) =>
        {
            ApplyChanges(deferDiskSave: false);
            if (!_suppressApply)
            {
                FitHeightToContent();
            }
        };
        SetTooltip(
            "Choose which display DimMyOLED protects. Auto-detect checks EDID/HDR metadata for OLED panels; manual selection pins a monitor by hardware ID and serial (surviving dock changes) and pauses if unplugged.",
            monitorHeader,
            _monitorCombo);

        _identifyBtn = CreateActionButton("&Identify", isAccent: false);
        _identifyBtn.Anchor = AnchorStyles.Right;
        _identifyBtn.Margin = new Padding(8, 0, 0, 0);
        _identifyBtn.AccessibleName = "Identify target monitor";
        _identifyBtn.AccessibleDescription = "Briefly displays an identification banner on the currently selected monitor";
        _identifyBtn.Click += (_, _) =>
        {
            _controller.IdentifyTargetMonitor();
            ShowFeedback("Identifying target display...", isPositive: true);
        };
        SetTooltip(
            "Briefly flash a non-intrusive banner on the targeted display so you can confirm which physical monitor will be dimmed.",
            _identifyBtn);

        _refreshMonitorsBtn = CreateActionButton("&Refresh", isAccent: false);
        _refreshMonitorsBtn.Anchor = AnchorStyles.Right;
        _refreshMonitorsBtn.Margin = new Padding(6, 0, 0, 0);
        _refreshMonitorsBtn.AccessibleName = "Refresh monitors";
        _refreshMonitorsBtn.AccessibleDescription = "Re-scan connected displays";
        _refreshMonitorsBtn.Click += (_, _) =>
        {
            _controller.RefreshMonitors();
            PopulateMonitors(_controller.Settings.PreferredMonitorId, _controller.Settings.PreferredMonitorSerial);
            LoadFromSettings(_controller.Settings);
            UpdateStatusBanner();
            FitHeightToContent();
            ShowFeedback("Display list refreshed", isPositive: true);
        };
        SetTooltip(
            "Re-scan connected displays after plugging in a monitor or changing dock/display settings.",
            _refreshMonitorsBtn);

        monitorRow.Controls.Add(_monitorCombo, 0, 0);
        monitorRow.Controls.Add(_identifyBtn, 1, 0);
        monitorRow.Controls.Add(_refreshMonitorsBtn, 2, 0);

        _monitorHintRow = CreateCardTable(columnCount: 2, rowCount: 1, DockStyle.Top);
        _monitorHintRow.Margin = new Padding(0, 4, 0, 0);
        _monitorHintRow.Padding = new Padding(0);
        _monitorHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _monitorHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _monitorHintRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _monitorDetectionHintLabel = CreateSecondaryLabel(string.Empty, _smallFont, useMnemonic: false);
        _monitorDetectionHintLabel.Anchor = AnchorStyles.Left;
        _monitorDetectionHintLabel.Margin = new Padding(0, 2, 8, 0);

        _copyDisplayInfoBtn = CreateActionButton("Copy &Info", isAccent: false);
        _copyDisplayInfoBtn.Anchor = AnchorStyles.Right;
        _copyDisplayInfoBtn.Margin = new Padding(0);
        _copyDisplayInfoBtn.AccessibleName = "Copy display diagnostics";
        _copyDisplayInfoBtn.AccessibleDescription = "Copies monitor detection and EDID summary to the clipboard";
        _copyDisplayInfoBtn.Click += (_, _) =>
        {
            try
            {
                string report = MonitorDetector.FormatDiagnosticsReport(
                    _controller.Monitors,
                    _controller.TargetResolution);
                Clipboard.SetText(report);
                ShowFeedback("Display info copied", isPositive: true);
            }
            catch
            {
                ShowFeedback("Could not access clipboard", isPositive: false);
            }
        };
        SetTooltip(
            "Copy display detection and EDID/HDR details to the clipboard (without serial numbers) for troubleshooting.",
            _copyDisplayInfoBtn);

        _monitorHintRow.Controls.Add(_monitorDetectionHintLabel, 0, 0);
        _monitorHintRow.Controls.Add(_copyDisplayInfoBtn, 1, 0);

        layout.Controls.Add(titleGroup, 0, 0);
        layout.Controls.Add(rightHeaderTable, 1, 0);
        layout.Controls.Add(_statusBanner, 0, 1);
        layout.SetColumnSpan(_statusBanner, 2);
        layout.Controls.Add(_inlineErrorLabel, 0, 2);
        layout.SetColumnSpan(_inlineErrorLabel, 2);
        layout.Controls.Add(heroDivider, 0, 3);
        layout.SetColumnSpan(heroDivider, 2);
        layout.Controls.Add(monitorHeader, 0, 4);
        layout.SetColumnSpan(monitorHeader, 2);
        layout.Controls.Add(monitorRow, 0, 5);
        layout.SetColumnSpan(monitorRow, 2);
        layout.Controls.Add(_monitorHintRow, 0, 6);
        layout.SetColumnSpan(_monitorHintRow, 2);

        heroCard.Controls.Add(layout);
        return heroCard;
    }

    private Control BuildScheduleCard()
    {
        var scheduleCard = CreateCardPanel();
        var layout = CreateCardTable(columnCount: 1, rowCount: 8, DockStyle.Top);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 8; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        // Row 0: Section header + Preview (3s)
        var headerRow = CreateTwoColumnRow(new Padding(0, 0, 0, 6));
        var sectionHeader = CreatePrimaryLabel("Dimming Schedule", _boldFont, useMnemonic: false);
        sectionHeader.Anchor = AnchorStyles.Left;
        sectionHeader.Margin = new Padding(0);

        _previewDimBtn = CreateActionButton("&Preview (3s)", isAccent: false);
        _previewDimBtn.Anchor = AnchorStyles.Right;
        _previewDimBtn.Margin = new Padding(8, 0, 0, 0);
        _previewDimBtn.AccessibleName = "Preview dimming for 3 seconds";
        _previewDimBtn.Click += (_, _) =>
        {
            if (_isProgressiveModeSelected)
            {
                if (_controller.CurrentPreviewMode == PreviewMode.ProgressiveRamp)
                {
                    _controller.CancelPreview();
                    ShowFeedback("Preview stopped", isPositive: false);
                }
                else
                {
                    _controller.TriggerPreview(PreviewMode.ProgressiveRamp, 3.0);
                    ShowFeedback("Previewing progressive ramp to full blackout (3s)...", isPositive: true);
                }
            }
            else if (_controller.CurrentPreviewMode == PreviewMode.NormalDim)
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
        SetTooltip(
            "Temporarily preview Normal Dim Opacity on the target display for 3 seconds (click again to stop early).",
            _previewDimBtn);

        headerRow.Controls.Add(sectionHeader, 0, 0);
        headerRow.Controls.Add(_previewDimBtn, 1, 0);

        // Row 1: Dimming Mode selector
        var modeRow = CreateCardTable(columnCount: 2, rowCount: 1, DockStyle.Top);
        _modeRow = modeRow;
        modeRow.Margin = new Padding(0, 0, 0, 8);
        modeRow.Padding = new Padding(0);
        modeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        modeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        modeRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var modeLabel = CreatePrimaryLabel("Dimming &Mode:", _bodyFont, useMnemonic: true);
        modeLabel.Anchor = AnchorStyles.Left;
        modeLabel.Margin = new Padding(0, 0, 10, 0);

        _dimmingModeCombo = new FluentComboBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
            Margin = new Padding(0, 1, 0, 1),
            AccessibleName = "Dimming Mode",
            AccessibleDescription = "Choose between Two-Stage dimming and Progressive Dimming to Full Blackout"
        };
        _themedControls.Add(_dimmingModeCombo);
        _dimmingModeCombo.Items.Add("Two-Stage (Normal Dim → Deep-Blackout)");
        _dimmingModeCombo.Items.Add("Progressive Dimming (0% → Full Blackout)");
        _dimmingModeCombo.SelectedIndexChanged += (_, _) =>
        {
            UpdateModePanelsVisibility();
            UpdatePreviewButtons();
            ApplyChanges(deferDiskSave: false);
            FitHeightToContent();
        };
        SetTooltip(
            "Two-Stage dims first to a readable level (Normal Dim), then drops to near-black after extended idle. Progressive skips the fixed step and continuously darkens from 0% to 100% blackout.",
            modeLabel,
            _dimmingModeCombo);

        modeRow.Controls.Add(modeLabel, 0, 0);
        modeRow.Controls.Add(_dimmingModeCombo, 1, 0);

        // Row 2 & 3: Linger Delay (shared by both modes)
        var lingerHeaderRow = CreateTwoColumnRow(new Padding(0, 2, 0, 0));
        var lingerTitle = CreatePrimaryLabel("Linger Delay Before Dimming (0.2s – 60.0s)", _bodyFont, useMnemonic: false);
        lingerTitle.Anchor = AnchorStyles.Left;
        lingerTitle.Margin = new Padding(0);

        _lingerValueLabel = CreateAccentLabel("1.5s", _boldFont);
        _lingerValueLabel.Anchor = AnchorStyles.Right;
        _lingerValueLabel.Margin = new Padding(8, 0, 0, 0);

        lingerHeaderRow.Controls.Add(lingerTitle, 0, 0);
        lingerHeaderRow.Controls.Add(_lingerValueLabel, 1, 0);

        _lingerTrack = CreateSlider(2, 600, 50, "Linger Delay Before Dimming", "1.5 seconds");
        _lingerTrack.Step = 10;
        _lingerTrack.SmallChange = 10;
        _lingerTrack.ValueChanged += (_, _) =>
        {
            double seconds = _lingerTrack.Value / 10.0;
            _lingerValueLabel.Text = FormatSeconds(seconds);
            _lingerTrack.AccessibleDescription = FormatSecondsAccessible(seconds);
            UpdateProgressiveHintText();
            ApplyChanges(deferDiskSave: true);
        };
        _lingerTrack.MouseUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _lingerTrack.KeyUp += (_, _) => ApplyChanges(deferDiskSave: false);
        SetTooltip(
            "Grace period after your cursor leaves the OLED (and no wake rule holds it bright) before dimming begins. Prevents flickering when briefly crossing screens.",
            lingerTitle,
            _lingerValueLabel,
            _lingerTrack);

        // Row 4: Divider
        var divider = CreateDivider(new Padding(0, 4, 0, 8));

        // Row 5: Two-Stage Mode Panel
        _twoStagePanel = CreateCardTable(columnCount: 1, rowCount: 5, DockStyle.Top);
        _twoStagePanel.Margin = new Padding(0);
        _twoStagePanel.Padding = new Padding(0);
        _twoStagePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++)
        {
            _twoStagePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        // Two-Stage Row 0 & 1: Normal Dim Opacity
        var normalDimHeaderRow = CreateTwoColumnRow(new Padding(0));
        var normalDimTitle = CreatePrimaryLabel("Normal Dim Opacity (10% – 95%)", _bodyFont, useMnemonic: false);
        normalDimTitle.Anchor = AnchorStyles.Left;
        normalDimTitle.Margin = new Padding(0);

        _normalDimValueLabel = CreateAccentLabel("70%", _boldFont);
        _normalDimValueLabel.Anchor = AnchorStyles.Right;
        _normalDimValueLabel.Margin = new Padding(8, 0, 0, 0);

        normalDimHeaderRow.Controls.Add(normalDimTitle, 0, 0);
        normalDimHeaderRow.Controls.Add(_normalDimValueLabel, 1, 0);

        _normalDimTrack = CreateSlider(10, 95, 5, "Normal Dim Opacity", "70 percent");
        _normalDimTrack.ValueChanged += (_, _) =>
        {
            _normalDimValueLabel.Text = $"{_normalDimTrack.Value}%";
            _normalDimTrack.AccessibleDescription = $"{_normalDimTrack.Value} percent";
            ApplyChanges(deferDiskSave: true);
        };
        _normalDimTrack.MouseUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _normalDimTrack.KeyUp += (_, _) => ApplyChanges(deferDiskSave: false);
        SetTooltip(
            "Overlay darkness in Stage 1 (higher % = darker; 70% keeps text readable while cutting OLED wear). Software overlay only — everything underneath stays click-through.",
            normalDimTitle,
            _normalDimValueLabel,
            _normalDimTrack);

        // Two-Stage Row 2: Divider before Deep-Blackout
        var blackoutDivider = CreateDivider(new Padding(0, 4, 0, 8));

        // Two-Stage Row 3: Deep-Blackout header row
        var blackoutHeaderRow = CreateCardTable(columnCount: 4, rowCount: 1, DockStyle.Top);
        blackoutHeaderRow.Margin = new Padding(0, 0, 0, 2);
        blackoutHeaderRow.Padding = new Padding(0);
        blackoutHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        blackoutHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        blackoutHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        blackoutHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        blackoutHeaderRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _blackoutCheck = CreateToggleSwitch("&Deep-Blackout", switchOnRight: false);
        _blackoutCheck.Font = _boldFont;
        _blackoutCheck.Anchor = AnchorStyles.Left;
        _blackoutCheck.Margin = new Padding(0, 0, 8, 0);
        _blackoutCheck.AccessibleName = "Deep-Blackout";
        _blackoutCheck.AccessibleDescription = "Deepens dimming after extended inactivity on the OLED monitor";
        _blackoutCheck.CheckedChanged += (_, _) =>
        {
            UpdateBlackoutControlsEnabled();
            ApplyChanges(deferDiskSave: false);
            FitHeightToContent();
        };
        SetTooltip(
            "Stage 2 protection: automatically drops from Normal Dim to near-black (or 100% pixel-off) after extended inactivity for maximum burn-in prevention.",
            _blackoutCheck);

        _blackoutTimeoutLabel = new Label
        {
            Text = "After (min):",
            ForeColor = _palette.TextPrimary,
            AutoSize = true,
            UseMnemonic = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 0, 6, 0)
        };
        _blackoutTimeoutNumeric = new FluentNumericUpDown
        {
            Minimum = 1,
            Maximum = 60,
            Value = 3,
            Width = 62,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 0, 8, 0),
            AccessibleName = "Deep-blackout timeout in minutes",
            AccessibleDescription = "3 minutes after leaving the OLED display"
        };
        _themedControls.Add(_blackoutTimeoutNumeric);
        _blackoutTimeoutNumeric.ValueChanged += (_, _) =>
        {
            _blackoutTimeoutNumeric.AccessibleDescription = $"{(int)_blackoutTimeoutNumeric.Value} minutes after leaving the OLED display";
            ApplyChanges(deferDiskSave: false);
        };
        SetTooltip(
            "Minutes before Stage 2 Deep-Blackout begins. Counts from leaving the OLED — or from when the last open window on it is closed/minimized if the window guard below is enabled.",
            _blackoutTimeoutLabel,
            _blackoutTimeoutNumeric);

        _previewBlackoutBtn = CreateActionButton("Test (&3s)", isAccent: false);
        _previewBlackoutBtn.Anchor = AnchorStyles.Right;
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
        SetTooltip(
            "Safely test Deep-Blackout opacity on the target display for 3 seconds to see how dark it looks before leaving it unattended.",
            _previewBlackoutBtn);

        blackoutHeaderRow.Controls.Add(_blackoutCheck, 0, 0);
        blackoutHeaderRow.Controls.Add(_blackoutTimeoutLabel, 1, 0);
        blackoutHeaderRow.Controls.Add(_blackoutTimeoutNumeric, 2, 0);
        blackoutHeaderRow.Controls.Add(_previewBlackoutBtn, 3, 0);

        // Two-Stage Row 4: Deep-Blackout Details
        _blackoutDetailsPanel = CreateCardTable(columnCount: 2, rowCount: 3, DockStyle.Top);
        _blackoutDetailsPanel.Margin = new Padding(0, 4, 0, 0);
        _blackoutDetailsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _blackoutDetailsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 3; i++)
        {
            _blackoutDetailsPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        _blackoutOpacityTitle = new Label
        {
            Text = "Deep-Blackout Opacity (80% – 100%)",
            ForeColor = _palette.TextPrimary,
            AutoSize = true,
            UseMnemonic = false,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        };
        _blackoutOpacityValueLabel = new Label
        {
            Text = "98%",
            ForeColor = _palette.AccentText,
            Font = _boldFont,
            AutoSize = true,
            UseMnemonic = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(8, 0, 0, 0)
        };
        _blackoutOpacityTrack = CreateSlider(80, 100, 5, "Deep-Blackout Opacity", "98 percent");
        _blackoutOpacityTrack.ValueChanged += (_, _) =>
        {
            _blackoutOpacityValueLabel.Text = $"{_blackoutOpacityTrack.Value}%";
            _blackoutOpacityTrack.AccessibleDescription = $"{_blackoutOpacityTrack.Value} percent";
            ApplyChanges(deferDiskSave: true);
        };
        _blackoutOpacityTrack.MouseUp += (_, _) => ApplyChanges(deferDiskSave: false);
        _blackoutOpacityTrack.KeyUp += (_, _) => ApplyChanges(deferDiskSave: false);
        SetTooltip(
            "Overlay darkness during Stage 2 Deep-Blackout. 98% keeps faint silhouettes visible so you know the screen is on; 100% turns OLED pixels completely off until woken.",
            _blackoutOpacityTitle,
            _blackoutOpacityValueLabel,
            _blackoutOpacityTrack);

        _blackoutHintLabel = new Label
        {
            Text = "Countdown starts once the OLED has no open windows; move cursor or Alt+Tab to wake.",
            ForeColor = _palette.TextSecondary,
            Font = _smallFont,
            AutoSize = true,
            UseMnemonic = false,
            Margin = new Padding(0, 2, 0, 0)
        };

        _blackoutDetailsPanel.Controls.Add(_blackoutOpacityTitle, 0, 0);
        _blackoutDetailsPanel.Controls.Add(_blackoutOpacityValueLabel, 1, 0);
        _blackoutDetailsPanel.Controls.Add(_blackoutOpacityTrack, 0, 1);
        _blackoutDetailsPanel.SetColumnSpan(_blackoutOpacityTrack, 2);
        _blackoutDetailsPanel.Controls.Add(_blackoutHintLabel, 0, 2);
        _blackoutDetailsPanel.SetColumnSpan(_blackoutHintLabel, 2);

        _skipBlackoutWhenWindowOpenCheck = CreateToggleSwitch("Don't &black out while a window is open", switchOnRight: true);
        _skipBlackoutWhenWindowOpenCheck.Dock = DockStyle.Top;
        _skipBlackoutWhenWindowOpenCheck.Margin = new Padding(0, 4, 0, 0);
        _skipBlackoutWhenWindowOpenCheck.AccessibleName = "Don't black out while a window is open";
        _skipBlackoutWhenWindowOpenCheck.AccessibleDescription = "Cap dimming at Normal Dim whenever an open window is on the OLED display";
        _skipBlackoutWhenWindowOpenCheck.CheckedChanged += (_, _) =>
        {
            UpdateBlackoutHintText();
            UpdateProgressiveHintText();
            ApplyChanges(deferDiskSave: false);
            FitHeightToContent();
        };
        SetTooltip(
            "Prevents full blackout while any open window sits on the OLED (useful for chat, docs, or dashboards). Caps dimming at Normal Dim Opacity until the last window is closed, minimized, or moved away.",
            _skipBlackoutWhenWindowOpenCheck);

        _twoStagePanel.Controls.Add(normalDimHeaderRow, 0, 0);
        _twoStagePanel.Controls.Add(_normalDimTrack, 0, 1);
        _twoStagePanel.Controls.Add(blackoutDivider, 0, 2);
        _twoStagePanel.Controls.Add(blackoutHeaderRow, 0, 3);
        _twoStagePanel.Controls.Add(_blackoutDetailsPanel, 0, 4);

        // Row 6: Progressive Dimming Mode Panel
        _progressivePanel = CreateCardTable(columnCount: 1, rowCount: 2, DockStyle.Top);
        _progressivePanel.Margin = new Padding(0);
        _progressivePanel.Padding = new Padding(0);
        _progressivePanel.Visible = false;
        _progressivePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _progressivePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _progressivePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var progressiveDurationRow = CreateCardTable(columnCount: 5, rowCount: 1, DockStyle.Top);
        progressiveDurationRow.Margin = new Padding(0, 0, 0, 4);
        progressiveDurationRow.Padding = new Padding(0);
        progressiveDurationRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        progressiveDurationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        progressiveDurationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        progressiveDurationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        progressiveDurationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        progressiveDurationRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var progressiveDurationLabel = CreatePrimaryLabel("Time to Full Blackout (100%)", _boldFont, useMnemonic: false);
        progressiveDurationLabel.Anchor = AnchorStyles.Left;
        progressiveDurationLabel.Margin = new Padding(0);

        _progressiveMinNumeric = new FluentNumericUpDown
        {
            Minimum = 0,
            Maximum = 60,
            Value = 3,
            Width = 58,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(8, 0, 4, 0),
            AccessibleName = "Progressive blackout minutes",
            AccessibleDescription = "Minutes component of progressive dimming duration"
        };
        _themedControls.Add(_progressiveMinNumeric);

        var minUnitLabel = CreateSecondaryLabel("min", _bodyFont, useMnemonic: false);
        minUnitLabel.Anchor = AnchorStyles.Left;
        minUnitLabel.Margin = new Padding(0, 0, 8, 0);

        _progressiveSecNumeric = new FluentNumericUpDown
        {
            Minimum = 0,
            Maximum = 59,
            Value = 0,
            Width = 58,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 0, 4, 0),
            AccessibleName = "Progressive blackout seconds",
            AccessibleDescription = "Seconds component of progressive dimming duration"
        };
        _themedControls.Add(_progressiveSecNumeric);

        var secUnitLabel = CreateSecondaryLabel("sec", _bodyFont, useMnemonic: false);
        secUnitLabel.Anchor = AnchorStyles.Left;
        secUnitLabel.Margin = new Padding(0);

        _progressiveMinNumeric.ValueChanged += (_, _) => OnProgressiveDurationChanged();
        _progressiveSecNumeric.ValueChanged += (_, _) => OnProgressiveDurationChanged();
        SetTooltip(
            "Total ramp time (5s – 60m) to smoothly fade from 0% to 100% pixel-off blackout after the Linger Delay finishes.",
            progressiveDurationLabel,
            _progressiveMinNumeric,
            minUnitLabel,
            _progressiveSecNumeric,
            secUnitLabel);

        progressiveDurationRow.Controls.Add(progressiveDurationLabel, 0, 0);
        progressiveDurationRow.Controls.Add(_progressiveMinNumeric, 1, 0);
        progressiveDurationRow.Controls.Add(minUnitLabel, 2, 0);
        progressiveDurationRow.Controls.Add(_progressiveSecNumeric, 3, 0);
        progressiveDurationRow.Controls.Add(secUnitLabel, 4, 0);

        _progressiveHintLabel = CreateSecondaryLabel(
            "Smoothly dims from 0% to 100% full black over 3m after the 1.5s linger delay. Move cursor or Alt+Tab to wake.",
            _smallFont,
            useMnemonic: false);
        _progressiveHintLabel.Margin = new Padding(0, 2, 0, 0);

        _progressivePanel.Controls.Add(progressiveDurationRow, 0, 0);
        _progressivePanel.Controls.Add(_progressiveHintLabel, 0, 1);

        layout.Controls.Add(headerRow, 0, 0);
        layout.Controls.Add(modeRow, 0, 1);
        layout.Controls.Add(lingerHeaderRow, 0, 2);
        layout.Controls.Add(_lingerTrack, 0, 3);
        layout.Controls.Add(divider, 0, 4);
        layout.Controls.Add(_twoStagePanel, 0, 5);
        layout.Controls.Add(_progressivePanel, 0, 6);
        layout.Controls.Add(_skipBlackoutWhenWindowOpenCheck, 0, 7);

        scheduleCard.Controls.Add(layout);
        return scheduleCard;
    }

    private Control BuildBehaviorCard()
    {
        var behaviorCard = CreateCardPanel();
        var layout = CreateCardTable(columnCount: 1, rowCount: 8, DockStyle.Top);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 8; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var header = CreatePrimaryLabel("Behavior & Startup", _boldFont, useMnemonic: false);
        header.Margin = new Padding(0, 0, 0, 4);

        _keyboardWakeCheck = CreateToggleSwitch("Smart &Keyboard Focus Wake (Alt+Tab to OLED screen)", switchOnRight: true);
        _fullscreenBypassCheck = CreateToggleSwitch("&Fullscreen / Video Bypass on OLED screen", switchOnRight: true);
        _taskbarCutoutCheck = CreateToggleSwitch("Keep &Taskbar Undimmed", switchOnRight: true);
        _startWithWindowsCheck = CreateToggleSwitch("Start with &Windows (minimized to tray)", switchOnRight: true);

        _keyboardWakeCheck.Dock = DockStyle.Top;
        _fullscreenBypassCheck.Dock = DockStyle.Top;
        _taskbarCutoutCheck.Dock = DockStyle.Top;
        _startWithWindowsCheck.Dock = DockStyle.Top;

        _keyboardWakeCheck.AccessibleName = "Smart Keyboard Focus Wake";
        _fullscreenBypassCheck.AccessibleName = "Fullscreen and Video Bypass";
        _taskbarCutoutCheck.AccessibleName = "Keep Taskbar Undimmed";
        _startWithWindowsCheck.AccessibleName = "Start with Windows minimized to tray";

        _keyboardWakeCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _fullscreenBypassCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _taskbarCutoutCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);
        _startWithWindowsCheck.CheckedChanged += (_, _) => ApplyChanges(deferDiskSave: false);

        SetTooltip(
            "Keeps the OLED bright when you Alt+Tab or switch focus to a window on it while your cursor is elsewhere. Releases once focus leaves or you move the mouse (>15px) on another screen.",
            _keyboardWakeCheck);
        SetTooltip(
            "Suspends dimming while a true fullscreen video, game, or F11 app covers the OLED. Standard maximized windows with titlebars still dim normally to protect static apps.",
            _fullscreenBypassCheck);
        SetTooltip(
            "Excludes the Windows taskbar strip from the overlay so the clock, tray, and open apps stay bright. Leave off for full edge-to-edge burn-in protection over static taskbar icons.",
            _taskbarCutoutCheck);
        SetTooltip(
            "Automatically launches DimMyOLED minimized in the system tray when you sign in to Windows.",
            _startWithWindowsCheck);

        var themeDivider = CreateDivider(new Padding(0, 6, 0, 8));

        var themeRow = CreateTwoColumnRow(new Padding(0));
        var themeLabel = CreatePrimaryLabel("App &Theme", _bodyFont, useMnemonic: true);
        themeLabel.Anchor = AnchorStyles.Left;
        themeLabel.Margin = new Padding(0, 0, 10, 0);

        _themeSelector = new FluentSegmentedControl("System", "Light", "Dark")
        {
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0),
            AccessibleName = "App Theme",
            AccessibleDescription = "Choose System, Light, or Dark appearance"
        };
        _themedControls.Add(_themeSelector);
        _themeSelector.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressApply)
            {
                return;
            }
            ApplyTheme(ThemeManager.GetPalette(DisplayedThemeMode));
            ApplyChanges(deferDiskSave: false);
        };
        SetTooltip(
            "Match your Windows Light/Dark app theme automatically, or pin Light or Dark mode for Settings and the tray menu.",
            themeLabel,
            _themeSelector);

        themeRow.Controls.Add(themeLabel, 0, 0);
        themeRow.Controls.Add(_themeSelector, 1, 0);

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_keyboardWakeCheck, 0, 1);
        layout.Controls.Add(_fullscreenBypassCheck, 0, 2);
        layout.Controls.Add(_taskbarCutoutCheck, 0, 3);
        layout.Controls.Add(_startWithWindowsCheck, 0, 4);
        layout.Controls.Add(themeDivider, 0, 5);
        layout.Controls.Add(themeRow, 0, 6);

        behaviorCard.Controls.Add(layout);
        return behaviorCard;
    }

    private Control BuildFooterBar()
    {
        var footer = new DoubleBufferedTableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 3,
            RowCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 2, 0, 0),
            BackColor = _palette.WindowBackground
        };
        _footerPanel = footer;
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _feedbackLabel = new Label
        {
            Text = "Changes save automatically",
            Font = _smallFont,
            ForeColor = _palette.TextSecondary,
            AutoSize = true,
            UseMnemonic = false,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(2, 0, 8, 0)
        };

        _resetBtn = CreateActionButton("R&eset Defaults", isAccent: false);
        _resetBtn.Anchor = AnchorStyles.Right;
        _resetBtn.Margin = new Padding(0, 0, 8, 0);
        _resetBtn.AccessibleName = "Reset settings to defaults";
        _resetBtn.Click += (_, _) =>
        {
            AppSettings defaults = AppSettings.CreateDefaults();
            _controller.UpdateSettings(defaults, out string? errorMessage, persist: true, deferDiskSave: false);
            PopulateMonitors(_controller.Settings.PreferredMonitorId, _controller.Settings.PreferredMonitorSerial);
            LoadFromSettings(_controller.Settings);
            ApplyTheme(ThemeManager.GetPalette(_controller.Settings.ThemeMode));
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
        _toolTip.SetToolTip(_resetBtn, "Restore all dimming timings, toggles, theme, and monitor preference to factory defaults.");

        _closeBtn = CreateActionButton("&Close", isAccent: false);
        _closeBtn.Anchor = AnchorStyles.Right;
        _closeBtn.Margin = new Padding(0);
        _closeBtn.AccessibleName = "Close Settings";
        _closeBtn.Click += (_, _) => Close();
        _toolTip.SetToolTip(_closeBtn, "Close Settings (Esc). DimMyOLED keeps running in the system tray.");

        footer.Controls.Add(_feedbackLabel, 0, 0);
        footer.Controls.Add(_resetBtn, 1, 0);
        footer.Controls.Add(_closeBtn, 2, 0);
        return footer;
    }

    private DoubleBufferedTableLayoutPanel CreateCardTable(int columnCount, int rowCount, DockStyle dock)
    {
        var panel = new DoubleBufferedTableLayoutPanel
        {
            Dock = dock,
            ColumnCount = columnCount,
            RowCount = rowCount,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = _palette.CardSurface
        };
        _cardTablePanels.Add(panel);
        return panel;
    }

    private TableLayoutPanel CreateTwoColumnRow(Padding margin)
    {
        var row = CreateCardTable(columnCount: 2, rowCount: 1, DockStyle.Top);
        row.Margin = margin;
        row.Padding = new Padding(0);
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return row;
    }

    private Label CreatePrimaryLabel(string text, Font font, bool useMnemonic)
    {
        var label = new Label
        {
            Text = text,
            Font = font,
            ForeColor = _palette.TextPrimary,
            AutoSize = true,
            UseMnemonic = useMnemonic
        };
        _primaryLabels.Add(label);
        return label;
    }

    private Label CreateSecondaryLabel(string text, Font font, bool useMnemonic)
    {
        var label = new Label
        {
            Text = text,
            Font = font,
            ForeColor = _palette.TextSecondary,
            AutoSize = true,
            UseMnemonic = useMnemonic
        };
        _secondaryLabels.Add(label);
        return label;
    }

    private Label CreateAccentLabel(string text, Font font)
    {
        var label = new Label
        {
            Text = text,
            Font = font,
            ForeColor = _palette.AccentText,
            AutoSize = true,
            UseMnemonic = false
        };
        _accentLabels.Add(label);
        return label;
    }

    private FluentCardPanel CreateCardPanel()
    {
        var card = new FluentCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 11, 14, 11),
            Margin = new Padding(0, 0, 0, 10),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        _themedControls.Add(card);
        return card;
    }

    private FluentDivider CreateDivider(Padding margin)
    {
        var divider = new FluentDivider
        {
            Margin = margin
        };
        _themedControls.Add(divider);
        return divider;
    }

    private FluentSlider CreateSlider(int min, int max, int tickFrequency, string accessibleName, string initialDescription)
    {
        var slider = new FluentSlider
        {
            Minimum = min,
            Maximum = max,
            SmallChange = 1,
            LargeChange = Math.Max(2, tickFrequency),
            Dock = DockStyle.Top,
            Height = LogicalToDeviceUnits(26),
            Margin = new Padding(0, 0, 0, 2),
            AccessibleName = accessibleName,
            AccessibleDescription = initialDescription
        };
        _themedControls.Add(slider);
        return slider;
    }

    private FluentToggleSwitch CreateToggleSwitch(string text, bool switchOnRight)
    {
        var toggle = new FluentToggleSwitch
        {
            Text = text,
            SwitchOnRight = switchOnRight,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 2)
        };
        _themedControls.Add(toggle);
        return toggle;
    }

    private FluentButton CreateActionButton(string text, bool isAccent)
    {
        var btn = new FluentButton
        {
            Text = text,
            IsAccent = isAccent,
            Margin = new Padding(0)
        };
        _themedControls.Add(btn);
        return btn;
    }

    private void ApplyTheme(ThemePalette palette)
    {
        _palette = palette;
        BackColor = palette.WindowBackground;
        ForeColor = palette.TextPrimary;
        _root.BackColor = palette.WindowBackground;
        _footerPanel.BackColor = palette.WindowBackground;

        foreach (TableLayoutPanel panel in _cardTablePanels)
        {
            panel.BackColor = palette.CardSurface;
        }

        if (IsHandleCreated)
        {
            ThemeManager.ApplyWindowChrome(Handle, palette);
        }

        foreach (IFluentThemed themed in _themedControls)
        {
            themed.ApplyTheme(palette);
        }

        foreach (Label label in _primaryLabels)
        {
            label.ForeColor = palette.TextPrimary;
        }

        foreach (Label label in _secondaryLabels)
        {
            label.ForeColor = palette.TextSecondary;
        }

        foreach (Label label in _accentLabels)
        {
            label.ForeColor = palette.AccentText;
        }

        _inlineErrorLabel.ForeColor = palette.ErrorText;
        _feedbackLabel.ForeColor = _feedbackTimer.Enabled && _feedbackIsPositive
            ? palette.AccentText
            : palette.TextSecondary;

        UpdateBlackoutControlsEnabled();
        UpdateStatusBanner();
        Invalidate(invalidateChildren: true);
    }

    private static string FormatSeconds(double seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds:0.#}s");

    private static string FormatSecondsAccessible(double seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds:0.#} seconds");

    private void PopulateMonitors(string? preferredMonitorId = null, string? preferredMonitorSerial = null)
    {
        var items = new List<string> { "Auto-detect OLED display" };
        var values = new List<(string? Id, string? Serial)> { (null, null) };

        var labelCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (MonitorInfo m in _controller.Monitors)
        {
            string key = $"{m.ShortName}|{m.HardwareId}";
            labelCounts[key] = labelCounts.GetValueOrDefault(key) + 1;
        }

        foreach (MonitorInfo m in _controller.Monitors)
        {
            string key = $"{m.ShortName}|{m.HardwareId}";
            string label = labelCounts[key] > 1
                ? $"{m.DisplayLabel} · {m.ShortDeviceLabel}"
                : m.DisplayLabel;
            items.Add(label);
            string? serial = string.IsNullOrWhiteSpace(m.EdidSerial) ? null : m.EdidSerial;
            values.Add((m.SelectionId, serial));
        }

        if (!string.IsNullOrWhiteSpace(preferredMonitorId))
        {
            int matchIdx = MonitorDetector.FindMatchingMonitorIndex(
                preferredMonitorId,
                preferredMonitorSerial,
                _controller.Monitors);

            if (matchIdx < 0)
            {
                string tag = MonitorDetector.ExtractDisplayIdTag(preferredMonitorId);
                items.Add($"Saved display [{tag}] (Disconnected)");
                values.Add((preferredMonitorId, preferredMonitorSerial));
            }
        }

        if (AreMonitorListsEqual(items, values))
        {
            return;
        }

        _suppressApply = true;
        try
        {
            _monitorCombo.BeginUpdate();
            try
            {
                _monitorCombo.Items.Clear();
                _monitorValues.Clear();
                foreach (string item in items)
                {
                    _monitorCombo.Items.Add(item);
                }
                _monitorValues.AddRange(values);
            }
            finally
            {
                _monitorCombo.EndUpdate();
            }
        }
        finally
        {
            _suppressApply = false;
        }
    }

    private bool AreMonitorListsEqual(List<string> items, List<(string? Id, string? Serial)> values)
    {
        if (_monitorCombo.Items.Count != items.Count || _monitorValues.Count != values.Count)
        {
            return false;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (!string.Equals(_monitorCombo.Items[i] as string, items[i], StringComparison.Ordinal))
            {
                return false;
            }
            if (!string.Equals(_monitorValues[i].Id, values[i].Id, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_monitorValues[i].Serial, values[i].Serial, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private void LoadFromSettings(AppSettings s)
    {
        _suppressApply = true;
        try
        {
            _enabledCheck.Checked = s.Enabled;
            int targetModeIdx = s.DimmingMode == DimmingMode.ProgressiveBlackout ? 1 : 0;
            if (_dimmingModeCombo.SelectedIndex != targetModeIdx)
            {
                _dimmingModeCombo.SelectedIndex = targetModeIdx;
            }

            _normalDimTrack.Value = Math.Clamp(s.NormalDimPercent, 10, 95);
            _normalDimValueLabel.Text = $"{_normalDimTrack.Value}%";
            _normalDimTrack.AccessibleDescription = $"{_normalDimTrack.Value} percent";

            int lingerTenths = Math.Clamp((int)Math.Round(s.LingerDelaySeconds * 10.0), 2, 600);
            _lingerTrack.Value = lingerTenths;
            double lingerSeconds = lingerTenths / 10.0;
            _lingerValueLabel.Text = FormatSeconds(lingerSeconds);
            _lingerTrack.AccessibleDescription = FormatSecondsAccessible(lingerSeconds);

            int progressiveSeconds = Math.Clamp(s.ProgressiveDurationSeconds, 5, 3600);
            _progressiveMinNumeric.Value = progressiveSeconds / 60;
            _progressiveSecNumeric.Value = progressiveSeconds % 60;
            _progressiveMinNumeric.AccessibleDescription = $"{(int)_progressiveMinNumeric.Value} minutes";
            _progressiveSecNumeric.AccessibleDescription = $"{(int)_progressiveSecNumeric.Value} seconds";

            _blackoutCheck.Checked = s.DeepBlackoutEnabled;
            _blackoutOpacityTrack.Value = Math.Clamp(s.DeepBlackoutPercent, 80, 100);
            _blackoutOpacityValueLabel.Text = $"{_blackoutOpacityTrack.Value}%";
            _blackoutOpacityTrack.AccessibleDescription = $"{_blackoutOpacityTrack.Value} percent";
            _blackoutTimeoutNumeric.Value = Math.Clamp(s.DeepBlackoutTimeoutMinutes, 1, 60);
            _blackoutTimeoutNumeric.AccessibleDescription = $"{(int)_blackoutTimeoutNumeric.Value} minutes after leaving the OLED display";
            _skipBlackoutWhenWindowOpenCheck.Checked = s.SkipBlackoutWhenWindowOpen;

            _keyboardWakeCheck.Checked = s.SmartKeyboardWakeEnabled;
            _fullscreenBypassCheck.Checked = s.FullscreenBypassEnabled;
            _taskbarCutoutCheck.Checked = s.TaskbarCutoutEnabled;
            _startWithWindowsCheck.Checked = s.StartWithWindows;

            _themeSelector.SelectedIndex = s.ThemeMode switch
            {
                AppThemeMode.Light => 1,
                AppThemeMode.Dark => 2,
                _ => 0
            };

            int selectedIdx = 0;
            if (!string.IsNullOrWhiteSpace(s.PreferredMonitorId))
            {
                int matchIdx = MonitorDetector.FindMatchingMonitorIndex(
                    s.PreferredMonitorId,
                    s.PreferredMonitorSerial,
                    _controller.Monitors);
                if (matchIdx >= 0)
                {
                    selectedIdx = matchIdx + 1;
                }
                else if (_monitorValues.Count > _controller.Monitors.Count + 1)
                {
                    selectedIdx = _monitorValues.Count - 1;
                }
            }
            if (_monitorCombo.SelectedIndex != selectedIdx)
            {
                _monitorCombo.SelectedIndex = selectedIdx;
            }

            UpdateModePanelsVisibility();
            UpdateProgressiveHintText();
            UpdateBlackoutControlsEnabled();
            UpdatePreviewButtons();
            UpdateDetectionHint();
        }
        finally
        {
            _suppressApply = false;
        }
    }

    private void SetTooltip(string text, params Control[] controls)
    {
        foreach (Control control in controls)
        {
            if (!string.Equals(_toolTip.GetToolTip(control), text, StringComparison.Ordinal))
            {
                _toolTip.SetToolTip(control, text);
            }

            if (control is NumericUpDown)
            {
                foreach (Control child in control.Controls)
                {
                    if (!string.Equals(_toolTip.GetToolTip(child), text, StringComparison.Ordinal))
                    {
                        _toolTip.SetToolTip(child, text);
                    }
                }
            }
        }
    }

    private void UpdateModePanelsVisibility()
    {
        bool progressive = _dimmingModeCombo.SelectedIndex == 1;
        _isProgressiveModeSelected = progressive;
        _twoStagePanel.Visible = !progressive;
        _progressivePanel.Visible = progressive;
        if (progressive)
        {
            UpdateProgressiveHintText();
        }
        UpdateSkipBlackoutToggleVisibility();
        SetTooltip(
            progressive
                ? "Preview the smooth ramp from 0% to 100% full blackout compressed into 3 seconds (click again to stop early)."
                : "Temporarily preview Normal Dim Opacity on the target display for 3 seconds (click again to stop early).",
            _previewDimBtn);
    }

    private void UpdateSkipBlackoutToggleVisibility()
    {
        bool show = _isProgressiveModeSelected || _blackoutCheck.Checked;
        _skipBlackoutWhenWindowOpenCheck.Visible = show;
        _skipBlackoutWhenWindowOpenCheck.Enabled = show;
        _skipBlackoutWhenWindowOpenCheck.ForeColor = show ? _palette.TextPrimary : _palette.TextDisabled;
    }

    private void OnProgressiveDurationChanged()
    {
        if (_suppressApply)
        {
            return;
        }

        _suppressApply = true;
        try
        {
            int mins = (int)_progressiveMinNumeric.Value;
            int secs = (int)_progressiveSecNumeric.Value;
            if (mins == 60 && secs > 0)
            {
                _progressiveSecNumeric.Value = 0;
            }
            else if (mins == 0 && secs < 5)
            {
                _progressiveSecNumeric.Value = 5;
            }

            _progressiveMinNumeric.AccessibleDescription = $"{(int)_progressiveMinNumeric.Value} minutes";
            _progressiveSecNumeric.AccessibleDescription = $"{(int)_progressiveSecNumeric.Value} seconds";
            UpdateProgressiveHintText();
        }
        finally
        {
            _suppressApply = false;
        }

        ApplyChanges(deferDiskSave: false);
        FitHeightToContent();
    }

    private void UpdateProgressiveHintText()
    {
        if (!_isProgressiveModeSelected)
        {
            return;
        }

        string durText = AppSettings.FormatDuration(DisplayedProgressiveDurationSeconds);
        string lingerText = FormatSeconds(_lingerTrack.Value / 10.0);
        string text = _skipBlackoutWhenWindowOpenCheck.Checked
            ? $"Dims 0% to 100% over {durText} after {lingerText} linger; caps at {_normalDimTrack.Value}% while a window is open."
            : $"Smoothly dims from 0% to 100% full black over {durText} after the {lingerText} linger delay. Move cursor or Alt+Tab to wake.";
        if (!string.Equals(_progressiveHintLabel.Text, text, StringComparison.Ordinal))
        {
            _progressiveHintLabel.Text = text;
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
        _previewBlackoutBtn.Enabled = enabled && _controller.TargetMonitor is not null;

        _blackoutOpacityTrack.Enabled = enabled;
        _blackoutTimeoutNumeric.Enabled = enabled;
        _blackoutTimeoutLabel.ForeColor = enabled ? _palette.TextPrimary : _palette.TextDisabled;
        _blackoutOpacityTitle.ForeColor = enabled ? _palette.TextPrimary : _palette.TextDisabled;
        _blackoutOpacityValueLabel.ForeColor = enabled ? _palette.AccentText : _palette.TextDisabled;
        _blackoutHintLabel.ForeColor = enabled ? _palette.TextSecondary : _palette.TextDisabled;
        UpdateSkipBlackoutToggleVisibility();
        UpdateBlackoutHintText();

        _blackoutDetailsPanel.Parent?.PerformLayout(_blackoutDetailsPanel, nameof(Visible));
    }

    private void UpdateBlackoutHintText()
    {
        _blackoutHintLabel.Text = _skipBlackoutWhenWindowOpenCheck.Checked
            ? "Countdown starts once the OLED has no open windows; move cursor or Alt+Tab to wake."
            : "Countdown starts when leaving the OLED; move cursor or Alt+Tab to wake.";
    }

    private void UpdatePreviewButtons()
    {
        PreviewMode mode = _controller.CurrentPreviewMode;
        if (_isProgressiveModeSelected)
        {
            _previewDimBtn.Text = mode == PreviewMode.ProgressiveRamp ? "Stop &Preview" : "&Preview Ramp (3s)";
        }
        else
        {
            _previewDimBtn.Text = mode == PreviewMode.NormalDim ? "Stop &Preview" : "&Preview (3s)";
        }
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
        if (_monitorCombo.SelectedIndex >= 0 && _monitorCombo.SelectedIndex < _monitorValues.Count)
        {
            (string? id, string? serial) = _monitorValues[_monitorCombo.SelectedIndex];
            next.PreferredMonitorId = id;
            next.PreferredMonitorSerial = serial;
        }
        else
        {
            next.PreferredMonitorId = null;
            next.PreferredMonitorSerial = null;
        }
        next.DimmingMode = DisplayedDimmingMode;
        next.NormalDimPercent = _normalDimTrack.Value;
        next.LingerDelaySeconds = _lingerTrack.Value / 10.0;
        next.ProgressiveDurationSeconds = Math.Clamp(DisplayedProgressiveDurationSeconds, 5, 3600);
        next.DeepBlackoutEnabled = _blackoutCheck.Checked;
        next.DeepBlackoutPercent = _blackoutOpacityTrack.Value;
        next.DeepBlackoutTimeoutMinutes = (int)_blackoutTimeoutNumeric.Value;
        next.SkipBlackoutWhenWindowOpen = _skipBlackoutWhenWindowOpenCheck.Checked;
        next.SmartKeyboardWakeEnabled = _keyboardWakeCheck.Checked;
        next.FullscreenBypassEnabled = _fullscreenBypassCheck.Checked;
        next.TaskbarCutoutEnabled = _taskbarCutoutCheck.Checked;
        next.StartWithWindows = _startWithWindowsCheck.Checked;
        next.ThemeMode = DisplayedThemeMode;

        bool ok;
        _isApplyingFromSelf = true;
        try
        {
            ok = _controller.UpdateSettings(next, out string? errorMessage, persist: true, deferDiskSave: deferDiskSave);
            if (!ok && !string.IsNullOrWhiteSpace(errorMessage))
            {
                ShowInlineError(errorMessage);
                if (_startWithWindowsCheck.Checked != _controller.Settings.StartWithWindows)
                {
                    _suppressApply = true;
                    try
                    {
                        _startWithWindowsCheck.Checked = _controller.Settings.StartWithWindows;
                    }
                    finally
                    {
                        _suppressApply = false;
                    }
                }
            }
            else if (!deferDiskSave)
            {
                ClearInlineError();
            }
        }
        finally
        {
            _isApplyingFromSelf = false;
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
        if (IsDisposed || _isApplyingFromSelf)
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
            bool wasProgressive = _isProgressiveModeSelected;
            PopulateMonitors(_controller.Settings.PreferredMonitorId, _controller.Settings.PreferredMonitorSerial);
            LoadFromSettings(_controller.Settings);

            ThemePalette targetPalette = ThemeManager.GetPalette(_controller.Settings.ThemeMode);
            if (targetPalette.IsDark != _palette.IsDark || targetPalette.WindowBackground != _palette.WindowBackground)
            {
                ApplyTheme(targetPalette);
            }
            else
            {
                UpdateStatusBanner();
            }

            if (blackoutWasVisible != _blackoutDetailsExpanded || wasProgressive != _isProgressiveModeSelected)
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

    private void UpdateDetectionHint()
    {
        TargetResolutionResult res = _controller.TargetResolution;
        string text = res.SelectionKind switch
        {
            TargetSelectionKind.ManualDisconnected =>
                "Saved display is disconnected — dimming paused until reconnected.",
            TargetSelectionKind.ManualMatch => string.Empty,
            TargetSelectionKind.AutoDetected when res.IsAmbiguous =>
                $"Multiple OLED displays found ({res.Reason}) — pick one or click Identify.",
            TargetSelectionKind.AutoDetected =>
                $"Auto-detected: {res.Reason}",
            TargetSelectionKind.AutoFallback =>
                "No OLED signature found — select your OLED or click Identify to verify.",
            _ => "No active displays detected."
        };

        if (!string.Equals(_monitorDetectionHintLabel.Text, text, StringComparison.Ordinal))
        {
            _monitorDetectionHintLabel.Text = text;
        }

        bool showHint = !string.IsNullOrEmpty(text);
        if (_monitorDetectionHintLabel.Visible != showHint)
        {
            _monitorDetectionHintLabel.Visible = showHint;
        }

        string hintTip = res.SelectionKind switch
        {
            TargetSelectionKind.ManualDisconnected =>
                "A pinned monitor stays reserved instead of falling back to another screen. Reconnect it or choose Auto-detect above.",
            TargetSelectionKind.ManualMatch => string.Empty,
            TargetSelectionKind.AutoDetected when res.IsAmbiguous =>
                "Multiple OLED candidates were detected (secondary is preferred). Pick the exact screen above or click Identify to verify.",
            TargetSelectionKind.AutoDetected =>
                "Shows the signal used to identify this OLED panel (such as model name, panel ID, or HDR true-black luminance).",
            TargetSelectionKind.AutoFallback =>
                "Windows has no universal OLED flag, so unrecognized panels fall back to the secondary display. Select your OLED manually above if needed.",
            _ => "Connect or enable a display, then click Refresh."
        };
        SetTooltip(hintTip, _monitorDetectionHintLabel);
    }

    private void UpdateStatusBanner()
    {
        MonitorInfo? target = _controller.TargetMonitor;
        bool hasTarget = target is not null;
        _identifyBtn.Enabled = hasTarget;
        _previewDimBtn.Enabled = hasTarget;
        _previewBlackoutBtn.Enabled = hasTarget && _blackoutCheck.Checked;

        string targetDesc = target is not null
            ? $"{target.ShortName} ({target.Bounds.Width}×{target.Bounds.Height})"
            : (_controller.TargetResolution.SelectionKind == TargetSelectionKind.ManualDisconnected
                ? "Saved display disconnected"
                : "No monitor detected");

        bool isTimedPaused = _controller.IsTimedPauseActive;
        if (_resumePauseBtn.Visible != isTimedPaused)
        {
            _resumePauseBtn.Visible = isTimedPaused;
        }

        string statusContext = _controller.CurrentState switch
        {
            DimmingState.Disabled when isTimedPaused =>
                $"Resumes in {Math.Max(1, (int)Math.Ceiling(_controller.RemainingPauseTime!.Value.TotalMinutes))}m",
            DimmingState.Disabled => "Automatic dimming paused",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.SingleMonitorStandby =>
                "Single-monitor standby",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.TargetDisconnected =>
                "Selected display disconnected",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.FullscreenApp =>
                "Fullscreen app active",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.KeyboardFocus =>
                "Keyboard focus wake",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.CursorOnTarget =>
                "Cursor on screen",
            DimmingState.ActiveBright => "Active",
            DimmingState.Lingering => "Waiting before dimming",
            DimmingState.NormalDim when _controller.WakeReason == ActiveWakeReason.PreviewActive =>
                "3s dim preview",
            DimmingState.NormalDim when _controller.IsBlackoutDeferredByOpenWindow =>
                "Window open — blackout paused",
            DimmingState.NormalDim => "Inactive display protected",
            DimmingState.ProgressiveDim when _controller.WakeReason == ActiveWakeReason.PreviewActive =>
                "3s progressive preview",
            DimmingState.ProgressiveDim when _controller.IsBlackoutDeferredByOpenWindow =>
                "Window open — blackout paused",
            DimmingState.ProgressiveDim => "Progressively dimming to blackout",
            DimmingState.DeepBlackout when _controller.WakeReason == ActiveWakeReason.PreviewActive =>
                "3s blackout preview",
            DimmingState.DeepBlackout when _controller.Settings.DimmingMode == DimmingMode.ProgressiveBlackout =>
                "Full blackout active",
            DimmingState.DeepBlackout => "Extended idle protection",
            _ => "Active"
        };
        string nextBanner = $"{targetDesc}  ·  {statusContext}";
        if (!string.Equals(_statusBanner.Text, nextBanner, StringComparison.Ordinal))
        {
            _statusBanner.Text = nextBanner;
        }

        (string badgeText, Color fg, Color bg) = _controller.CurrentState switch
        {
            DimmingState.Disabled when isTimedPaused => (
                $"PAUSED {Math.Max(1, (int)Math.Ceiling(_controller.RemainingPauseTime!.Value.TotalMinutes))}M",
                _palette.PillPausedFg,
                _palette.PillPausedBg),
            DimmingState.Disabled => (
                "PAUSED",
                _palette.PillPausedFg,
                _palette.PillPausedBg),
            DimmingState.ActiveBright when _controller.WakeReason is ActiveWakeReason.SingleMonitorStandby or ActiveWakeReason.TargetDisconnected => (
                "STANDBY",
                _palette.PillStandbyFg,
                _palette.PillStandbyBg),
            DimmingState.ActiveBright => (
                "BRIGHT",
                _palette.PillBrightFg,
                _palette.PillBrightBg),
            DimmingState.Lingering => (
                "LINGERING",
                _palette.PillPausedFg,
                _palette.PillPausedBg),
            DimmingState.NormalDim => (
                _controller.WakeReason == ActiveWakeReason.PreviewActive
                    ? $"PREVIEW {_controller.CurrentDimPercent}%"
                    : $"DIMMED {_controller.CurrentDimPercent}%",
                _palette.PillDimFg,
                _palette.PillDimBg),
            DimmingState.ProgressiveDim => (
                _controller.WakeReason == ActiveWakeReason.PreviewActive
                    ? $"PREVIEW {_controller.CurrentDimPercent}%"
                    : (_controller.IsBlackoutDeferredByOpenWindow
                        ? $"DIMMED {_controller.CurrentDimPercent}%"
                        : $"DIMMING {_controller.CurrentDimPercent}%"),
                _palette.PillDimFg,
                _palette.PillDimBg),
            DimmingState.DeepBlackout => (
                _controller.WakeReason == ActiveWakeReason.PreviewActive
                    ? $"TEST {_controller.CurrentDimPercent}%"
                    : $"BLACKOUT {_controller.CurrentDimPercent}%",
                _palette.PillDimFg,
                _palette.PillDimBg),
            _ => ("ACTIVE", _palette.PillBrightFg, _palette.PillBrightBg)
        };

        _stateBadge.SetState(badgeText, fg, bg);

        string statusTip = _controller.CurrentState switch
        {
            DimmingState.Disabled when isTimedPaused =>
                "Automatic dimming is temporarily paused. Click Resume Now or use the tray menu to resume early.",
            DimmingState.Disabled =>
                "Automatic dimming is turned off. Turn on Dimming Enabled to resume OLED protection.",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.SingleMonitorStandby =>
                "Only one display is active, so dimming stays in standby to avoid dimming your sole screen.",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.TargetDisconnected =>
                "Your pinned display is disconnected. Dimming stays in standby instead of dimming another monitor until it reconnects.",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.FullscreenApp =>
                "A fullscreen video, game, or F11 app is detected on the OLED, so dimming is temporarily bypassed.",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.KeyboardFocus =>
                "A window on the OLED has keyboard focus (Smart Keyboard Focus Wake). Stays bright until focus leaves or you move the mouse (>15px).",
            DimmingState.ActiveBright when _controller.WakeReason == ActiveWakeReason.CursorOnTarget =>
                "Your cursor is on the OLED display, keeping it at full brightness.",
            DimmingState.ActiveBright =>
                "The OLED display is currently at full brightness.",
            DimmingState.Lingering =>
                "Waiting out the Linger Delay after your cursor left the OLED before starting to dim.",
            DimmingState.NormalDim when _controller.WakeReason == ActiveWakeReason.PreviewActive =>
                "Previewing Normal Dim Opacity for 3 seconds. Click Stop Preview to end early.",
            DimmingState.NormalDim when _controller.IsBlackoutDeferredByOpenWindow =>
                "Dimming is held at Normal Dim because an open window is on the OLED. Deep-Blackout starts after all windows there are closed, minimized, or moved off.",
            DimmingState.NormalDim =>
                "Stage 1 active: a click-through black overlay is dimming the OLED. Move your cursor there or Alt+Tab to a window on it to wake instantly.",
            DimmingState.ProgressiveDim when _controller.WakeReason == ActiveWakeReason.PreviewActive =>
                "Previewing the progressive fade to 100% full blackout compressed into 3 seconds.",
            DimmingState.ProgressiveDim when _controller.IsBlackoutDeferredByOpenWindow =>
                "Progressive dimming is capped at Normal Dim Opacity while a window is open on the OLED. It will resume toward 100% blackout once no windows remain there.",
            DimmingState.ProgressiveDim =>
                "Gradually darkening toward 100% pixel-off blackout. Move your cursor onto the OLED or Alt+Tab to a window on it to wake instantly.",
            DimmingState.DeepBlackout when _controller.WakeReason == ActiveWakeReason.PreviewActive =>
                "Testing Deep-Blackout opacity for 3 seconds. Click Stop to end early.",
            DimmingState.DeepBlackout when _controller.Settings.DimmingMode == DimmingMode.ProgressiveBlackout =>
                "100% full blackout active — OLED pixels are completely black to prevent burn-in. Move your cursor onto the OLED or Alt+Tab to a window on it to wake.",
            DimmingState.DeepBlackout =>
                "Stage 2 Deep-Blackout active for extended idle protection. Move your cursor onto the OLED or Alt+Tab to a window on it to wake instantly.",
            _ => "Current OLED protection status."
        };
        SetTooltip(statusTip, _stateBadge, _statusBanner);

        UpdateDetectionHint();
    }

    private void ShowFeedback(string message, bool isPositive)
    {
        _feedbackTimer.Stop();
        _feedbackIsPositive = isPositive;
        _feedbackLabel.Text = message;
        _feedbackLabel.ForeColor = isPositive ? _palette.AccentText : _palette.TextSecondary;
        _feedbackTimer.Start();
    }

    private void ShowInlineError(string message)
    {
        int innerCardWidth = Math.Max(LogicalToDeviceUnits(220), ClientSize.Width - _root.Padding.Horizontal - LogicalToDeviceUnits(28));
        _inlineErrorLabel.MaximumSize = new Size(innerCardWidth, 0);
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

    private void UpdateScaledMetrics()
    {
        int textHeight = TextRenderer.MeasureText("Ag", _bodyFont).Height;
        _statusBanner.Height = textHeight + LogicalToDeviceUnits(4);
        _monitorCombo.UpdateDpiMetrics();
        _dimmingModeCombo.UpdateDpiMetrics();
        _monitorRow.RowStyles[0].SizeType = SizeType.Absolute;
        _monitorRow.RowStyles[0].Height = Math.Max(_monitorCombo.Height, _identifyBtn.GetPreferredSize(Size.Empty).Height) + LogicalToDeviceUnits(2);
        _modeRow.RowStyles[0].SizeType = SizeType.Absolute;
        _modeRow.RowStyles[0].Height = _dimmingModeCombo.Height + LogicalToDeviceUnits(2);
        _lingerTrack.Height = LogicalToDeviceUnits(26);
        _normalDimTrack.Height = LogicalToDeviceUnits(26);
        _blackoutOpacityTrack.Height = LogicalToDeviceUnits(26);
        _themeSelector.Size = _themeSelector.GetPreferredSize(Size.Empty);
        _stateBadge.Size = _stateBadge.GetPreferredSize(Size.Empty);
    }

    private void FitHeightToContent()
    {
        SuspendLayout();
        UpdateScaledMetrics();

        int innerCardWidth = Math.Max(LogicalToDeviceUnits(220), ClientSize.Width - _root.Padding.Horizontal - LogicalToDeviceUnits(28));
        int copyBtnWidth = _copyDisplayInfoBtn.GetPreferredSize(Size.Empty).Width;
        _monitorDetectionHintLabel.MaximumSize = new Size(Math.Max(LogicalToDeviceUnits(140), innerCardWidth - copyBtnWidth - LogicalToDeviceUnits(12)), 0);
        _blackoutHintLabel.MaximumSize = new Size(innerCardWidth, 0);
        _progressiveHintLabel.MaximumSize = new Size(innerCardWidth, 0);
        _inlineErrorLabel.MaximumSize = new Size(innerCardWidth, 0);

        foreach (Control card in _root.Controls)
        {
            PerformLayoutRecursive(card);
        }
        _root.PerformLayout(_root, nameof(Bounds));

        Size preferred = _root.GetPreferredSize(new Size(ClientSize.Width, 0));
        int targetWidth = Math.Max(ClientSize.Width, preferred.Width);
        if (targetWidth != ClientSize.Width)
        {
            innerCardWidth = Math.Max(LogicalToDeviceUnits(220), targetWidth - _root.Padding.Horizontal - LogicalToDeviceUnits(28));
            _monitorDetectionHintLabel.MaximumSize = new Size(Math.Max(LogicalToDeviceUnits(140), innerCardWidth - copyBtnWidth - LogicalToDeviceUnits(12)), 0);
            _blackoutHintLabel.MaximumSize = new Size(innerCardWidth, 0);
            _progressiveHintLabel.MaximumSize = new Size(innerCardWidth, 0);
            _inlineErrorLabel.MaximumSize = new Size(innerCardWidth, 0);
            preferred = _root.GetPreferredSize(new Size(targetWidth, 0));
        }

        if (targetWidth != ClientSize.Width || preferred.Height != ClientSize.Height)
        {
            ClientSize = new Size(targetWidth, preferred.Height);
        }

        ResumeLayout(performLayout: true);
    }

    private static void PerformLayoutRecursive(Control container)
    {
        foreach (Control child in container.Controls)
        {
            if (child is TableLayoutPanel)
            {
                PerformLayoutRecursive(child);
            }
        }
        container.PerformLayout();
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
}
