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
    private readonly List<MonitorDescriptor> _monitors = [];
    private MonitorDescriptor? _selectedMonitor;
    private GestureWorker? _gestureWorker;
    private GesturePhase _gesturePhase = GesturePhase.Stopped;
    private string _gestureMessage = "Gesture control is off. The camera is released.";
    private string? _monitorEnumerationError;
    private bool _gestureEnabled;
    private bool _startWithWindows;
    private bool _disposed;

    public WebcamBrightnessController(SettingsStore? settingsStore = null)
    {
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

    public string BrightnessStatus
    {
        get
        {
            if (_selectedMonitor is null)
            {
                return _monitorEnumerationError
                       ?? "No DDC/CI brightness-capable monitor found. Enable DDC/CI in the monitor menu, check the HDMI connection, then click Refresh.";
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
        try
        {
            discovered = MonitorCatalog.Enumerate();
            _monitorEnumerationError = null;
        }
        catch (Exception ex)
        {
            discovered = [];
            _monitorEnumerationError = ex.Message;
        }

        _monitors.Clear();
        _monitors.AddRange(discovered);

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

        _brightness.SelectMonitor(target);

        if (_gestureEnabled && !_brightness.HasDevice)
        {
            StopGestureInternal("Gesture control stopped because DDC/CI is unavailable.");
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
        _settings.TargetMonitorId = monitor.StableId;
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

    public void StartGesture()
    {
        if (_disposed || _gestureEnabled)
        {
            return;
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

        if (_gestureEnabled)
        {
            StopGestureInternal("Gesture control stopped because DDC/CI is unavailable: " + message);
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

        _brightness.BrightnessChanged -= OnBrightnessChanged;
        _brightness.Faulted -= OnBrightnessFaulted;
        _brightness.Dispose();
        _settingsStore.Save(_settings);
    }
}
