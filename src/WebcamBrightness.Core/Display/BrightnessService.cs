namespace WebcamBrightness.Core.Display;

public enum BrightnessChangeSource
{
    Initial,
    Manual,
    Gesture,
    Auto,
}

public sealed class BrightnessChangedEventArgs : EventArgs
{
    public BrightnessChangedEventArgs(int percent, BrightnessChangeSource source)
    {
        Percent = percent;
        Source = source;
    }

    public int Percent { get; }
    public BrightnessChangeSource Source { get; }
}

/// <summary>
/// Applies coalesced, rate-limited DDC/CI writes on one background thread. The
/// user-session UI and gesture worker only update the latest desired brightness;
/// slow monitor I/O never runs on the UI or camera thread.
/// </summary>
public sealed class BrightnessService : IDisposable
{
    /// <summary>DDC/CI is slow; never send more than one write per this interval.</summary>
    public const int MinimumWriteIntervalMilliseconds = 120;

    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Thread _worker;
    private DdcBrightnessDevice? _device;
    private MonitorDescriptor? _monitor;
    private int _desiredPercent;
    private int _reportedPercent;
    private int _lastWrittenPercent = -1;
    private BrightnessChangeSource _pendingSource;
    private long _lastWriteTick = -1_000_000;
    private string? _lastFault;
    private bool _disposed;

    public BrightnessService()
    {
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "WebcamBrightness DDC/CI writer",
        };
        _worker.Start();
    }

    public event EventHandler<BrightnessChangedEventArgs>? BrightnessChanged;

    /// <summary>Raised when the selected monitor could not be opened or written to.</summary>
    public event EventHandler<string>? Faulted;

    public MonitorDescriptor? SelectedMonitor
    {
        get
        {
            lock (_gate)
            {
                return _monitor;
            }
        }
    }

    public bool HasDevice
    {
        get
        {
            lock (_gate)
            {
                return _device is not null;
            }
        }
    }

    public int ReportedPercent
    {
        get
        {
            lock (_gate)
            {
                return _reportedPercent;
            }
        }
    }

    public string? LastFault
    {
        get
        {
            lock (_gate)
            {
                return _lastFault;
            }
        }
    }

    /// <summary>
    /// Opens the selected monitor and makes its current brightness the baseline.
    /// A null descriptor simply disconnects the current monitor.
    /// </summary>
    public bool SelectMonitor(MonitorDescriptor? monitor)
    {
        DdcBrightnessDevice? opened = null;
        string? openError = null;

        if (monitor is not null)
        {
            try
            {
                opened = DdcBrightnessDevice.Open(monitor);
            }
            catch (Exception ex)
            {
                openError = ex.Message;
            }

            if (opened is null && openError is null)
            {
                openError = "The selected monitor did not accept a DDC/CI brightness query.";
            }
        }

        DdcBrightnessDevice? previous;
        BrightnessChangedEventArgs? initialChange = null;
        lock (_gate)
        {
            if (_disposed)
            {
                opened?.Dispose();
                return false;
            }

            previous = _device;
            _device = opened;
            _monitor = monitor;
            _lastWrittenPercent = -1;
            _lastFault = openError;
            _lastWriteTick = -1_000_000;

            if (opened is not null)
            {
                _reportedPercent = BrightnessMath.RawToPercent(
                    opened.CurrentRaw,
                    opened.MinimumRaw,
                    opened.MaximumRaw);
                _desiredPercent = _reportedPercent;
                _lastWrittenPercent = _reportedPercent;
                _pendingSource = BrightnessChangeSource.Initial;
                initialChange = new BrightnessChangedEventArgs(_reportedPercent, BrightnessChangeSource.Initial);
            }
        }

        previous?.Dispose();

        if (initialChange is not null)
        {
            BrightnessChanged?.Invoke(this, initialChange);
        }

        if (openError is not null && monitor is not null)
        {
            Faulted?.Invoke(this, openError);
        }

        return opened is not null;
    }

    /// <summary>Queues a new brightness target. The last request wins and older queued targets are skipped.</summary>
    public void SetPercent(int percent, BrightnessChangeSource source)
    {
        var target = BrightnessMath.ClampControlledPercent(percent);
        lock (_gate)
        {
            if (_disposed || _device is null)
            {
                return;
            }

            if (_desiredPercent == target && _lastWrittenPercent == target)
            {
                return;
            }

            _desiredPercent = target;
            _pendingSource = source;
        }

        _wake.Set();
    }

    private void WorkerLoop()
    {
        var handles = new WaitHandle[] { _wake, _cancellation.Token.WaitHandle };
        while (!_cancellation.IsCancellationRequested)
        {
            var signaled = WaitHandle.WaitAny(handles);
            if (signaled != 0 || _cancellation.IsCancellationRequested)
            {
                break;
            }

            ApplyRequests();
        }
    }

    private void ApplyRequests()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            lock (_gate)
            {
                if (_disposed || _device is null || _desiredPercent == _lastWrittenPercent)
                {
                    return;
                }
            }

            var elapsed = Environment.TickCount64 - Volatile.Read(ref _lastWriteTick);
            var wait = MinimumWriteIntervalMilliseconds - elapsed;
            if (wait > 0 && _cancellation.Token.WaitHandle.WaitOne((int)wait))
            {
                return;
            }

            DdcBrightnessDevice? failedDevice = null;
            BrightnessChangedEventArgs? change = null;
            string? fault = null;

            lock (_gate)
            {
                if (_disposed || _device is null)
                {
                    return;
                }

                var target = _desiredPercent;
                if (target == _lastWrittenPercent)
                {
                    return;
                }

                var source = _pendingSource;
                var raw = BrightnessMath.PercentToRaw(target, _device.MinimumRaw, _device.MaximumRaw);

                bool succeeded;
                try
                {
                    succeeded = _device.TrySet(raw);
                }
                catch (Exception)
                {
                    succeeded = false;
                }

                if (succeeded)
                {
                    _lastWrittenPercent = target;
                    _reportedPercent = BrightnessMath.RawToPercent(raw, _device.MinimumRaw, _device.MaximumRaw);
                    _lastFault = null;
                    Volatile.Write(ref _lastWriteTick, Environment.TickCount64);
                    change = new BrightnessChangedEventArgs(_reportedPercent, source);
                }
                else
                {
                    failedDevice = _device;
                    _device = null;
                    fault = "Could not write brightness over DDC/CI. Refresh the monitor list or reconnect the HDMI cable.";
                    _lastFault = fault;
                }
            }

            if (failedDevice is not null)
            {
                failedDevice.Dispose();
                Faulted?.Invoke(this, fault!);
                return;
            }

            if (change is not null)
            {
                BrightnessChanged?.Invoke(this, change);
            }

            lock (_gate)
            {
                if (_device is null || _desiredPercent == _lastWrittenPercent)
                {
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
        DdcBrightnessDevice? device;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            device = _device;
            _device = null;
            _monitor = null;
        }

        _cancellation.Cancel();
        _wake.Set();
        device?.Dispose();

        if (Thread.CurrentThread != _worker)
        {
            _worker.Join(2000);
            _wake.Dispose();
            _cancellation.Dispose();
        }
    }
}
