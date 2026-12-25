using OpenCvSharp;

namespace WebcamBrightness.Core.Vision;

/// <summary>
/// A CPU-conscious wrapper around <see cref="HandPipeline"/>. Once a palm is
/// found, it reuses that palm's crop for a few frames instead of running the
/// palm detector every frame. A missing or low-presence hand immediately forces
/// a fresh full-frame detection.
/// </summary>
public sealed class HandTracker : IDisposable
{
    private readonly HandPipeline _pipeline;
    private readonly int _detectIntervalFrames;
    private bool _hasPalm;
    private PalmDetection _palm;
    private int _framesSincePalmDetection;
    private bool _disposed;

    public HandTracker(HandPipeline pipeline, int detectIntervalFrames = 2)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (detectIntervalFrames < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(detectIntervalFrames));
        }

        _pipeline = pipeline;
        _detectIntervalFrames = detectIntervalFrames;
    }

    public HandObservation? Process(Mat bgr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_hasPalm || _framesSincePalmDetection >= _detectIntervalFrames)
        {
            var palms = _pipeline.DetectPalms(bgr);
            _framesSincePalmDetection = 0;
            if (palms.Count == 0)
            {
                _hasPalm = false;
                return null;
            }

            _palm = palms[0];
            _hasPalm = true;
        }
        else
        {
            _framesSincePalmDetection++;
        }

        var observation = _pipeline.Predict(bgr, _palm);
        if (observation is not null)
        {
            return observation;
        }

        // The old crop no longer contains a confident hand. Detect again next frame.
        _hasPalm = false;
        _framesSincePalmDetection = _detectIntervalFrames;
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pipeline.Dispose();
    }
}
