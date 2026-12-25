using WebcamBrightness.Core.Gestures;
using WebcamBrightness.Core.Vision;

namespace WebcamBrightness.Tests;

internal static class GestureTests
{
    private const int Width = 640;
    private const int Height = 480;

    public static void RunAll()
    {
        Console.WriteLine("Grab-drag gesture");

        TestHarness.Run("geometry counts extended fingers and measures the palm anchor", () =>
        {
            var fist = MakeHand(0, 0.5);
            TestHarness.Equal(0, HandGeometry.CountExtendedFingers(fist, 0.90f));
            TestHarness.Equal(2, HandGeometry.CountExtendedFingers(MakeHand(2, 0.5), 0.90f));
            TestHarness.Equal(4, HandGeometry.CountExtendedFingers(MakeHand(4, 0.5), 0.90f));
            TestHarness.Assert(MathF.Abs(HandGeometry.PalmAnchorY(fist) - 0.5f) < 1e-4f, "Unexpected palm anchor.");
        });

        TestHarness.Run("a closed fist must be held for the entry frames", () =>
        {
            var gesture = NewGesture();
            var first = gesture.Update(MakeHand(0, 0.50), 50);
            TestHarness.Assert(!first.IsGrabbing && first.RequestedPercent is null, "Grab started too early.");
            var second = gesture.Update(MakeHand(0, 0.50), 50);
            TestHarness.Assert(second.IsGrabbing, "Grab did not start on the second closed-fist frame.");
            TestHarness.Assert(second.RequestedPercent is null, "Starting a grab should not itself change brightness.");
        });

        TestHarness.Run("pointing, victory, and open-hand poses never start an adjustment", () =>
        {
            var gesture = NewGesture();
            foreach (var openFingers in new[] { 1, 2, 4 })
            {
                for (var frame = 0; frame < 6; frame++)
                {
                    var update = gesture.Update(MakeHand(openFingers, 0.50), 50);
                    TestHarness.Assert(!update.IsGrabbing && update.RequestedPercent is null,
                        $"Pose with {openFingers} extended fingers started or changed a grab.");
                }
            }
        });

        TestHarness.Run("raising and lowering the fist changes brightness by the vertical delta", () =>
        {
            var gesture = NewGesture();
            StartGrab(gesture, 0.50, 50);
            TestHarness.Equal(40, gesture.Update(MakeHand(0, 0.60), 50).RequestedPercent, "lower by 10% of the frame");
            TestHarness.Equal(45, gesture.Update(MakeHand(0, 0.55), 50).RequestedPercent, "partly raise");
            TestHarness.Equal(55, gesture.Update(MakeHand(0, 0.45), 50).RequestedPercent, "raise above the start");
            TestHarness.Equal(70, gesture.Update(MakeHand(0, 0.30), 50).RequestedPercent, "raise by 20% of the frame");
        });

        TestHarness.Run("the target is clamped to the safe brightness range", () =>
        {
            var gesture = NewGesture();
            StartGrab(gesture, 0.90, 20);
            TestHarness.Equal(100, gesture.Update(MakeHand(0, 0.00), 20).RequestedPercent, "upper clamp");

            gesture = NewGesture();
            StartGrab(gesture, 0.50, 20);
            TestHarness.Equal(10, gesture.Update(MakeHand(0, 0.99), 20).RequestedPercent, "lower clamp");
        });

        TestHarness.Run("one extended finger is tolerated, but two extended fingers for two frames release", () =>
        {
            var gesture = NewGesture();
            StartGrab(gesture, 0.50, 50);
            TestHarness.Assert(gesture.Update(MakeHand(1, 0.50), 50).IsGrabbing, "A single extended finger released the grab.");
            TestHarness.Assert(gesture.Update(MakeHand(2, 0.50), 50).IsGrabbing, "One open-hand frame released the grab.");
            TestHarness.Assert(gesture.Update(MakeHand(1, 0.50), 50).IsGrabbing, "A noisy frame ended the adjustment.");
            TestHarness.Assert(gesture.Update(MakeHand(2, 0.50), 50).IsGrabbing, "Release frames were not consecutive.");
            TestHarness.Assert(!gesture.Update(MakeHand(2, 0.50), 50).IsGrabbing, "Two open-hand frames did not release.");
        });

        TestHarness.Run("lost-hand grace frames end an adjustment, and a new grab uses the current brightness", () =>
        {
            var gesture = NewGesture();
            StartGrab(gesture, 0.50, 40);
            TestHarness.Equal(50, gesture.Update(MakeHand(0, 0.40), 40).RequestedPercent);

            for (var i = 0; i < 3; i++)
            {
                TestHarness.Assert(gesture.Update(null, 50).IsGrabbing, $"Lost-hand grace ended early at frame {i + 1}.");
            }

            TestHarness.Assert(!gesture.Update(null, 50).IsGrabbing, "Adjustment did not end after the lost-hand grace.");

            // A fresh grab anchors on the brightness now reported by the monitor.
            StartGrab(gesture, 0.50, 80);
            TestHarness.Equal(70, gesture.Update(MakeHand(0, 0.60), 80).RequestedPercent);
        });

        TestHarness.Run("tiny anchor jitter inside the dead-zone requests nothing", () =>
        {
            var gesture = NewGesture();
            StartGrab(gesture, 0.50, 50);
            var update = gesture.Update(MakeHand(0, 0.502), 50);
            TestHarness.Assert(update.RequestedPercent is null, "Jitter inside the dead-zone requested a write.");
        });

        TestHarness.Run("a low-presence hand is treated as missing", () =>
        {
            var gesture = NewGesture();
            StartGrab(gesture, 0.50, 50);
            var low = MakeHand(0, 0.45, presence: 0.40f);
            TestHarness.Assert(gesture.Update(low, 50).RequestedPercent is null, "Low-presence hand produced a target.");
        });

        Console.WriteLine();
    }

