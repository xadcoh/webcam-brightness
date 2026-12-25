using WebcamBrightness.App.Services;
using WebcamBrightness.Core.Configuration;

namespace WebcamBrightness.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var resetIndex = Array.FindIndex(
            args,
            a => string.Equals(a, "--reset-camera", StringComparison.OrdinalIgnoreCase));
        if (resetIndex >= 0)
        {
            RunCameraReset(args, resetIndex);
            return;
        }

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

    private static void RunCameraReset(string[] args, int resetIndex)
    {
        var settings = new SettingsStore().Load();
        var cameraIndex = settings.CameraIndex;
        if (resetIndex + 1 < args.Length &&
            int.TryParse(args[resetIndex + 1], out var requested) &&
            requested is >= 0 and <= 20)
        {
            cameraIndex = requested;
        }

        var diagnostics = new AppDiagnosticsLog();
        diagnostics.StartSession();
        diagnostics.Write($"Webcam exposure reset requested for camera {cameraIndex}.");
        var result = CameraExposureReset.Reset(cameraIndex, diagnostics.Write);
        diagnostics.Write("Reset result: " + (result.Success ? "success" : "failed") + " - " + result.Message);

        MessageBox.Show(
            result.Message,
            "Webcam Brightness - Reset webcam exposure",
            MessageBoxButtons.OK,
            result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }
}
