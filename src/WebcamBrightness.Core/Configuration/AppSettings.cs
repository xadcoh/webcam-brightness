namespace WebcamBrightness.Core.Configuration;

public sealed class AppSettings
{
    public string? TargetMonitorId { get; set; }
    public int CameraIndex { get; set; }

    /// <summary>Percentage points of brightness per full frame-height of grab drag.</summary>
    public double GestureGain { get; set; } = 1.5;

    /// <summary>Upper bound for camera frames sent through hand inference.</summary>
    public int TargetFps { get; set; } = 15;

    public bool ShowOsd { get; set; } = true;

    public void Normalize()
    {
        CameraIndex = Math.Clamp(CameraIndex, 0, 20);
        GestureGain = Math.Clamp(double.IsFinite(GestureGain) ? GestureGain : 1.5, 0.5, 3.0);
        TargetFps = Math.Clamp(TargetFps, 5, 30);
        if (string.IsNullOrWhiteSpace(TargetMonitorId))
        {
            TargetMonitorId = null;
        }
    }
}
