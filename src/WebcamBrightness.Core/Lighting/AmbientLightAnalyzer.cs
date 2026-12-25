using System.Runtime.InteropServices;
using OpenCvSharp;

namespace WebcamBrightness.Core.Lighting;

/// <summary>A robust grayscale summary of the upper part of one camera frame.</summary>
public readonly record struct AmbientLightSample(
    double Luminance,
    double ClippedFraction,
    int PixelCount,
    bool IsUsable);

/// <summary>
/// Estimates ambient light from the upper portion of a webcam frame. The upper
/// region usually sees ceiling/wall rather than the user's face and clothing.
/// The median resists small bright hotspots such as a lamp or window; pixels at
/// or above 250 are counted separately as a clipping diagnostic.
///
/// Absolute readings only make sense while the camera uses a fixed exposure.
/// The auto-brightness worker locks exposure before sampling.
/// </summary>
public static class AmbientLightAnalyzer
{
    public const byte ClippedLevel = 250;

    public static AmbientLightSample Analyze(Mat bgr, double topFraction = 0.35)
    {
        if (bgr.Empty() || bgr.Type() != MatType.CV_8UC3)
        {
            throw new ArgumentException("Expected a non-empty CV_8UC3 BGR frame.", nameof(bgr));
        }

        if (!double.IsFinite(topFraction) || topFraction <= 0 || topFraction > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(topFraction), "The sampled top fraction must be in (0, 1].");
        }

        var rows = Math.Clamp((int)Math.Round(bgr.Height * topFraction), 1, bgr.Height);
        using var roi = new Mat(bgr, new Rect(0, 0, bgr.Width, rows));
        using var gray = new Mat();
        Cv2.CvtColor(roi, gray, ColorConversionCodes.BGR2GRAY);

        var pixelCount = gray.Rows * gray.Cols;
        var pixels = new byte[pixelCount];
        Marshal.Copy(gray.Data, pixels, 0, pixelCount);

        var histogram = new int[256];
        var clipped = 0;
        foreach (var value in pixels)
        {
            histogram[value]++;
            if (value >= ClippedLevel)
            {
                clipped++;
            }
        }

        var target = (pixelCount + 1) / 2;
        var cumulative = 0;
        var median = 0;
        for (var value = 0; value < histogram.Length; value++)
        {
            cumulative += histogram[value];
            if (cumulative >= target)
            {
                median = value;
                break;
            }
        }

        return new AmbientLightSample(
            median,
            clipped / (double)pixelCount,
            pixelCount,
            IsUsable: median >= 1);
    }
}
