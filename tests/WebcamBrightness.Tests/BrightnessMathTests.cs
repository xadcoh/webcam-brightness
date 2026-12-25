using WebcamBrightness.Core.Display;

namespace WebcamBrightness.Tests;

internal static class BrightnessMathTests
{
    public static void RunAll()
    {
        Console.WriteLine("Brightness math");

        TestHarness.Run("controlled percentage is clamped to 10-100", () =>
        {
            TestHarness.Equal(10, BrightnessMath.ClampControlledPercent(-5));
            TestHarness.Equal(10, BrightnessMath.ClampControlledPercent(0));
            TestHarness.Equal(10, BrightnessMath.ClampControlledPercent(10));
            TestHarness.Equal(55, BrightnessMath.ClampControlledPercent(55));
            TestHarness.Equal(100, BrightnessMath.ClampControlledPercent(100));
            TestHarness.Equal(100, BrightnessMath.ClampControlledPercent(150));
        });

        TestHarness.Run("percent maps onto a zero-based monitor range and back", () =>
        {
            TestHarness.Equal(10u, BrightnessMath.PercentToRaw(10, 0, 100));
            TestHarness.Equal(55u, BrightnessMath.PercentToRaw(55, 0, 100));
            TestHarness.Equal(100u, BrightnessMath.PercentToRaw(100, 0, 100));
            TestHarness.Equal(10, BrightnessMath.RawToPercent(10, 0, 100));
            TestHarness.Equal(55, BrightnessMath.RawToPercent(55, 0, 100));
            TestHarness.Equal(100, BrightnessMath.RawToPercent(100, 0, 100));
        });

        TestHarness.Run("percent maps correctly onto a non-zero monitor range", () =>
        {
            // PercentToRaw always applies the app's safe 10-100% floor.
            TestHarness.Equal(35u, BrightnessMath.PercentToRaw(0, 30, 80));
            TestHarness.Equal(35u, BrightnessMath.PercentToRaw(10, 30, 80));
            TestHarness.Equal(55u, BrightnessMath.PercentToRaw(50, 30, 80));
            TestHarness.Equal(80u, BrightnessMath.PercentToRaw(100, 30, 80));
            TestHarness.Equal(35u, BrightnessMath.PercentToRaw(1, 30, 80));
            TestHarness.Equal(0, BrightnessMath.RawToPercent(30, 30, 80));
            TestHarness.Equal(50, BrightnessMath.RawToPercent(55, 30, 80));
            TestHarness.Equal(100, BrightnessMath.RawToPercent(80, 30, 80));
        });

        TestHarness.Run("rounding with a 0-255 range stays within one percent", () =>
        {
            var raw = BrightnessMath.PercentToRaw(50, 0, 255);
            TestHarness.Equal(128u, raw);
            TestHarness.Equal(50, BrightnessMath.RawToPercent(raw, 0, 255));
        });

        Console.WriteLine();
    }
}
