namespace WebcamBrightness.Core.Display;

/// <summary>Maps between a monitor's raw DDC/CI range and the app's safe 10-100% range.</summary>
public static class BrightnessMath
{
    /// <summary>
    /// The app never drives a monitor below this percentage through its slider or
    /// gesture, so a glitch cannot leave an external display unusably dark.
    /// </summary>
    public const int MinimumControlledPercent = 10;
    public const int MaximumControlledPercent = 100;

    public static int ClampControlledPercent(int percent)
    {
        return Math.Clamp(percent, MinimumControlledPercent, MaximumControlledPercent);
    }

    public static int RawToPercent(uint raw, uint minimum, uint maximum)
    {
        if (maximum <= minimum)
        {
            return 0;
        }

        var clamped = Math.Clamp(raw, minimum, maximum);
        var percent = (clamped - minimum) * 100.0 / (maximum - minimum);
        return (int)Math.Clamp(Math.Round(percent, MidpointRounding.AwayFromZero), 0, 100);
    }

    public static uint PercentToRaw(int percent, uint minimum, uint maximum)
    {
        if (maximum <= minimum)
        {
            return minimum;
        }

        var clamped = ClampControlledPercent(percent);
        var raw = minimum + ((maximum - minimum) * (clamped / 100.0));
        return (uint)Math.Clamp(Math.Round(raw, MidpointRounding.AwayFromZero), minimum, maximum);
    }
}