    private static GrabDragGesture NewGesture()
    {
        return new GrabDragGesture(new GrabGestureOptions
        {
            Gain = 1.0f,
            EnterFrames = 2,
            ReleaseFrames = 2,
            LostHandFrames = 3,
        });
    }

    private static void StartGrab(GrabDragGesture gesture, double anchorY, int currentPercent)
    {
        gesture.Update(MakeHand(0, anchorY), currentPercent);
        var started = gesture.Update(MakeHand(0, anchorY), currentPercent);
        TestHarness.Assert(started.IsGrabbing, "Grab did not start.");
    }

    /// <summary>
    /// Creates 21 landmarks with the requested number of extended non-thumb
    /// fingers. PIP-to-wrist is 150 px, and tip-to-wrist is 1.3x that for an
    /// extended finger or 0.6x for a curled one.
    /// </summary>
    private static HandObservation MakeHand(
        int extendedFingers,
        double anchorY,
        float presence = 0.99f)
    {
        var anchorPx = (float)(anchorY * Height);
        var centerX = Width / 2f;
        var landmarks = new HandLandmark[21];
        for (var i = 0; i < landmarks.Length; i++)
        {
            landmarks[i] = new HandLandmark(centerX, anchorPx, 0);
        }

        // The palm anchor is the mean y of landmarks 0, 5, 9, 13 and 17.
        // Placing 5/13/17 a third of the wrist-to-MCP span above the wrist keeps
        // that mean at anchorPx while landmarks 0 and 9 are 100 px apart.
        landmarks[0] = new HandLandmark(centerX, anchorPx, 0);
        landmarks[9] = new HandLandmark(centerX, anchorPx + 100f, 0);
        landmarks[5] = new HandLandmark(centerX - 30, anchorPx - (100f / 3f), 0);
        landmarks[13] = new HandLandmark(centerX + 15, anchorPx - (100f / 3f), 0);
        landmarks[17] = new HandLandmark(centerX + 35, anchorPx - (100f / 3f), 0);

        int[] pips = [6, 10, 14, 18];
        int[] tips = [8, 12, 16, 20];
        for (var finger = 0; finger < 4; finger++)
        {
            var isExtended = finger < extendedFingers;
            var ratio = isExtended ? 1.3f : 0.6f;
            landmarks[pips[finger]] = new HandLandmark(centerX, anchorPx - 150f, 0);
            landmarks[tips[finger]] = new HandLandmark(centerX, anchorPx - (150f * ratio), 0);
        }

        return new HandObservation(landmarks, presence, 0.5f, Width, Height);
    }
}
