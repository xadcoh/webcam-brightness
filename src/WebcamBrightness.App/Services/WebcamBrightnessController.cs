using WebcamBrightness.Core.Configuration;
using WebcamBrightness.Core.Display;

namespace WebcamBrightness.App.Services;

/// <summary>
/// User-session coordinator for monitor selection, the DDC/CI writer, and the
/// camera gesture worker. Events may be raised from background threads, so UI
/// subscribers must marshal to their own UI thread.
/// </summary>
public sealed class WebcamBrightnessController : IDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly BrightnessService _brightness;
    private readonly AppDiagnosticsLog _diagnostics = new();
    private readonly List<MonitorDescriptor> _monitors = [];
    private MonitorDescriptor? _selectedMonitor;
    private GestureWorker? _gestureWorker;
    private AmbientAutoWorker? _autoWorker;
    private GesturePhase _gesturePhase = GesturePhase.Stopped;
    private string _gestureMessage = "Gesture control is off. The camera is released.";
    private AutoPhase _autoPhase = AutoPhase.Stopped;
    private string _autoMessage = "Ambient auto is off. The webcam is not being used.";
    private string? _monitorEnumerationError;
    private bool _gestureEnabled;
    private bool _autoEnabled;
    private bool _startWithWindows;
    private bool _disposed;

    public WebcamBrightnessController(SettingsStore? settingsStore = null)
    {
        _diagnostics.StartSession();
        DdcDiagnostics.Sink = _diagnostics.Write;
        _diagnostics.Write($"Application version: {typeof(WebcamBrightnessController).Assembly.GetName().Version}");
        _settingsStore = settingsStore ?? new SettingsStore();
        _settings = _settingsStore.Load();
        _startWithWindows = StartupRegistration.IsEnabled();
        _brightness = new BrightnessService();
        _brightness.BrightnessChanged += OnBrightnessChanged;
        _brightness.Faulted += OnBrightnessFaulted;

        RefreshMonitors();
    }

    /// <summary>Raised after any property exposed by this controller may have changed.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised after a DDC/CI write (or initial monitor read) succeeds.</summary>
    public event EventHandler<BrightnessChangedEventArgs>? BrightnessChanged;

    public IReadOnlyList<MonitorDescriptor> Monitors => _monitors;

    public MonitorDescriptor? SelectedMonitor => _selectedMonitor;

    public int BrightnessPercent => _brightness.ReportedPercent;

    public bool HasBrightnessControl => _brightness.HasDevice;

    public string? BrightnessFault => _brightness.LastFault;

    public string? MonitorEnumerationError => _monitorEnumerationError;

    public bool IsGestureEnabled => _gestureEnabled;

    public GesturePhase GesturePhase => _gesturePhase;

    public string GestureMessage => _gestureMessage;

    public int CameraIndex => _settings.CameraIndex;

    public bool StartWithWindows => _startWithWindows;

    public bool ShowOsd => _settings.ShowOsd;

    public double GestureGain => _settings.GestureGain;

    public int TargetFps => _settings.TargetFps;

    public string DiagnosticsLogPath => _diagnostics.FilePath;

    public bool IsAutoEnabled => _autoEnabled;

    public AutoPhase AutoPhase => _autoPhase;

    public string AutoMessage => _autoMessage;

    public int AutoIntervalSeconds => _settings.AutoIntervalSeconds;

    public double AutoSensitivity => _settings.AutoSensitivity;

    public string BrightnessStatus
    {
        get
        {
            if (_selectedMonitor is null)
            {
                return _monitorEnumerationError is not null
                    ? "Monitor enumeration failed: " + _monitorEnumerationError
                    : "No DDC/CI-capable monitor responded. Check DDC/CI and HDMI, click Refresh; if it still fails, open the diagnostics log from the tray menu.";
            }

            if (HasBrightnessControl)
            {
                return _selectedMonitor.DisplayName;
            }

            return BrightnessFault ?? "The selected monitor did not accept a DDC/CI brightness query. Click Refresh to retry.";
        }
    }

    /// <summary>Re-enumerates displays and keeps (or picks) a DDC/CI-capable target.</summary>
    public void RefreshMonitors()
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlyList<MonitorDescriptor> discovered;
        _diagnostics.Write("RefreshMonitors requested.");
        try
        {
            discovered = MonitorCatalog.Enumerate();
            _monitorEnumerationError = null;
        }
        catch (Exception ex)
        {
            discovered = [];
            _monitorEnumerationError = ex.Message;
            _diagnostics.Write($"MonitorCatalog.Enumerate threw {ex.GetType().Name}: {ex.Message}");
        }

        _monitors.Clear();
        _monitors.AddRange(discovered);
        _diagnostics.Write(
            $"Enumeration produced {_monitors.Count} brightness-capable monitor(s): " +
            string.Join("; ", _monitors.Select(m => $"{m.FriendlyName} [{m.StableId}]")));

        MonitorDescriptor? target = null;
        if (_selectedMonitor is not null)
        {
            target = _monitors.FirstOrDefault(m => m.StableId == _selectedMonitor.StableId);
        }

        if (target is null && !string.IsNullOrWhiteSpace(_settings.TargetMonitorId))
        {
            target = _monitors.FirstOrDefault(m => m.StableId == _settings.TargetMonitorId);
        }

        // Prefer an external/non-primary panel when the stored target is gone.
        target ??= _monitors.FirstOrDefault(m => !m.IsPrimary) ?? _monitors.FirstOrDefault();

        var selectionChanged = !string.Equals(target?.StableId, _selectedMonitor?.StableId, StringComparison.Ordinal);
        _selectedMonitor = target;
        if (target is not null)
        {
            _settings.TargetMonitorId = target.StableId;
            _settingsStore.Save(_settings);
        }

        _diagnostics.Write(
            target is null
                ? "No target monitor selected."
                : $"Selected target '{target.FriendlyName}' device='{target.DeviceName}' id='{target.StableId}' raw={target.CurrentRaw} ({target.MinimumRaw}..{target.MaximumRaw}).");
        var opened = _brightness.SelectMonitor(target);
        _diagnostics.Write(
            opened
                ? "Brightness device opened successfully."
                : target is null ? "No monitor to open." : "Brightness device could not be opened for the selected target.");

        if (_gestureEnabled && !_brightness.HasDevice)
        {
            StopGestureInternal("Gesture control stopped because DDC/CI is unavailable.");
        }

        if (_autoEnabled && (!_brightness.HasDevice || selectionChanged))
        {
            StopAutoInternal(
                selectionChanged
                    ? "Ambient auto stopped because the output monitor changed."
                    : "Ambient auto stopped because DDC/CI is unavailable.");
        }

        if (selectionChanged && !_gestureEnabled)
        {
            _gesturePhase = GesturePhase.Stopped;
            _gestureMessage = "Gesture control is off. The camera is released.";
        }

        OnStateChanged();
    }

    public void SelectMonitor(MonitorDescriptor monitor)
    {
        if (_disposed || !_monitors.Any(m => m.StableId == monitor.StableId))
        {
            return;
        }

        _selectedMonitor = monitor;
        _diagnostics.Write($"SelectMonitor: '{monitor.FriendlyName}' id='{monitor.StableId}'.");
        _settings.TargetMonitorId = monitor.StableId;
        if (_autoEnabled)
        {
            StopAutoInternal("Ambient auto stopped because the output monitor changed.");
        }

        _settingsStore.Save(_settings);
        _brightness.SelectMonitor(monitor);

        if (_gestureEnabled && !_brightness.HasDevice)
        {
            StopGestureInternal("Gesture control stopped because DDC/CI is unavailable.");
        }

        OnStateChanged();
    }

    public void SetBrightnessPercent(int percent)
    {
        if (_disposed)
        {
            return;
        }

        _brightness.SetPercent(percent, BrightnessChangeSource.Manual);
    }

    public void ToggleGesture()
    {
        if (_gestureEnabled)
        {
            StopGesture();
        }
        else
        {
            StartGesture();
        }
    }

    public void ToggleAutoBrightness()
    {
        if (_autoEnabled)
        {
            StopAutoBrightness();
        }
        else
        {
            StartAutoBrightness();
        }
    }

    public void StartAutoBrightness()
    {
        if (_disposed || _autoEnabled)
        {
            return;
        }

        if (_gestureEnabled)
        {
            StopGestureInternal("Gesture control stopped because ambient auto was enabled.");
        }

        DisposePreviousAutoWorker();

        if (_selectedMonitor is null || !_brightness.HasDevice)
        {
            _autoPhase = AutoPhase.Faulted;
            _autoMessage = "Select a working DDC/CI monitor before enabling ambient auto.";
            OnStateChanged();
            return;
        }

        var options = new AmbientAutoWorkerOptions
        {
            CameraIndex = _settings.CameraIndex,
            IntervalSeconds = _settings.AutoIntervalSeconds,
            Sensitivity = _settings.AutoSensitivity,
            MinimumPercent = _settings.AutoMinimumPercent,
            MaximumPercent = _settings.AutoMaximumPercent,
            BiasPercent = _settings.AutoBiasPercent,
            DeadbandPercent = _settings.AutoDeadbandPercent,
            MaxStepPercent = _settings.AutoMaxStepPercent,
            Exposure = _settings.AutoExposure,
            RoiTopFraction = _settings.AutoRoiTopFraction,
        };
        var worker = new AmbientAutoWorker(
            options,
            percent => _brightness.SetPercent(percent, BrightnessChangeSource.Auto),
            () => _brightness.ReportedPercent,
            message => _diagnostics.Write("[AmbientAuto] " + message));
        worker.StatusChanged += status => OnAutoWorkerStatus(worker, status);

        _autoWorker = worker;
        _autoEnabled = true;
        _autoPhase = AutoPhase.Starting;
        _autoMessage = "Ambient auto is starting…";
        OnStateChanged();
        worker.Start();
    }

    public void StopAutoBrightness()
    {
        if (_disposed)
        {
            return;
        }

        StopAutoInternal("Ambient auto is off. The webcam is not being used.");
        OnStateChanged();
    }

    public void StartGesture()
    {
        if (_disposed || _gestureEnabled)
        {
            return;
        }

        if (_autoEnabled)
        {
            StopAutoInternal("Ambient auto stopped because gesture control was enabled.");
        }

        DisposePreviousWorker();

        if (_selectedMonitor is null || !_brightness.HasDevice)
        {
            _gesturePhase = GesturePhase.Faulted;
            _gestureMessage = "Select a working DDC/CI monitor before enabling gesture control.";
            OnStateChanged();
            return;
        }

        var worker = new GestureWorker(
            _settings.CameraIndex,
            _settings.TargetFps,
            (float)_settings.GestureGain,
            percent => _brightness.SetPercent(percent, BrightnessChangeSource.Gesture),
            () => _brightness.ReportedPercent);
        worker.StatusChanged += status => OnGestureWorkerStatus(worker, status);

        _gestureWorker = worker;
        _gestureEnabled = true;
        _gesturePhase = GesturePhase.Starting;
        _gestureMessage = "Starting the camera and loading the hand model…";
        OnStateChanged();
        worker.Start();
    }

    public void StopGesture()
    {
        if (_disposed)
        {
            return;
        }

        StopGestureInternal("Gesture control is off. The camera was released.");
        OnStateChanged();
    }

    public void SetCameraIndex(int index)
    {
        index = Math.Clamp(index, 0, 20);
        if (_disposed || _settings.CameraIndex == index)
        {
            return;
        }

        if (_gestureEnabled)
        {
            StopGestureInternal("Camera changed. Gesture control is off and the previous camera was released.");
        }

        if (_autoEnabled)
        {
            StopAutoInternal("Camera changed. Ambient auto is off and the previous camera was released.");
        }

        _settings.CameraIndex = index;
        _settingsStore.Save(_settings);
        OnStateChanged();
    }

    public bool SetStartWithWindows(bool enabled)
    {
        if (_disposed)
        {
            return false;
        }

        if (!StartupRegistration.SetEnabled(enabled))
        {
            return false;
        }

        _startWithWindows = enabled;
        OnStateChanged();
        return true;
    }

    public void SetShowOsd(bool enabled)
    {
        if (_disposed || _settings.ShowOsd == enabled)
        {
            return;
        }

        _settings.ShowOsd = enabled;
        _settingsStore.Save(_settings);
        OnStateChanged();
    }

    public void SetAutoIntervalSeconds(int seconds)
    {
        seconds = Math.Clamp(seconds, 5, 3600);
        if (_disposed || _settings.AutoIntervalSeconds == seconds)
        {
            return;
        }

        if (_autoEnabled)
        {
            StopAutoInternal("Interval changed. Ambient auto stopped; enable it again to use the new interval.");
        }

        _settings.AutoIntervalSeconds = seconds;
        _settingsStore.Save(_settings);
        OnStateChanged();
    }

    public void SetAutoSensitivity(double sensitivity)
    {
        sensitivity = Math.Round(Math.Clamp(sensitivity, 2.0, 24.0), 1);
        if (_disposed || Math.Abs(_settings.AutoSensitivity - sensitivity) < 0.0001)
        {
            return;
        }

        if (_autoEnabled)
        {
            StopAutoInternal("Sensitivity changed. Ambient auto stopped; enable it again to use the new sensitivity.");
        }

        _settings.AutoSensitivity = sensitivity;
        _settingsStore.Save(_settings);
        OnStateChanged();
    }

    public void WriteDiagnosticLine(string message)
    {
        _diagnostics.Write(message);
    }

    private void OnGestureWorkerStatus(GestureWorker worker, GestureStatus status)
    {
        if (_disposed || !ReferenceEquals(_gestureWorker, worker))
        {
            return;
        }

        _gesturePhase = status.Phase;
        _gestureMessage = status.Message;

        if (status.Phase is GesturePhase.Faulted or GesturePhase.Stopped)
        {
            _gestureEnabled = false;
        }

        OnStateChanged();
    }

    private void OnAutoWorkerStatus(AmbientAutoWorker worker, AutoBrightnessStatus status)
    {
        if (_disposed || !ReferenceEquals(_autoWorker, worker))
        {
            return;
        }

        _autoPhase = status.Phase;
        _autoMessage = status.Message;
        _diagnostics.Write($"[Auto status] {status.Phase}: {status.Message}");

        if (status.Phase is AutoPhase.Faulted or AutoPhase.Stopped)
        {
            _autoEnabled = false;
        }

        OnStateChanged();
    }

    private void OnBrightnessChanged(object? sender, BrightnessChangedEventArgs e)
    {
        OnBrightnessChangedEvent(e);
    }

    private void OnBrightnessChangedEvent(BrightnessChangedEventArgs e)
    {
        try
        {
            BrightnessChanged?.Invoke(this, e);
        }
        catch (Exception)
        {
            // Listener failures must not break the DDC/CI writer.
        }

        OnStateChanged();
    }

    private void OnBrightnessFaulted(object? sender, string message)
    {
        if (_disposed)
        {
            return;
        }

        _diagnostics.Write("DDC/CI fault: " + message);
        if (_gestureEnabled)
        {
            StopGestureInternal("Gesture control stopped because DDC/CI is unavailable: " + message);
        }

        if (_autoEnabled)
        {
            StopAutoInternal("Ambient auto stopped because DDC/CI is unavailable: " + message);
        }

        OnStateChanged();
    }

    private void StopGestureInternal(string message)
    {
        var worker = _gestureWorker;
        _gestureWorker = null;
        _gestureEnabled = false;
        _gesturePhase = GesturePhase.Stopped;
        _gestureMessage = message;

        if (worker is null)
        {
            return;
        }

        worker.Stop();
        worker.Dispose();
    }

    private void DisposePreviousWorker()
    {
        var previous = _gestureWorker;
        _gestureWorker = null;
        if (previous is null)
        {
            return;
        }

        previous.Stop();
        previous.Dispose();
    }

    private void StopAutoInternal(string message)
    {
        var worker = _autoWorker;
        _autoWorker = null;
        _autoEnabled = false;
        _autoPhase = AutoPhase.Stopped;
        _autoMessage = message;

        if (worker is null)
        {
            return;
        }

        worker.Stop();
        worker.Dispose();
    }

    private void DisposePreviousAutoWorker()
    {
        var previous = _autoWorker;
        _autoWorker = null;
        if (previous is null)
        {
            return;
        }

        previous.Stop();
        previous.Dispose();
    }

    private void OnStateChanged()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception)
        {
            // A UI listener must not be able to kill a worker thread.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var worker = _gestureWorker;
        _gestureWorker = null;
        worker?.Stop();
        worker?.Dispose();

        var autoWorker = _autoWorker;
        _autoWorker = null;
        autoWorker?.Stop();
        autoWorker?.Dispose();

        _brightness.BrightnessChanged -= OnBrightnessChanged;
        _brightness.Faulted -= OnBrightnessFaulted;
        _brightness.Dispose();
        _settingsStore.Save(_settings);
        _diagnostics.Write("Application controller disposed.");
    }
}
