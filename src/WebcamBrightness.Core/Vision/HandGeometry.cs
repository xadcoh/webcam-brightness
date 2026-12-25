namespace WebcamBrightness.Core.Vision;

/// <summary>Scale-independent geometry used by the brightness gesture.</summary>
public static class HandGeometry
{
    // Wrist plus the four finger MCP joints. These are steadier than fingertips
    // while the hand closes into a fist, so they make a better drag anchor.
    private static readonly int[] PalmAnchorIndices = [0, 5, 9, 13, 17];

    public const int Wrist = 0;
    public const int MiddleMcp = 9;

    private static readonly (int Tip, int Pip)[] FingerJoints =
    [
        (8, 6),   // index
        (12, 10), // middle
        (16, 14), // ring
        (20, 18), // pinky
    ];

    public static float Distance(HandLandmark a, HandLandmark b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Counts the four non-thumb fingers whose tip is at least
    /// <paramref name="extendedRatio"/> times as far from the wrist as that
    /// finger's PIP joint. This is a simple, scale-independent fist test.
    /// Thumb poses are deliberately ignored because they are noisier and folds
    /// differently between people.
    /// </summary>
    public static int CountExtendedFingers(HandObservation hand, float extendedRatio)
    {
        var count = 0;
        foreach (var (tip, pip) in FingerJoints)
        {
            var tipDistance = Distance(hand.Landmarks[tip], hand.Landmarks[Wrist]);
            var pipDistance = Distance(hand.Landmarks[pip], hand.Landmarks[Wrist]);
            if (pipDistance < 1e-3f || tipDistance >= pipDistance * extendedRatio)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The vertical palm anchor, normalized to 0 (top) through 1 (bottom).</summary>
    public static float PalmAnchorY(HandObservation hand)
    {
        if (hand.FrameHeight <= 0)
        {
            return 0f;
        }

        var sum = 0f;
        foreach (var index in PalmAnchorIndices)
        {
            sum += hand.Landmarks[index].Y;
        }

        return sum / PalmAnchorIndices.Length / hand.FrameHeight;
    }
}
