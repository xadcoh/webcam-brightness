using OpenCvSharp;
using WebcamBrightness.Core.Lighting;

namespace WebcamBrightness.Tests;

internal static class AmbientAutoTests
{
    public static void RunAll()
    {
        Console.WriteLine("Ambient auto brightness");

        TestHarness.Run("analyzer measures the median of the upper camera region", () =>
        {
            using var frame = new Mat(100, 200, MatType.CV_8UC3, new Scalar(100, 100, 100));
            var sample = AmbientLightAnalyzer.Analyze(frame, 0.35);
            TestHarness.Equal(7000, sample.PixelCount);
            TestHarness.Equal(100.0, sample.Luminance);
            TestHarness.Equal(0.0, sample.ClippedFraction);
            TestHarness.Assert(sample.IsUsable, "Uniform gray frame was not usable.");
        });

        TestHarness.Run("analyzer ignores a bright lower part outside the top ROI", () =>
        {
            using var frame = new Mat(100, 200, MatType.CV_8UC3, new Scalar(20, 20, 20));
            using (var bottom = new Mat(frame, new Rect(0, 35, 200, 65)))
            {
                bottom.SetTo(new Scalar(255, 255, 255));
            }

            var sample = AmbientLightAnalyzer.Analyze(frame, 0.35);
            TestHarness.Equal(20.0, sample.Luminance);
            TestHarness.Equal(0.0, sample.ClippedFraction);
        });

        TestHarness.Run("analyzer median resists a clipped hotspot and reports its fraction", () =>
        {
            using var frame = new Mat(100, 200, MatType.CV_8UC3, new Scalar(80, 80, 80));
            using (var patch = new Mat(frame, new Rect(150, 0, 50, 35)))
            {
                patch.SetTo(new Scalar(255, 255, 255));
            }

            var sample = AmbientLightAnalyzer.Analyze(frame, 0.35);
            TestHarness.Equal(80.0, sample.Luminance);
            TestHarness.Near(0.25, sample.ClippedFraction, 1e-9);
            TestHarness.Assert(sample.IsUsable, "Half-dark ROI with a quarter clipped was not usable.");
        });

        TestHarness.Run("analyzer treats black as unusable and white as very bright", () =>
        {
            using var black = new Mat(40, 64, MatType.CV_8UC3, Scalar.All(0));
            var blackSample = AmbientLightAnalyzer.Analyze(black, 0.5);
            TestHarness.Equal(0.0, blackSample.Luminance);
            TestHarness.Assert(!blackSample.IsUsable, "An all-black frame should not be a light reading.");

            using var white = new Mat(40, 64, MatType.CV_8UC3, Scalar.All(255));
            var whiteSample = AmbientLightAnalyzer.Analyze(white, 0.5);
            TestHarness.Equal(255.0, whiteSample.Luminance);
            TestHarness.Equal(1.0, whiteSample.ClippedFraction);
            TestHarness.Assert(whiteSample.IsUsable, "An all-white frame should be a very bright reading.");
        });

        TestHarness.Run("first valid sample calibrates without changing brightness", () =>
        {
            var policy = NewPolicy();
            var decision = policy.Process(80, 50);
            TestHarness.Equal(AutoDecisionKind.Calibration, decision.Kind);
            TestHarness.Assert(decision.RequestedPercent is null, "Calibration requested a brightness change.");
            TestHarness.Equal(50, decision.AnchorPercent);
            TestHarness.Equal(80.0, decision.AnchorLuminance);
            TestHarness.Equal(50, decision.DesiredPercent);
        });

        TestHarness.Run("small changes within the deadband are held", () =>
        {
            var policy = NewPolicy();
            policy.Process(80, 50);
            var decision = policy.Process(101, 50); // about +4 desired points: 54 vs 50
            TestHarness.Equal(AutoDecisionKind.Hold, decision.Kind);
            TestHarness.Assert(decision.RequestedPercent is null, "A deadband sample requested a change.");
            TestHarness.Equal(54, decision.DesiredPercent);
        });

        TestHarness.Run("doubling light brightens after two confirmations, one bounded step at a time", () =>
        {
            var policy = NewPolicy();
            policy.Process(80, 50);

            var first = policy.Process(160, 50);
            TestHarness.Equal(AutoDecisionKind.Confirming, first.Kind);
            TestHarness.Equal(62, first.DesiredPercent);
            TestHarness.Assert(first.RequestedPercent is null, "First confirmation changed brightness.");

            var second = policy.Process(160, 50);
            TestHarness.Equal(AutoDecisionKind.Adjust, second.Kind);
            TestHarness.Equal(60, second.RequestedPercent); // max step is 10, ideal is 62

            var settled = policy.Process(160, 60);
            TestHarness.Equal(AutoDecisionKind.Hold, settled.Kind); // within 4 points of 62
            TestHarness.Assert(settled.RequestedPercent is null, "A settled target still requested a change.");
        });

        TestHarness.Run("halving light dims by the sensitivity and then settles", () =>
        {
            var policy = NewPolicy();
            policy.Process(80, 60);
            TestHarness.Equal(AutoDecisionKind.Confirming, policy.Process(40, 60).Kind);
            var step = policy.Process(40, 60);
            TestHarness.Equal(AutoDecisionKind.Adjust, step.Kind);
            TestHarness.Equal(50, step.RequestedPercent);
            TestHarness.Equal(48, step.DesiredPercent);
            TestHarness.Equal(AutoDecisionKind.Hold, policy.Process(40, 50).Kind);
        });

        TestHarness.Run("large changes take repeated bounded steps once confirmed", () =>
        {
            var policy = NewPolicy();
            policy.Process(80, 50);
            TestHarness.Equal(AutoDecisionKind.Confirming, policy.Process(320, 50).Kind);
            var first = policy.Process(320, 50);
            TestHarness.Equal(60, first.RequestedPercent);
            TestHarness.Equal(74, first.DesiredPercent);

            var second = policy.Process(320, 60);
            TestHarness.Equal(AutoDecisionKind.Adjust, second.Kind);
            TestHarness.Equal(70, second.RequestedPercent);

            TestHarness.Equal(AutoDecisionKind.Hold, policy.Process(320, 70).Kind); // 4 points from 74
        });

        TestHarness.Run("opposite samples reset the confirmation streak", () =>
        {
            var policy = NewPolicy();
            policy.Process(80, 50);
            TestHarness.Equal(AutoDecisionKind.Confirming, policy.Process(160, 50).Kind);
            TestHarness.Equal(AutoDecisionKind.Confirming, policy.Process(40, 50).Kind);
            var back = policy.Process(160, 50);
            TestHarness.Equal(AutoDecisionKind.Confirming, back.Kind);
            TestHarness.Assert(back.RequestedPercent is null, "Alternating light samples caused an adjustment.");
        });

        TestHarness.Run("auto limits clamp targets and raise brightness below the auto minimum", () =>
        {
            var policy = NewPolicy();
            var calibration = policy.Process(80, 15);
            TestHarness.Equal(AutoDecisionKind.Calibration, calibration.Kind);
            TestHarness.Equal(20, calibration.AnchorPercent);
            TestHarness.Equal(AutoDecisionKind.Confirming, policy.Process(80, 15).Kind);
            var raise = policy.Process(80, 15);
            TestHarness.Equal(AutoDecisionKind.Adjust, raise.Kind);
            TestHarness.Equal(20, raise.RequestedPercent);

            policy = NewPolicy();
            policy.Process(80, 95);
            TestHarness.Equal(AutoDecisionKind.Confirming, policy.Process(1280, 95).Kind);
            var top = policy.Process(1280, 95);
            TestHarness.Equal(AutoDecisionKind.Adjust, top.Kind);
            TestHarness.Equal(100, top.RequestedPercent);
            TestHarness.Equal(100, top.DesiredPercent);
        });

        TestHarness.Run("bias shifts the curve and smoothing softens a single new reading", () =>
        {
            var biased = new AmbientBrightnessPolicy(new AutoBrightnessOptions
            {
                Sensitivity = 12,
                BiasPercent = 10,
                DeadbandPercent = 0,
                MaxStepPercent = 100,
                ConfirmationSamples = 1,
                SmoothingAlpha = 1,
                MinimumPercent = 20,
                MaximumPercent = 100,
            });
            biased.Process(80, 50);
            var biasDecision = biased.Process(80, 50);
            TestHarness.Equal(60, biasDecision.DesiredPercent);
            TestHarness.Equal(60, biasDecision.RequestedPercent);

            var smoothed = new AmbientBrightnessPolicy(new AutoBrightnessOptions
            {
                Sensitivity = 12,
                DeadbandPercent = 0,
                MaxStepPercent = 100,
                ConfirmationSamples = 1,
                SmoothingAlpha = 0.5,
                MinimumPercent = 20,
                MaximumPercent = 100,
            });
            smoothed.Process(80, 50);
            var smoothDecision = smoothed.Process(160, 50);
            TestHarness.Equal(57, smoothDecision.DesiredPercent); // EMA = 120, not the raw 160
            TestHarness.Near(120, smoothDecision.SmoothedLuminance, 1e-9);
        });

        Console.WriteLine();
    }

    private static AmbientBrightnessPolicy NewPolicy()
    {
        return new AmbientBrightnessPolicy(new AutoBrightnessOptions
        {
            Sensitivity = 12,
            DeadbandPercent = 4,
            MaxStepPercent = 10,
            ConfirmationSamples = 2,
            SmoothingAlpha = 1,
            MinimumPercent = 20,
            MaximumPercent = 100,
            BiasPercent = 0,
        });
    }
}
