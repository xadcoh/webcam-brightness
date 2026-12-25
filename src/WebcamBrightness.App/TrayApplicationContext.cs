using WebcamBrightness.App.Forms;
using WebcamBrightness.App.Services;
using WebcamBrightness.Core.Display;
using System.Diagnostics;

namespace WebcamBrightness.App;

/// <summary>The tray-first application lifetime. The window is only a settings/status view.</summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly WebcamBrightnessController _controller;
    private readonly MainForm _mainForm;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _gestureItem;
    private readonly ToolStripMenuItem _autoItem;
    private readonly ToolStripMenuItem _monitorMenu;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _osdItem;
    private readonly ToolStripMenuItem _diagnosticsItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly BrightnessOsdForm _osd;
    private readonly NativeMessageWindow _messageWindow;
    private readonly System.Windows.Forms.Timer _displayDebounceTimer;
    private readonly Icon _trayIcon;
    private string? _monitorMenuSignature;
    private GesturePhase _lastGesturePhase = GesturePhase.Stopped;
    private AutoPhase _lastAutoPhase = AutoPhase.Stopped;
    private bool _autoCameraErrorNotified;
    private bool _trayHintShown;
    private bool _exiting;
    private bool _cleanedUp;

    public TrayApplicationContext(bool startMinimized)
    {
        _controller = new WebcamBrightnessController();
        _osd = new BrightnessOsdForm();
        _mainForm = new MainForm(_controller);

        _trayIcon = AppIcon.Load();
        _openItem = new ToolStripMenuItem("Open Webcam Brightness", null, (_, _) => ShowMainWindow());
        _openItem.Font = new Font(_openItem.Font, FontStyle.Bold);
        _gestureItem = new ToolStripMenuItem("Enable gesture control", null, OnGestureMenuItemClick);
        _gestureItem.ShortcutKeyDisplayString = "Ctrl+Alt+B";
        _autoItem = new ToolStripMenuItem("Enable ambient auto", null, OnAutoMenuItemClick);
        _monitorMenu = new ToolStripMenuItem("Output monitor");
        _startupItem = new ToolStripMenuItem("Start with Windows", null, OnStartupMenuItemClick);
        _osdItem = new ToolStripMenuItem("Brightness overlay", null, OnOsdMenuItemClick);
        _diagnosticsItem = new ToolStripMenuItem("Open diagnostics log", null, OnDiagnosticsMenuItemClick);
        _exitItem = new ToolStripMenuItem("Exit", null, (_, _) => ExitApplication());

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(
        [
            _openItem,
            _gestureItem,
            _autoItem,
            new ToolStripSeparator(),
            _monitorMenu,
            _startupItem,
            _osdItem,
            _diagnosticsItem,
            new ToolStripSeparator(),
            _exitItem,
        ]);
        _menu.Opening += (_, _) => UpdateUi();

        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = _trayIcon,
            Text = "Webcam Brightness",
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => ShowMainWindow();
        _notifyIcon.BalloonTipClicked += (_, _) => ShowMainWindow();

        _messageWindow = new NativeMessageWindow();
        _messageWindow.HotkeyPressed += OnHotkeyPressed;
        _messageWindow.DisplayChanged += OnDisplayChanged;

        _displayDebounceTimer = new System.Windows.Forms.Timer { Interval = 1200 };
        _displayDebounceTimer.Tick += OnDisplayDebounceTick;

        _controller.StateChanged += OnControllerStateChanged;
        _controller.BrightnessChanged += OnControllerBrightnessChanged;
        _mainForm.HiddenToTray += OnHiddenToTray;
        _mainForm.FormClosed += OnMainFormClosed;

        UpdateUi();
        if (!startMinimized)
        {
            ShowMainWindow();
        }
    }

    private void OnControllerStateChanged(object? sender, EventArgs e)
    {
        RunOnUi(UpdateUi);
    }

    private void OnControllerBrightnessChanged(object? sender, BrightnessChangedEventArgs e)
    {
        if (e.Source == BrightnessChangeSource.Gesture && _controller.ShowOsd)
        {
            RunOnUi(() =>
            {
                if (!_exiting)
                {
                    _osd.ShowBrightness(e.Percent);
                }
            });
        }
    }

    private void OnGestureMenuItemClick(object? sender, EventArgs e)
    {
        _controller.ToggleGesture();
    }

    private void OnAutoMenuItemClick(object? sender, EventArgs e)
    {
        _controller.ToggleAutoBrightness();
    }

    private void OnStartupMenuItemClick(object? sender, EventArgs e)
    {
        if (!_controller.SetStartWithWindows(!_controller.StartWithWindows))
        {
            ShowWarning(
                "Windows did not accept the per-user startup entry. You can still launch Webcam Brightness manually or create a shortcut in your Startup folder.");
        }
    }

    private void OnOsdMenuItemClick(object? sender, EventArgs e)
    {
        _controller.SetShowOsd(!_controller.ShowOsd);
    }

    private void OnDiagnosticsMenuItemClick(object? sender, EventArgs e)
    {
        _controller.WriteDiagnosticLine("Diagnostics log opened from the tray menu.");
        try
        {
            var startInfo = new ProcessStartInfo("notepad.exe")
            {
                UseShellExecute = true,
            };
            startInfo.ArgumentList.Add(_controller.DiagnosticsLogPath);
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            _controller.WriteDiagnosticLine("Could not open diagnostics log: " + ex.Message);
            ShowWarning(
                "Could not open the diagnostics log automatically. Its path is:" +
                Environment.NewLine + Environment.NewLine + _controller.DiagnosticsLogPath);
        }
    }

    private void OnHotkeyPressed()
    {
        if (!_exiting)
        {
            _controller.ToggleGesture();
        }
    }

    private void OnDisplayChanged()
    {
        if (_exiting)
        {
            return;
        }

        _displayDebounceTimer.Stop();
        _displayDebounceTimer.Start();
    }

    private void OnDisplayDebounceTick(object? sender, EventArgs e)
    {
        _displayDebounceTimer.Stop();
        if (!_exiting)
        {
            _controller.RefreshMonitors();
        }
    }

    private void OnHiddenToTray(object? sender, EventArgs e)
    {
        if (_trayHintShown || _exiting)
        {
            return;
        }

        _trayHintShown = true;
        _notifyIcon.ShowBalloonTip(
            4500,
            "Webcam Brightness is still running",
            "Use the tray icon or Ctrl+Alt+B to enable gesture control. Right-click the tray icon to exit.",
            ToolTipIcon.Info);
    }

    private void ShowMainWindow()
    {
        if (_exiting)
        {
            return;
        }

        var wasVisible = _mainForm.Visible;
        if (!wasVisible)
        {
            _mainForm.Show();
            _controller.RefreshMonitors();
        }

        if (_mainForm.WindowState == FormWindowState.Minimized)
        {
            _mainForm.WindowState = FormWindowState.Normal;
        }

        _mainForm.Activate();
        _mainForm.BringToFront();
    }

    private void RunOnUi(Action action)
    {
        if (_exiting || _mainForm.IsDisposed || !_mainForm.IsHandleCreated)
        {
            return;
        }

        if (_mainForm.InvokeRequired)
        {
            try
            {
                _mainForm.BeginInvoke(action);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }
        }
        else
        {
            action();
        }
    }

    private void UpdateUi()
    {
        if (_exiting)
        {
            return;
        }

        var c = _controller;

        _gestureItem.Text = c.IsGestureEnabled ? "Stop gesture control" : "Enable gesture control";
        _gestureItem.Checked = c.IsGestureEnabled;
        _gestureItem.Enabled = c.HasBrightnessControl || c.IsGestureEnabled;
        _autoItem.Text = c.IsAutoEnabled ? "Stop ambient auto" : "Enable ambient auto";
        _autoItem.Checked = c.IsAutoEnabled;
        _autoItem.Enabled = c.HasBrightnessControl || c.IsAutoEnabled;
        _startupItem.Checked = c.StartWithWindows;
        _osdItem.Checked = c.ShowOsd;
        var modeActive = c.IsGestureEnabled || c.IsAutoEnabled;

        var monitorSignature = string.Join(
            "|",
            c.Monitors.Select(m => $"{m.StableId}\t{m.DisplayName}"));
        if (!string.Equals(monitorSignature, _monitorMenuSignature, StringComparison.Ordinal))
        {
            _monitorMenuSignature = monitorSignature;
            _monitorMenu.DropDownItems.Clear();
            foreach (var monitor in c.Monitors)
            {
                var descriptor = monitor;
                var item = new ToolStripMenuItem(descriptor.DisplayName)
                {
                    Tag = descriptor,
                };
                item.Click += (_, _) => _controller.SelectMonitor(descriptor);
                _monitorMenu.DropDownItems.Add(item);
            }

            if (_monitorMenu.DropDownItems.Count == 0)
            {
                _monitorMenu.DropDownItems.Add(new ToolStripMenuItem("(no DDC/CI monitors found)") { Enabled = false });
            }
        }

        foreach (ToolStripItem item in _monitorMenu.DropDownItems)
        {
            if (item is ToolStripMenuItem menuItem && item.Tag is MonitorDescriptor descriptor)
            {
                menuItem.Checked = string.Equals(descriptor.StableId, c.SelectedMonitor?.StableId, StringComparison.Ordinal);
                menuItem.Enabled = !modeActive;
            }
        }

        _monitorMenu.Enabled = c.Monitors.Count > 0 && !modeActive;

        var state = c.IsGestureEnabled
            ? c.GesturePhase == GesturePhase.Adjusting ? "adjusting" : "gesture on"
            : c.IsAutoEnabled ? "auto on" : "camera off";
        var trayText = $"Webcam Brightness - {c.BrightnessPercent}% - {state}";
        _notifyIcon.Text = trayText.Length > 63 ? trayText[..63] : trayText;

        if (c.GesturePhase == GesturePhase.Faulted &&
            _lastGesturePhase != GesturePhase.Faulted &&
            !_mainForm.Visible)
        {
            var message = c.GestureMessage.Length > 240 ? c.GestureMessage[..240] : c.GestureMessage;
            _notifyIcon.ShowBalloonTip(5000, "Webcam Brightness", message, ToolTipIcon.Warning);
        }

        _lastGesturePhase = c.GesturePhase;

        if (c.AutoPhase == AutoPhase.Faulted && _lastAutoPhase != AutoPhase.Faulted && !_mainForm.Visible)
        {
            var message = c.AutoMessage.Length > 240 ? c.AutoMessage[..240] : c.AutoMessage;
            _notifyIcon.ShowBalloonTip(5000, "Webcam Brightness", message, ToolTipIcon.Warning);
        }

        if (c.IsAutoEnabled && c.AutoPhase == AutoPhase.CameraUnavailable && !_autoCameraErrorNotified)
        {
            _autoCameraErrorNotified = true;
            if (!_mainForm.Visible)
            {
                var message = c.AutoMessage.Length > 240 ? c.AutoMessage[..240] : c.AutoMessage;
                _notifyIcon.ShowBalloonTip(5000, "Webcam Brightness", message, ToolTipIcon.Warning);
            }
        }
        else if (!c.IsAutoEnabled || c.AutoPhase is AutoPhase.Calibrated or AutoPhase.Adjusting or AutoPhase.Stable)
        {
            _autoCameraErrorNotified = false;
        }

        _lastAutoPhase = c.AutoPhase;
    }

    private void ShowWarning(string message)
    {
        if (_mainForm.Visible)
        {
            MessageBox.Show(_mainForm, message, "Webcam Brightness", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else
        {
            MessageBox.Show(message, "Webcam Brightness", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnMainFormClosed(object? sender, FormClosedEventArgs e)
    {
        if (!_exiting)
        {
            ExitApplication();
        }
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        Cleanup();
        ExitThread();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
        {
            return;
        }

        _exiting = true;
        _cleanedUp = true;

        _controller.StateChanged -= OnControllerStateChanged;
        _controller.BrightnessChanged -= OnControllerBrightnessChanged;
        _mainForm.HiddenToTray -= OnHiddenToTray;
        _mainForm.FormClosed -= OnMainFormClosed;
        _messageWindow.HotkeyPressed -= OnHotkeyPressed;
        _messageWindow.DisplayChanged -= OnDisplayChanged;

        _displayDebounceTimer.Stop();
        _osd.HideNow();
        _controller.Dispose();

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _messageWindow.Dispose();
        _displayDebounceTimer.Dispose();
        _osd.Dispose();
        _trayIcon.Dispose();

        _mainForm.AllowClose();
        _mainForm.Close();
        _mainForm.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Cleanup();
        }

        base.Dispose(disposing);
    }
}
