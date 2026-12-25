namespace WebcamBrightness.Tests;

internal static class Program
{
    private static int Main()
    {
        Console.WriteLine("WebcamBrightness.Core tests");
        Console.WriteLine("----------------------------");
        Console.WriteLine();

        GestureTests.RunAll();
        BrightnessMathTests.RunAll();
        SettingsStoreTests.RunAll();
        AmbientAutoTests.RunAll();
        VisionTests.RunAll();

        return TestHarness.Finish();
    }
}
