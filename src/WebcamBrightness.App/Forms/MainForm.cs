using WebcamBrightness.App.Services;
using WebcamBrightness.Core.Display;

namespace WebcamBrightness.App.Forms;

public sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(26, 35, 46);
    private static readonly Color Muted = Color.FromArgb(94, 106, 122);
    private static readonly Color Accent = Color.FromArgb(24, 96, 205);
    private static readonly Color Success = Color.FromArgb(27, 116, 79);
    private static readonly Color Warning = Color.FromArgb(166, 90, 22);
    private static readonly Color Danger = Color.FromArgb(172, 43, 36);

    private readonly WebcamBrightnessController _controller;
    private ComboBox _monitorCombo = null!;
    private Button _refreshButton = null!;
    private Label _monitorStatusLabel = null!;
    private Label _brightnessValueLabel = null!;
    private TrackBar _brightnessTrack = null!;
    private Button _autoButton = null!;
    private Label _autoStatusLabel = null!;
    private NumericUpDown _autoInterval = null!;
    private NumericUpDown _autoSensitivity = null!;
    private Button _gestureButton = null!;
    private Label _gestureStatusLabel = null!;
    private NumericUpDown _cameraIndex = null!;
    private CheckBox _startWithWindowsCheck = null!;
    private CheckBox _osdCheck = null!;
    private string? _monitorSignature;
    private DateTime _lastBrightnessInteractionUtc = DateTime.MinValue;
    private bool _updatingUi;
    private bool _allowClose;

    public MainForm(WebcamBrightnessController controller)
    {
        _controller = controller;
        BuildUi();
        _controller.StateChanged += OnControllerStateChanged;
        UpdateFromController();
        _ = Handle; // create the handle so background-thread events can use BeginInvoke
    }

    public event EventHandler? HiddenToTray;

    public void AllowClose()
    {
        _allowClose = true;
    }

    private void BuildUi()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Webcam Brightness";
        ClientSize = new Size(628, 916);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimumSize = new Size(600, 500);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(246, 248, 251);
        Font = new Font("Segoe UI", 9F);
        Icon = AppIcon.Load();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            ColumnCount = 1,
            RowCount = 7,
            Padding = new Padding(22, 18, 22, 16),
            BackColor = BackColor,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var i = 0; i < root.RowCount; i++)
        {
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var title = new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI", 20F, FontStyle.Bold),
            ForeColor = Ink,
            Margin = new Padding(0),
            Text = "Webcam Brightness",
        };
        root.Controls.Add(title, 0, 0);

        var subtitle = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10F),
            ForeColor = Muted,
            Margin = new Padding(1, 2, 0, 0),
            Text = "Control your external HDMI monitor's backlight with a hand gesture or ambient light.",
        };
        root.Controls.Add(subtitle, 0, 1);

        root.Controls.Add(BuildMonitorGroup(), 0, 2);
        root.Controls.Add(BuildBrightnessGroup(), 0, 3);
        root.Controls.Add(BuildAutoGroup(), 0, 4);
        root.Controls.Add(BuildGestureGroup(), 0, 5);
        root.Controls.Add(BuildOptionsAndFooter(), 0, 6);

        Controls.Add(root);
        ResumeLayout(performLayout: true);
    }

    private GroupBox BuildMonitorGroup()
    {
        var group = CreateGroup("Monitor (DDC/CI)");
        var layout = CreateGroupLayout(columns: 2, rows: 3);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var caption = MakeCaption("Output monitor");
        layout.Controls.Add(caption, 0, 0);
        layout.SetColumnSpan(caption, 2);

        _monitorCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            IntegralHeight = false,
            Margin = new Padding(0, 2, 8, 2),
            TabStop = true,
        };
        _monitorCombo.SelectedIndexChanged += OnMonitorSelectionChanged;
        layout.Controls.Add(_monitorCombo, 0, 1);

        _refreshButton = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.System,
            Margin = new Padding(0, 0, 0, 0),
            MinimumSize = new Size(86, 30),
            Text = "Refresh",
            UseVisualStyleBackColor = true,
        };
        _refreshButton.Click += (_, _) => _controller.RefreshMonitors();
        layout.Controls.Add(_refreshButton, 1, 1);

        _monitorStatusLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            ForeColor = Warning,
            Height = 38,
            Margin = new Padding(0, 7, 0, 0),
            Text = "Looking for a DDC/CI-capable monitor…",
        };
        layout.Controls.Add(_monitorStatusLabel, 0, 2);
        layout.SetColumnSpan(_monitorStatusLabel, 2);

        group.Controls.Add(layout);
        return group;
    }

    private GroupBox BuildBrightnessGroup()
    {
        var group = CreateGroup("Brightness");
        var layout = CreateGroupLayout(columns: 2, rows: 3);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var caption = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Ink,
            Margin = new Padding(0, 3, 0, 0),
            Text = "Monitor backlight",
        };
        layout.Controls.Add(caption, 0, 0);

        _brightnessValueLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Font = new Font("Segoe UI", 17F, FontStyle.Bold),
            ForeColor = Accent,
            Margin = new Padding(0, 0, 0, 0),
            Text = "—",
        };
        layout.Controls.Add(_brightnessValueLabel, 1, 0);

        _brightnessTrack = new TrackBar
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            Height = 36,
            LargeChange = 5,
            Maximum = BrightnessMath.MaximumControlledPercent,
            Minimum = BrightnessMath.MinimumControlledPercent,
            SmallChange = 1,
            TickFrequency = 10,
            TickStyle = TickStyle.BottomRight,
            Margin = new Padding(0, 5, 0, 0),
            TabStop = true,
        };
        _brightnessTrack.ValueChanged += OnBrightnessTrackChanged;
        layout.Controls.Add(_brightnessTrack, 0, 1);
        layout.SetColumnSpan(_brightnessTrack, 2);

        var hint = MakeHint("Real monitor backlight over DDC/CI. The 10% minimum keeps the screen usable if a gesture glitches.");
        layout.Controls.Add(hint, 0, 2);
        layout.SetColumnSpan(hint, 2);

        group.Controls.Add(layout);
        return group;
    }

    private GroupBox BuildAutoGroup()
    {
        var group = CreateGroup("Ambient auto brightness (webcam)");
        var layout = CreateGroupLayout(columns: 2, rows: 4);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _autoButton = new Button
        {
            BackColor = Color.FromArgb(16, 112, 108),
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.White,
            Height = 40,
            Margin = new Padding(0, 0, 0, 9),
            Text = "Enable ambient auto",
            UseVisualStyleBackColor = false,
        };
        _autoButton.FlatAppearance.BorderSize = 0;
        _autoButton.Click += (_, _) => _controller.ToggleAutoBrightness();
        layout.Controls.Add(_autoButton, 0, 0);
        layout.SetColumnSpan(_autoButton, 2);

        _autoStatusLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.5F),
            ForeColor = Ink,
            Height = 40,
            Margin = new Padding(0, 0, 0, 4),
            Text = "Ambient auto is off. The webcam is not being used.",
        };
        layout.Controls.Add(_autoStatusLabel, 0, 1);
        layout.SetColumnSpan(_autoStatusLabel, 2);

        var controls = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 1, 0, 0),
            Padding = new Padding(0),
            RowCount = 1,
        };
        controls.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        controls.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        controls.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        controls.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var intervalCaption = MakeHint("Interval (seconds)");
        intervalCaption.AutoSize = true;
        intervalCaption.Dock = DockStyle.None;
        intervalCaption.Anchor = AnchorStyles.Left;
        intervalCaption.Margin = new Padding(0, 5, 6, 0);
        controls.Controls.Add(intervalCaption, 0, 0);

        _autoInterval = new NumericUpDown
        {
            Anchor = AnchorStyles.Left,
            Increment = 1,
            Maximum = 3600,
            Minimum = 5,
            Margin = new Padding(0, 0, 22, 0),
            TextAlign = HorizontalAlignment.Center,
            Width = 72,
        };
        _autoInterval.ValueChanged += OnAutoIntervalChanged;
        controls.Controls.Add(_autoInterval, 1, 0);

        var sensitivityCaption = MakeHint("Light sensitivity");
        sensitivityCaption.AutoSize = true;
        sensitivityCaption.Dock = DockStyle.None;
        sensitivityCaption.Anchor = AnchorStyles.Left;
        sensitivityCaption.Margin = new Padding(0, 5, 6, 0);
        controls.Controls.Add(sensitivityCaption, 2, 0);

        _autoSensitivity = new NumericUpDown
        {
            Anchor = AnchorStyles.Left,
            DecimalPlaces = 1,
            Increment = 0.5M,
            Maximum = 24,
            Minimum = 2,
            Margin = new Padding(0),
            TextAlign = HorizontalAlignment.Center,
            Width = 70,
        };
        _autoSensitivity.ValueChanged += OnAutoSensitivityChanged;
        controls.Controls.Add(_autoSensitivity, 3, 0);
        layout.Controls.Add(controls, 0, 2);
        layout.SetColumnSpan(controls, 2);

        var hint = MakeHint("Calibrates when enabled; the webcam is released between checks.");
        layout.Controls.Add(hint, 0, 3);
        layout.SetColumnSpan(hint, 2);

        group.Controls.Add(layout);
        return group;
    }

    private GroupBox BuildGestureGroup()
    {
        var group = CreateGroup("Gesture control (webcam)");
        var layout = CreateGroupLayout(columns: 2, rows: 4);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _gestureButton = new Button
        {
            BackColor = Accent,
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.White,
            Height = 40,
            Margin = new Padding(0, 0, 0, 9),
            Text = "Enable gesture control",
            UseVisualStyleBackColor = false,
        };
        _gestureButton.FlatAppearance.BorderSize = 0;
        _gestureButton.Click += (_, _) => _controller.ToggleGesture();
        layout.Controls.Add(_gestureButton, 0, 0);
        layout.SetColumnSpan(_gestureButton, 2);

        _gestureStatusLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.5F),
            ForeColor = Ink,
            Height = 40,
            Margin = new Padding(0, 0, 0, 4),
            Text = "Gesture control is off. The camera is released.",
        };
        layout.Controls.Add(_gestureStatusLabel, 0, 1);
        layout.SetColumnSpan(_gestureStatusLabel, 2);

        var guide = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            ForeColor = Muted,
            Height = 38,
            Margin = new Padding(0, 0, 0, 8),
            Text = "Close your hand into a fist to grab brightness, then move up to brighten or down to dim. Open your hand to let go.",
        };
        layout.Controls.Add(guide, 0, 2);
        layout.SetColumnSpan(guide, 2);

        var cameraCaption = MakeHint("Camera number (try 0, then 1 if needed)");
        cameraCaption.Anchor = AnchorStyles.Left;
        cameraCaption.Margin = new Padding(0, 6, 8, 0);
        layout.Controls.Add(cameraCaption, 0, 3);

        _cameraIndex = new NumericUpDown
        {
            Anchor = AnchorStyles.Right,
            Maximum = 20,
            Minimum = 0,
            TextAlign = HorizontalAlignment.Center,
            Width = 62,
        };
        _cameraIndex.ValueChanged += OnCameraIndexChanged;
        layout.Controls.Add(_cameraIndex, 1, 3);

        group.Controls.Add(layout);
        return group;
    }

    private GroupBox BuildOptionsAndFooter()
    {
        var group = CreateGroup("Options");
        var layout = CreateGroupLayout(columns: 1, rows: 3);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        _startWithWindowsCheck = new CheckBox
        {
            AutoSize = true,
            ForeColor = Ink,
            Margin = new Padding(0, 0, 0, 3),
            Text = "Start with Windows in the tray (camera stays off until enabled)",
            UseVisualStyleBackColor = true,
        };
        _startWithWindowsCheck.CheckedChanged += OnStartWithWindowsChanged;
        layout.Controls.Add(_startWithWindowsCheck, 0, 0);

        _osdCheck = new CheckBox
        {
            AutoSize = true,
            ForeColor = Ink,
            Margin = new Padding(0, 0, 0, 3),
            Text = "Show brightness overlay while adjusting",
            UseVisualStyleBackColor = true,
        };
        _osdCheck.CheckedChanged += OnOsdChanged;
        layout.Controls.Add(_osdCheck, 0, 1);

        var footer = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            ForeColor = Muted,
            Height = 36,
            Margin = new Padding(0, 5, 0, 0),
            Text = "Ctrl+Alt+B toggles gesture control. All processing is local; webcam frames are never saved or uploaded.",
        };
        layout.Controls.Add(footer, 0, 2);

        group.Controls.Add(layout);
        return group;
    }

    private static GroupBox CreateGroup(string title)
    {
        return new GroupBox
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Ink,
            Margin = new Padding(0, 10, 0, 0),
            Padding = new Padding(8, 5, 8, 8),
            Text = title,
        };
    }

    private static TableLayoutPanel CreateGroupLayout(int columns, int rows)
    {
        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = columns,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            ForeColor = Ink,
            Margin = new Padding(0),
            Padding = new Padding(8, 2, 8, 6),
            RowCount = rows,
        };
        for (var i = 0; i < rows; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        return layout;
    }

    private static Label MakeCaption(string text)
    {
        return new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Ink,
            Margin = new Padding(0, 0, 0, 1),
            Text = text,
        };
    }

    private static Label MakeHint(string text)
    {
        return new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ForeColor = Muted,
            Margin = new Padding(0, 2, 0, 0),
            Text = text,
        };
    }

    private void OnControllerStateChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(UpdateFromController));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }
        }
        else
        {
            UpdateFromController();
        }
    }

    private void UpdateFromController()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        _updatingUi = true;
        try
        {
            var signature = string.Join(
                "|",
                _controller.Monitors.Select(m => $"{m.StableId}\t{m.DisplayName}\t{m.IsPrimary}"));
            if (!string.Equals(signature, _monitorSignature, StringComparison.Ordinal))
            {
                _monitorSignature = signature;
                _monitorCombo.BeginUpdate();
                _monitorCombo.Items.Clear();
                foreach (var monitor in _controller.Monitors)
                {
                    _monitorCombo.Items.Add(new MonitorItem(monitor));
                }

                _monitorCombo.EndUpdate();
            }

            var selected = _controller.SelectedMonitor;
            var selectedIndex = -1;
            if (selected is not null)
            {
                for (var i = 0; i < _monitorCombo.Items.Count; i++)
                {
                    if (_monitorCombo.Items[i] is MonitorItem item &&
                        item.Descriptor.StableId == selected.StableId)
                    {
                        selectedIndex = i;
                        break;
                    }
                }
            }

            var modeActive = _controller.IsGestureEnabled || _controller.IsAutoEnabled;
            _monitorCombo.SelectedIndex = selectedIndex;
            _monitorCombo.Enabled = !modeActive && _controller.Monitors.Count > 0;
            _refreshButton.Enabled = !modeActive;

            _monitorStatusLabel.Text = _controller.BrightnessStatus;
            _monitorStatusLabel.ForeColor = _controller.HasBrightnessControl ? Success : Warning;

            var hasControl = _controller.HasBrightnessControl;
            var percent = Math.Clamp(
                _controller.BrightnessPercent,
                BrightnessMath.MinimumControlledPercent,
                BrightnessMath.MaximumControlledPercent);
            _brightnessTrack.Enabled = hasControl && !modeActive;
            if (hasControl)
            {
                // DDC/CI writes finish after the slider event. Do not pull the
                // thumb backwards to an intermediate value while the user is
                // still dragging or using the keyboard; the final worker event
                // catches up shortly after the last interaction.
                var followController = modeActive ||
                                       (DateTime.UtcNow - _lastBrightnessInteractionUtc).TotalMilliseconds > 400;
                if (followController)
                {
                    _brightnessTrack.Value = percent;
                    _brightnessValueLabel.Text = $"{percent}%";
                }

                _brightnessValueLabel.ForeColor = Accent;
            }
            else
            {
                _brightnessTrack.Value = BrightnessMath.MinimumControlledPercent;
                _brightnessValueLabel.Text = "—";
                _brightnessValueLabel.ForeColor = Muted;
            }

            _autoButton.Text = _controller.IsAutoEnabled
                ? "Stop ambient auto"
                : "Enable ambient auto";
            StyleAutoButton(_controller.IsAutoEnabled);
            _autoStatusLabel.Text = _controller.AutoMessage;
            _autoStatusLabel.ForeColor = _controller.AutoPhase switch
            {
                AutoPhase.Faulted => Danger,
                AutoPhase.CameraUnavailable => Warning,
                _ => Ink,
            };
            _autoInterval.Enabled = !_controller.IsAutoEnabled;
            _autoSensitivity.Enabled = !_controller.IsAutoEnabled;
            _autoInterval.Value = Math.Clamp(
                _controller.AutoIntervalSeconds,
                (int)_autoInterval.Minimum,
                (int)_autoInterval.Maximum);
            _autoSensitivity.Value = Math.Clamp(
                (decimal)_controller.AutoSensitivity,
                _autoSensitivity.Minimum,
                _autoSensitivity.Maximum);

            _gestureButton.Text = _controller.IsGestureEnabled
                ? "Stop gesture control"
                : "Enable gesture control";
            StyleGestureButton(_controller.IsGestureEnabled);
            _gestureStatusLabel.Text = _controller.GestureMessage;
            _gestureStatusLabel.ForeColor = _controller.GesturePhase == GesturePhase.Faulted ? Danger : Ink;

            _cameraIndex.Enabled = !modeActive;
            _cameraIndex.Value = Math.Clamp(_controller.CameraIndex, 0, 20);

            _startWithWindowsCheck.Checked = _controller.StartWithWindows;
            _osdCheck.Checked = _controller.ShowOsd;
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private void StyleGestureButton(bool enabled)
    {
        if (enabled)
        {
            _gestureButton.BackColor = Color.FromArgb(226, 231, 238);
            _gestureButton.ForeColor = Ink;
            _gestureButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(214, 221, 231);
            _gestureButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(200, 210, 223);
        }
        else
        {
            _gestureButton.BackColor = Accent;
            _gestureButton.ForeColor = Color.White;
            _gestureButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(19, 83, 181);
            _gestureButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(16, 69, 151);
        }
    }

    private void StyleAutoButton(bool active)
    {
        if (active)
        {
            _autoButton.BackColor = Color.FromArgb(226, 231, 238);
            _autoButton.ForeColor = Ink;
            _autoButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(214, 221, 231);
            _autoButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(200, 210, 223);
        }
        else
        {
            _autoButton.BackColor = Color.FromArgb(16, 112, 108);
            _autoButton.ForeColor = Color.White;
            _autoButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(12, 96, 93);
            _autoButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(10, 82, 80);
        }
    }

    private void OnMonitorSelectionChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        if (_monitorCombo.SelectedItem is MonitorItem item)
        {
            _controller.SelectMonitor(item.Descriptor);
        }
    }

    private void OnBrightnessTrackChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        if (!_controller.HasBrightnessControl || _controller.IsGestureEnabled)
        {
            return;
        }

        _lastBrightnessInteractionUtc = DateTime.UtcNow;
        _brightnessValueLabel.Text = $"{_brightnessTrack.Value}%";
        _controller.SetBrightnessPercent(_brightnessTrack.Value);
    }

    private void OnCameraIndexChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        _controller.SetCameraIndex((int)_cameraIndex.Value);
    }

    private void OnAutoIntervalChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        _controller.SetAutoIntervalSeconds((int)_autoInterval.Value);
    }

    private void OnAutoSensitivityChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        _controller.SetAutoSensitivity((double)_autoSensitivity.Value);
    }

    private void OnStartWithWindowsChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        if (_controller.SetStartWithWindows(_startWithWindowsCheck.Checked))
        {
            return;
        }

        _updatingUi = true;
        try
        {
            _startWithWindowsCheck.Checked = _controller.StartWithWindows;
        }
        finally
        {
            _updatingUi = false;
        }

        MessageBox.Show(
            this,
            "Windows did not accept the per-user startup entry. You can still launch Webcam Brightness manually or create a shortcut in your Startup folder.",
            "Webcam Brightness",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void OnOsdChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        _controller.SetShowOsd(_osdCheck.Checked);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        FitWindowToScreen();
    }

    private void FitWindowToScreen()
    {
        // The full layout is tall. On a high-DPI laptop panel it may be taller
        // than the working area; shrink the window and let the root panel scroll
        // instead of placing controls below the screen. It remains resizable.
        var area = Screen.FromControl(this).WorkingArea;
        if (Height > area.Height)
        {
            var wantedHeight = Math.Max(MinimumSize.Height, area.Height);
            ClientSize = new Size(ClientSize.Width, Math.Max(100, ClientSize.Height - (Height - wantedHeight)));
        }

        if (Left < area.Left)
        {
            Left = area.Left;
        }

        if (Top < area.Top)
        {
            Top = area.Top;
        }

        if (Right > area.Right)
        {
            Left = Math.Max(area.Left, area.Right - Width);
        }

        if (Bottom > area.Bottom)
        {
            Top = Math.Max(area.Top, area.Bottom - Height);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller.StateChanged -= OnControllerStateChanged;
        }

        base.Dispose(disposing);
    }

    private sealed record MonitorItem(MonitorDescriptor Descriptor)
    {
        public override string ToString() => Descriptor.DisplayName;
    }
}
