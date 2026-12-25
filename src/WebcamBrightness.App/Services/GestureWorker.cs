using System.Diagnostics;
using OpenCvSharp;
using WebcamBrightness.Core.Gestures;
using WebcamBrightness.Core.Vision;

namespace WebcamBrightness.App.Services;

public enum GesturePhase
{
    Stopped,
    Starting,
    Searching,
    HandDetected,
    Adjusting,
    Faulted,
}

public sealed record GestureStatus(
    GesturePhase Phase,
    string Message,
    bool IsGrabbing,
    int ExtendedFingerCount,
    double? FramesPerSecond);

/// <summary>
/// Owns the webcam and inference pipeline while gesture control is armed. All
/// capture, inference, and gesture processing happens on this worker thread.
/// The camera is released as soon as the worker stops.
/// </summary>
public sealed class GestureWorker : IDisposable
{
    private readonly int _cameraIndex;
    private readonly int _targetFps;
    private readonly float _gain;
    private readonly Action<int> _requestBrightness;
    private readonly Func<int> _getBrightness;
    private readonly int _intraOpThreads;
    private readonly object _gate = new();
    private CancellationTokenSource? _cancellation;
    private Thread? _thread;
    private bool _disposed;

    public GestureWorker(
        int cameraIndex,
        int targetFps,
        float gain,
        Action<int> requestBrightness,
        Func<int> getBrightness,
        int intraOpThreads = 2)
    {
        _cameraIndex = Math.Clamp(cameraIndex, 0, 20);
        _targetFps = Math.Clamp(targetFps, 5, 30);
        _gain = gain;
        _requestBrightness = requestBrightness;
        _getBrightness = getBrightness;
        _intraOpThreads = Math.Clamp(intraOpThreads, 1, 4);
    }

    public event Action<GestureStatus>? StatusChanged;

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
                Name = "WebcamBrightness gesture worker",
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
            // The worker already finished and disposed its token source.
        }
    }

    private void Run(CancellationToken token)
    {
        VideoCapture? capture = null;
        HandTracker? tracker = null;

        try
        {
            token.ThrowIfCancellationRequested();
            Report(GesturePhase.Starting, "Starting the camera and loading the hand model…");
            capture = OpenCamera(_cameraIndex)
                ?? throw new InvalidOperationException(
                    $"Could not open camera {_cameraIndex}. Close other apps using the webcam, then try another camera number.");

            token.ThrowIfCancellationRequested();
            var pipeline = new HandPipeline(_intraOpThreads);
            tracker = new HandTracker(pipeline, detectIntervalFrames: 2);
            token.ThrowIfCancellationRequested();

            var gesture = new GrabDragGesture(new GrabGestureOptions { Gain = _gain });
            Report(GesturePhase.Searching, "Show your hand to the camera.");

            using var frame = new Mat();
            var minFrameTicks = Stopwatch.Frequency / _targetFps;
            var lastProcessed = 0L;
            var lastReport = Stopwatch.GetTimestamp();
            var framesInWindow = 0;
            double measuredFps = 0;
            var lastPhase = GesturePhase.Searching;
            var failedReads = 0;

            while (!token.IsCancellationRequested)
            {
                bool readOk;
                try
                {
                    readOk = capture.Read(frame) && !frame.Empty();
                }
                catch (OpenCVException)
                {
                    readOk = false;
                }

                if (!readOk)
                {
                    failedReads++;
                    if (failedReads >= 60)
                    {
                        throw new InvalidOperationException("The camera stopped returning frames.");
                    }

                    Thread.Sleep(10);
                    continue;
                }

                failedReads = 0;
                var now = Stopwatch.GetTimestamp();
                if (lastProcessed != 0 && now - lastProcessed < minFrameTicks)
                {
                    continue;
                }

                lastProcessed = now;
                var hand = tracker.Process(frame);
                var update = gesture.Update(hand, _getBrightness());
                if (update.RequestedPercent is { } requestedPercent)
                {
                    _requestBrightness(requestedPercent);
                }

                framesInWindow++;
                var phase = update.IsGrabbing
                    ? GesturePhase.Adjusting
                    : hand is not null
                        ? GesturePhase.HandDetected
                        : GesturePhase.Searching;

                var reportNow = phase != lastPhase ||
                                (now - lastReport) >= (Stopwatch.Frequency * 0.75);
                if (!reportNow)
                {
                    continue;
                }

                var elapsed = (now - lastReport) / (double)Stopwatch.Frequency;
                if (elapsed > 0.25)
                {
                    measuredFps = framesInWindow / elapsed;
                    framesInWindow = 0;
                    lastReport = now;
                }

                lastPhase = phase;
                Report(phase, PhaseMessage(phase), update.IsGrabbing, update.ExtendedFingerCount, measuredFps);
            }

            Report(GesturePhase.Stopped, "Gesture control is off. The camera was released.", false, 0, null);
        }
        catch (OperationCanceledException)
        {
            Report(GesturePhase.Stopped, "Gesture control is off. The camera was released.", false, 0, null);
        }
        catch (Exception ex)
        {
            Report(GesturePhase.Faulted, ex.Message, false, 0, null);
        }
        finally
        {
            try
            {
                capture?.Release();
            }
            catch (Exception)
            {
                // Best-effort cleanup of the camera.
            }

            capture?.Dispose();
            tracker?.Dispose();
        }
    }

    private static string PhaseMessage(GesturePhase phase)
    {
        return phase switch
        {
            GesturePhase.Starting => "Starting the camera and loading the hand model…",
            GesturePhase.Searching => "Show your hand to the camera.",
            GesturePhase.HandDetected => "Hand found. Close your hand into a fist to grab brightness.",
            GesturePhase.Adjusting => "Adjusting — move up to brighten or down to dim, then open your hand to let go.",
            GesturePhase.Faulted => "Gesture control stopped.",
            _ => "Gesture control is off.",
        };
    }

    private void Report(
        GesturePhase phase,
        string message,
        bool isGrabbing = false,
        int extendedFingerCount = 0,
        double? fps = null)
    {
        try
        {
            StatusChanged?.Invoke(new GestureStatus(phase, message, isGrabbing, extendedFingerCount, fps));
        }
        catch (Exception)
        {
            // A UI listener must never be able to kill the worker thread.
        }
    }

    private static VideoCapture? OpenCamera(int cameraIndex)
    {
        VideoCaptureAPIs[] backends =
        [
            VideoCaptureAPIs.DSHOW,
            VideoCaptureAPIs.MSMF,
            VideoCaptureAPIs.ANY,
        ];

        foreach (var backend in backends)
        {
            var candidate = new VideoCapture();
            try
            {
                if (!candidate.Open(cameraIndex, backend))
                {
                    candidate.Dispose();
                    continue;
                }

                candidate.Set(VideoCaptureProperties.FrameWidth, 640);
                candidate.Set(VideoCaptureProperties.FrameHeight, 480);
                candidate.Set(VideoCaptureProperties.Fps, 30);
                return candidate;
            }
            catch (Exception ex) when (ex is OpenCVException or InvalidOperationException)
            {
                candidate.Dispose();
            }
        }

        return null;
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
}
