namespace WebcamBrightness.Tests;

internal static class TestHarness
{
    private static int _passed;
    private static int _failed;

    public static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine($"      {ex.GetType().Name}: {ex.Message}");
        }
    }

    public static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static void Equal<T>(T expected, T actual, string? context = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                $"{(context is null ? string.Empty : context + ": ")}expected {expected}, got {actual}");
        }
    }

    public static void Near(double expected, double actual, double tolerance, string? context = null)
    {
        if (double.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
        {
            throw new InvalidOperationException(
                $"{(context is null ? string.Empty : context + ": ")}expected {expected} ± {tolerance}, got {actual}");
        }
    }

    public static int Finish()
    {
        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}, failed: {_failed}");
        return _failed == 0 ? 0 : 1;
    }
}
