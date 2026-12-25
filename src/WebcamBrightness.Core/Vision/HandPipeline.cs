using OpenCvSharp;

namespace WebcamBrightness.Core.Vision;

/// <summary>
/// Runs the complete MediaPipe Hands pipeline for a single frame: palm detection
/// followed by landmark regression for the best palm.
/// </summary>
public sealed class HandPipeline : IDisposable
{
    public const float DefaultPalmThreshold = 0.5f;
    public const float DefaultPresenceThreshold = 0.5f;

    private readonly PalmDetector _palmDetector;
    private readonly HandLandmarker _landmarker;
    private bool _disposed;

    public HandPipeline(
        int intraOpThreads = 2,
        float palmThreshold = DefaultPalmThreshold,
        float presenceThreshold = DefaultPresenceThreshold)
    {
        if (palmThreshold is <= 0 or >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(palmThreshold));
        }

        if (presenceThreshold is <= 0 or >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(presenceThreshold));
        }

        PalmThreshold = palmThreshold;
        PresenceThreshold = presenceThreshold;
        _palmDetector = new PalmDetector(intraOpThreads);
        _landmarker = new HandLandmarker(intraOpThreads);
    }

    public float PalmThreshold { get; }

    public float PresenceThreshold { get; }

    /// <summary>Convenience method for images and tests; runs detection every call.</summary>
    public HandObservation? Process(Mat bgr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var palms = DetectPalms(bgr);
        return palms.Count == 0 ? null : Predict(bgr, palms[0]);
    }

    /// <summary>Returns palms in descending confidence order.</summary>
    public IReadOnlyList<PalmDetection> DetectPalms(Mat bgr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _palmDetector.Detect(bgr, PalmThreshold);
    }

    /// <summary>Returns null when the landmark model's presence score is below the threshold.</summary>
    public HandObservation? Predict(Mat bgr, PalmDetection palm)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var observation = _landmarker.Predict(bgr, palm);
        return observation.Presence >= PresenceThreshold ? observation : null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _landmarker.Dispose();
        _palmDetector.Dispose();
    }
}
