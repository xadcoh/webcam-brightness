using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace WebcamBrightness.App.Services;

/// <summary>
/// Small, per-session text log for DDC/CI troubleshooting. It contains monitor
/// names, device IDs, raw brightness values, and Win32 error codes; it never
/// receives camera frames or gesture imagery.
/// </summary>
internal sealed class AppDiagnosticsLog
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private readonly object _gate = new();

    public AppDiagnosticsLog(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WebcamBrightness",
            "diagnostics.log");
    }

    public string FilePath { get; }

    public void StartSession()
    {
        try
        {
            EnsureDirectory();
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "unknown";
            var header =
                $"Webcam Brightness {version} diagnostics" + Environment.NewLine +
                $"Started: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}" + Environment.NewLine +
                $"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})" + Environment.NewLine +
                $"Process architecture: {RuntimeInformation.ProcessArchitecture}" + Environment.NewLine +
                Environment.NewLine +
                Environment.NewLine;
            lock (_gate)
            {
                File.WriteAllText(FilePath, header, Utf8NoBom);
            }
        }
        catch (Exception)
        {
            // Diagnostics are optional; never prevent the app from starting.
        }
    }

    public void Write(string message)
    {
        try
        {
            EnsureDirectory();
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}";
            lock (_gate)
            {
                File.AppendAllText(FilePath, line, Utf8NoBom);
            }
        }
        catch (Exception)
        {
            // Diagnostics are optional; never break monitor or gesture control.
        }
    }

    private void EnsureDirectory()
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}
