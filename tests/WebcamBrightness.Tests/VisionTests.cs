using System.Diagnostics;
using OpenCvSharp;
using WebcamBrightness.Core.Vision;

namespace WebcamBrightness.Tests;

internal static class VisionTests
{
    public static void RunAll()
    {
        Console.WriteLine("Hand vision pipeline");

        TestHarness.Run("pipeline finds hands in the sample images", PipelineFindsHands);
        TestHarness.Run("pipeline classifies a real closed fist as zero extended fingers", FistImageIsClassifiedClosed);
        TestHarness.Run("pipeline rejects a blank frame", PipelineRejectsBlankFrame);
        TestHarness.Run("tracker reuses a palm and still locates the hand on consecutive frames", TrackerFindsHandOnRepeatedFrames);

        Console.WriteLine();
    }

    private static void PipelineFindsHands()
    {
        using var pipeline = new HandPipeline();
        foreach (var file in new[] { "victory.jpg", "pointing_up.jpg", "woman_hands.jpg" })
        {
            using var image = LoadImage(file);

            var stopwatch = Stopwatch.StartNew();
            var hand = pipeline.Process(image);
            stopwatch.Stop();
            TestHarness.Assert(hand is not null, $"No hand found in {file}.");
            var extended = HandGeometry.CountExtendedFingers(hand!, 0.90f);
            Console.WriteLine(
                $"      {file}: {hand!.FrameWidth}x{hand.FrameHeight}, presence={hand.Presence:F3}, " +
                $"extendedFingers={extended}, anchorY={HandGeometry.PalmAnchorY(hand):F3}, " +
                $"first-frame={stopwatch.Elapsed.TotalMilliseconds:F1} ms");

            foreach (var landmark in hand.Landmarks)
            {
                TestHarness.Assert(
                    float.IsFinite(landmark.X) && float.IsFinite(landmark.Y) && float.IsFinite(landmark.Z),
                    "Landmark contains a non-finite value.");
            }

            TestHarness.Assert(hand.Presence >= 0.8f, $"Presence unexpectedly low for {file}: {hand.Presence:F3}.");
            TestHarness.Assert(
                hand.Landmarks[0].Y > -image.Height * 0.2 && hand.Landmarks[0].Y < image.Height * 1.2,
                "Wrist landmark is outside the plausible frame region.");
            TestHarness.Assert(extended > 0, $"{file} was misclassified as a closed fist.");
        }
    }

    private static void PipelineRejectsBlankFrame()
    {
        using var pipeline = new HandPipeline();
        using var blank = new Mat(480, 640, MatType.CV_8UC3, Scalar.All(0));
        TestHarness.Assert(pipeline.Process(blank) is null, "A blank frame produced a hand detection.");
    }

    private static void FistImageIsClassifiedClosed()
    {
        using var pipeline = new HandPipeline();
        using var image = LoadImage("fist.jpg");
        var hand = pipeline.Process(image);
        TestHarness.Assert(hand is not null, "No hand found in fist.jpg.");
        var extended = HandGeometry.CountExtendedFingers(hand!, 0.90f);
        TestHarness.Equal(0, extended, "Real fist extended-finger count");
        Console.WriteLine($"      fist.jpg: presence={hand!.Presence:F3}, extendedFingers={extended}");
    }

    private static void TrackerFindsHandOnRepeatedFrames()
    {
        using var pipeline = new HandPipeline();
        using var image = LoadImage("victory.jpg");
        using var tracker = new HandTracker(pipeline, detectIntervalFrames: 2);
        for (var frame = 0; frame < 7; frame++)
        {
            var hand = tracker.Process(image);
            TestHarness.Assert(hand is not null, $"Tracker lost the still hand on frame {frame + 1}.");
        }
    }

    private static Mat LoadImage(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", file);
        var image = Cv2.ImRead(path, ImreadModes.Color);
        TestHarness.Assert(image is not null && !image.Empty(), $"Could not read {path}.");
        return image!;
    }
}
