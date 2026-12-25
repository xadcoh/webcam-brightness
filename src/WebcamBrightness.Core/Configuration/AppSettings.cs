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

    // Ambient auto-brightness settings. The anchor itself is intentionally not
    // persisted: enabling auto mode calibrates to the light and brightness at
    // that moment, so a stale anchor from another room/day cannot ambush the user.
    public int AutoIntervalSeconds { get; set; } = 20;
    public double AutoSensitivity { get; set; } = 12.0;
    public int AutoMinimumPercent { get; set; } = 20;
    public int AutoMaximumPercent { get; set; } = 100;
    public double AutoBiasPercent { get; set; }
    public double AutoDeadbandPercent { get; set; } = 4.0;
    public double AutoMaxStepPercent { get; set; } = 10.0;
    public double AutoExposure { get; set; } = -5.0;
    public double AutoRoiTopFraction { get; set; } = 0.35;

    public void Normalize()
    {
        CameraIndex = Math.Clamp(CameraIndex, 0, 20);
        GestureGain = Math.Clamp(double.IsFinite(GestureGain) ? GestureGain : 1.5, 0.5, 3.0);
        TargetFps = Math.Clamp(TargetFps, 5, 30);
        AutoIntervalSeconds = Math.Clamp(AutoIntervalSeconds, 5, 3600);
        AutoSensitivity = Math.Clamp(double.IsFinite(AutoSensitivity) ? AutoSensitivity : 12.0, 2.0, 24.0);
        AutoMinimumPercent = Math.Clamp(AutoMinimumPercent, 10, 90);
        AutoMaximumPercent = Math.Clamp(AutoMaximumPercent, 20, 100);
        if (AutoMinimumPercent >= AutoMaximumPercent)
        {
            AutoMaximumPercent = Math.Min(100, AutoMinimumPercent + 10);
        }

        if (AutoMinimumPercent >= AutoMaximumPercent)
        {
            AutoMinimumPercent = Math.Max(10, AutoMaximumPercent - 10);
        }

        AutoBiasPercent = Math.Clamp(double.IsFinite(AutoBiasPercent) ? AutoBiasPercent : 0.0, -30.0, 30.0);
        AutoDeadbandPercent = Math.Clamp(double.IsFinite(AutoDeadbandPercent) ? AutoDeadbandPercent : 4.0, 1.0, 15.0);
        AutoMaxStepPercent = Math.Clamp(double.IsFinite(AutoMaxStepPercent) ? AutoMaxStepPercent : 10.0, 1.0, 30.0);
        AutoExposure = Math.Clamp(double.IsFinite(AutoExposure) ? AutoExposure : -5.0, -10.0, -1.0);
        AutoRoiTopFraction = Math.Clamp(double.IsFinite(AutoRoiTopFraction) ? AutoRoiTopFraction : 0.35, 0.15, 0.6);
        if (string.IsNullOrWhiteSpace(TargetMonitorId))
        {
            TargetMonitorId = null;
        }
    }
}
