using System.Diagnostics;
using OpenCvSharp;
using WebcamBrightness.Core.Lighting;

namespace WebcamBrightness.App.Services;

public enum AutoPhase
{
    Stopped,
    Starting,
    Sampling,
    Calibrated,
    Adjusting,
    Confirming,
    Stable,
    CameraUnavailable,
    Faulted,
}

public sealed record AutoBrightnessStatus(
    AutoPhase Phase,
    string Message,
    double? AmbientLuminance,
    int? DesiredPercent);

public sealed record AmbientAutoWorkerOptions
{
    public int CameraIndex { get; init; }
    public int IntervalSeconds { get; init; } = 20;
    public double Sensitivity { get; init; } = 12.0;
    public int MinimumPercent { get; init; } = 20;
    public int MaximumPercent { get; init; } = 100;
    public double BiasPercent { get; init; }
    public double DeadbandPercent { get; init; } = 4.0;
    public double MaxStepPercent { get; init; } = 10.0;
    public double Exposure { get; init; } = -5.0;
    public double RoiTopFraction { get; init; } = 0.35;
}

/// <summary>
/// Periodically opens the webcam, takes a short burst of low-resolution frames
/// with locked exposure, computes a luminance summary, then releases the
/// camera before waiting for the next interval. It applies only bounded,
/// confirmed brightness steps through the shared rate-limited DDC/CI service.
/// </summary>
public sealed class AmbientAutoWorker : IDisposable
{
    private const int WarmupFrames = 6;
    private const int SampleFrames = 5;
    private readonly AmbientAutoWorkerOptions _options;
    private readonly Action<int> _requestBrightness;
    private readonly Func<int> _getBrightness;
    private readonly Action<string>? _log;
    private readonly object _gate = new();
    private CancellationTokenSource? _cancellation;
    private Thread? _thread;
    private bool _disposed;

    public AmbientAutoWorker(
        AmbientAutoWorkerOptions options,
        Action<int> requestBrightness,
        Func<int> getBrightness,
        Action<string>? log = null)
    {
        _options = options;
        _requestBrightness = requestBrightness;
        _getBrightness = getBrightness;
        _log = log;
    }

