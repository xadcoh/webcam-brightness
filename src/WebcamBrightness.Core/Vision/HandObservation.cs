namespace WebcamBrightness.Core.Vision;

/// <summary>A 2D screen landmark in frame pixels plus relative depth.</summary>
public readonly record struct HandLandmark(float X, float Y, float Z);

/// <summary>The result of the MediaPipe Hands pipeline for one detected hand.</summary>
public sealed class HandObservation
{
    public HandObservation(
        HandLandmark[] landmarks,
        float presence,
        float handedness,
        int frameWidth,
        int frameHeight)
    {
        if (landmarks.Length != 21)
        {
            throw new ArgumentException("A hand observation must contain 21 landmarks.", nameof(landmarks));
        }

        Landmarks = landmarks;
        Presence = presence;
        Handedness = handedness;
        FrameWidth = frameWidth;
        FrameHeight = frameHeight;
    }

    /// <summary>
    /// MediaPipe's 21 landmarks in frame pixels: wrist 0, then thumb 1-4,
    /// index 5-8, middle 9-12, ring 13-16, and pinky 17-20.
    /// </summary>
    public HandLandmark[] Landmarks { get; }

    /// <summary>Probability that the crop contains a hand, already sigmoided.</summary>
    public float Presence { get; }

    /// <summary>Probability that MediaPipe would label the hand "Left".</summary>
    public float Handedness { get; }

    public int FrameWidth { get; }

    public int FrameHeight { get; }
}
