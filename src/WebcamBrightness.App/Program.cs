namespace WebcamBrightness.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var startMinimized = args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        using var singleInstance = new Mutex(
            initiallyOwned: true,
            name: @"Local\WebcamBrightness.SingleInstance",
            createdNew: out var isFirstInstance);
        if (!isFirstInstance)
        {
            if (!startMinimized)
            {
                MessageBox.Show(
                    "Webcam Brightness is already running in the notification area (next to the clock).",
                    "Webcam Brightness",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            return;
        }

        using var context = new TrayApplicationContext(startMinimized);
        Application.Run(context);
    }
}