    public event Action<AutoBrightnessStatus>? StatusChanged;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _thread?.IsAlive == true;
            }
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is not null)
            {
                return;
            }

            _cancellation = new CancellationTokenSource();
            _thread = new Thread(() => Run(_cancellation.Token))
            {
                IsBackground = true,
                Name = "WebcamBrightness ambient auto",
            };
            _thread.Start();
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cancellation;
        lock (_gate)
        {
            cancellation = _cancellation;
        }

        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Run(CancellationToken token)
    {
        AmbientBrightnessPolicy? policy = null;
        try
        {
            Report(
                AutoPhase.Starting,
                $"Ambient auto is on. It checks the room light every {_options.IntervalSeconds} s; the webcam is released between checks.");

            while (!token.IsCancellationRequested)
            {
                Report(AutoPhase.Sampling, "Checking ambient light through the webcam…");
                var probe = ProbeOnce(token);
                if (!probe.Success)
                {
                    _log?.Invoke("probe failed: " + probe.Error);
                    Report(
                        AutoPhase.CameraUnavailable,
                        $"{probe.Error} Retrying in {_options.IntervalSeconds} s.",
                        null,
                        null);
                }
                else
                {
                    policy ??= new AmbientBrightnessPolicy(new AutoBrightnessOptions
                    {
                        Sensitivity = _options.Sensitivity,
                        DeadbandPercent = _options.DeadbandPercent,
                        MaxStepPercent = _options.MaxStepPercent,
                        ConfirmationSamples = 2,
                        SmoothingAlpha = 0.5,
                        MinimumPercent = _options.MinimumPercent,
                        MaximumPercent = _options.MaximumPercent,
                        BiasPercent = _options.BiasPercent,
                    });

                    var current = Math.Clamp(_getBrightness(), 0, 100);
                    var decision = policy.Process(probe.Luminance, current);
                    _log?.Invoke(
                        $"light={probe.Luminance:F1} (clipped={probe.ClippedFraction:P1}, frames={probe.ValidFrames}) " +
                        $"current={current}% anchor={decision.AnchorPercent}%@{decision.AnchorLuminance:F1} " +
                        $"smoothed={decision.SmoothedLuminance:F1} desired={decision.DesiredPercent}% " +
                        $"kind={decision.Kind} requested={(decision.RequestedPercent is int ? decision.RequestedPercent + "%" : "-")}");

                    switch (decision.Kind)
                    {
                        case AutoDecisionKind.Calibration:
                            Report(
                                AutoPhase.Calibrated,
                                $"Calibrated at {decision.AnchorPercent}% (ambient light level {probe.Luminance:F0}). Next check in {_options.IntervalSeconds} s.",
                                probe.Luminance,
                                decision.DesiredPercent);
                            break;
                        case AutoDecisionKind.Adjust when decision.RequestedPercent is int requested:
                            _requestBrightness(requested);
                            Report(
                                AutoPhase.Adjusting,
                                $"Ambient light {probe.Luminance:F0} → set brightness to {requested}% (aiming for {decision.DesiredPercent}%).",
                                probe.Luminance,
                                decision.DesiredPercent);
                            break;
                        case AutoDecisionKind.Confirming:
                            Report(
                                AutoPhase.Confirming,
                                $"Ambient light changed to {probe.Luminance:F0}; waiting for one more confirmation before adjusting.",
                                probe.Luminance,
                                decision.DesiredPercent);
                            break;
                        default:
                            Report(
                                AutoPhase.Stable,
                                $"Ambient light {probe.Luminance:F0}; keeping brightness at {current}% (target {decision.DesiredPercent}%).",
                                probe.Luminance,
                                decision.DesiredPercent);
                            break;
                    }
                }

                WaitForNextCheck(token);
            }

            Report(AutoPhase.Stopped, "Ambient auto is off. The webcam is released.", null, null);
        }
        catch (OperationCanceledException)
        {
            Report(AutoPhase.Stopped, "Ambient auto is off. The webcam is released.", null, null);
        }
        catch (Exception ex)
        {
            _log?.Invoke("fatal worker error: " + ex);
            Report(AutoPhase.Faulted, ex.Message, null, null);
        }
    }

    private void WaitForNextCheck(CancellationToken token)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!token.IsCancellationRequested && stopwatch.Elapsed < TimeSpan.FromSeconds(_options.IntervalSeconds))
        {
            token.WaitHandle.WaitOne(250);
        }
    }

    private ProbeResult ProbeOnce(CancellationToken token)
    {
        VideoCapture? capture = null;
        var backend = VideoCaptureAPIs.ANY;
        try
        {
            capture = OpenCamera(_options.CameraIndex, out backend);
            if (capture is null)
            {
                return ProbeResult.Failed(
                    $"Could not open camera {_options.CameraIndex}. Close other apps using the webcam or try another camera number.");
            }

            ConfigureExposure(capture, backend);
            using var frame = new Mat();

            // Let the sensor apply the exposure setting and discard stale frames
            // from before the setting took effect.
            for (var i = 0; i < WarmupFrames; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!capture.Read(frame) || frame.Empty())
                {
                    return ProbeResult.Failed("The camera did not return a frame.");
                }
            }

            var luminances = new List<double>(SampleFrames);
            var clipped = 0.0;
            for (var i = 0; i < SampleFrames; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!capture.Read(frame) || frame.Empty())
                {
                    break;
                }

                var sample = AmbientLightAnalyzer.Analyze(frame, _options.RoiTopFraction);
                if (sample.IsUsable)
                {
                    luminances.Add(sample.Luminance);
                    clipped += sample.ClippedFraction;
                }
            }

            if (luminances.Count == 0)
            {
                return ProbeResult.Failed(
                    "The camera returned only black frames. A covered lens, closed lid, or camera privacy shutter cannot measure light.");
            }

            luminances.Sort();
            var median = luminances[luminances.Count / 2];
            return new ProbeResult(
                true,
                median,
                clipped / luminances.Count,
                luminances.Count,
                null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log?.Invoke("probe exception: " + ex.Message);
            return ProbeResult.Failed("The camera check failed: " + ex.Message);
        }
        finally
        {
            if (capture is not null && backend == VideoCaptureAPIs.DSHOW)
            {
                RestoreCameraAutoExposure(capture);
            }

            try
            {
                capture?.Release();
            }
            catch (Exception)
            {
            }

            capture?.Dispose();
        }
    }

    /// <summary>
    /// The fixed exposure is only for our measurement frames. Always hand the
    /// webcam back in automatic-exposure mode before releasing it; otherwise UVC
    /// camera settings can persist and leave every other camera app looking dark
    /// after ambient auto stops.
    /// </summary>
    private void RestoreCameraAutoExposure(VideoCapture capture)
    {
        try
        {
            // DirectShow: 0.75 selects automatic exposure (0.25 is manual).
            var restored = capture.Set(VideoCaptureProperties.AutoExposure, 0.75);
            if (!restored)
            {
                Thread.Sleep(60);
                restored = capture.Set(VideoCaptureProperties.AutoExposure, 0.75);
            }

            var autoReadback = capture.Get(VideoCaptureProperties.AutoExposure);
            var exposureReadback = capture.Get(VideoCaptureProperties.Exposure);
            _log?.Invoke(
                $"restore camera auto exposure: Set(AutoExposure=0.75) -> {restored}; " +
                $"readback auto={autoReadback:F2}, exposure={exposureReadback:F2}");
        }
        catch (Exception ex)
        {
            _log?.Invoke("failed to restore camera auto exposure: " + ex.Message);
        }
    }

    private void ConfigureExposure(VideoCapture capture, VideoCaptureAPIs backend)
    {
        if (backend != VideoCaptureAPIs.DSHOW)
        {
            _log?.Invoke(
                $"camera backend is {backend}; manual exposure lock only works reliably on DirectShow, so ambient readings may be less responsive.");
            return;
        }

        var manualSet = capture.Set(VideoCaptureProperties.AutoExposure, 0.25);
        var exposureSet = capture.Set(VideoCaptureProperties.Exposure, _options.Exposure);
        var autoReadback = capture.Get(VideoCaptureProperties.AutoExposure);
        var exposureReadback = capture.Get(VideoCaptureProperties.Exposure);
        _log?.Invoke(
            $"camera backend=DSHOW; AutoExposure=0.25 set={manualSet}, Exposure={_options.Exposure:F1} set={exposureSet}, " +
            $"readback auto={autoReadback:F2}, exposure={exposureReadback:F2}");
        if (!manualSet || !exposureSet)
        {
            _log?.Invoke("the camera driver reported that manual exposure could not be set; readings may still be auto-exposed.");
        }
    }

    private static VideoCapture? OpenCamera(int cameraIndex, out VideoCaptureAPIs backend)
    {
        VideoCaptureAPIs[] backends = [VideoCaptureAPIs.DSHOW, VideoCaptureAPIs.MSMF, VideoCaptureAPIs.ANY];
        foreach (var candidateBackend in backends)
        {
            var candidate = new VideoCapture();
            try
            {
                if (!candidate.Open(cameraIndex, candidateBackend))
                {
                    candidate.Dispose();
                    continue;
                }

                candidate.Set(VideoCaptureProperties.FrameWidth, 320);
                candidate.Set(VideoCaptureProperties.FrameHeight, 240);
                candidate.Set(VideoCaptureProperties.Fps, 30);
                backend = candidateBackend;
                return candidate;
            }
            catch (Exception)
            {
                candidate.Dispose();
            }
        }

        backend = VideoCaptureAPIs.ANY;
        return null;
    }

    private void Report(
        AutoPhase phase,
        string message,
        double? luminance = null,
        int? desiredPercent = null)
    {
        try
        {
            StatusChanged?.Invoke(new AutoBrightnessStatus(phase, message, luminance, desiredPercent));
        }
        catch (Exception)
        {
            // A UI listener must never be able to kill the worker thread.
        }
    }

    public void Dispose()
    {
        Thread? thread;
        CancellationTokenSource? cancellation;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            thread = _thread;
            cancellation = _cancellation;
        }

        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (thread is not null && thread != Thread.CurrentThread)
        {
            thread.Join(2500);
        }

        if (thread is null || !thread.IsAlive)
        {
            cancellation?.Dispose();
            lock (_gate)
            {
                _thread = null;
                _cancellation = null;
            }
        }
    }

    private sealed record ProbeResult(
        bool Success,
        double Luminance,
        double ClippedFraction,
        int ValidFrames,
        string? Error)
    {
        public static ProbeResult Failed(string error) => new(false, 0, 0, 0, error);
    }
}
