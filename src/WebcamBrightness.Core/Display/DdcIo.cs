using System.Runtime.InteropServices;

namespace WebcamBrightness.Core.Display;

public enum DdcBrightnessMethod
{
    /// <summary>Direct MCCS VCP 0x10 luminance through Get/SetVCPFeature.</summary>
    LowLevelVcp10,

    /// <summary>Windows Monitor Configuration API Get/SetMonitorBrightness.</summary>
    HighLevelMonitorConfiguration,
}

internal readonly record struct DdcBrightnessReading(
    DdcBrightnessMethod Method,
    uint Minimum,
    uint Current,
    uint Maximum);

/// <summary>Optional diagnostic sink for DDC/CI troubleshooting. No image data is ever logged.</summary>
public static class DdcDiagnostics
{
    public static Action<string>? Sink { get; set; }

    internal static void Write(string message)
    {
        try
        {
            Sink?.Invoke(message);
        }
        catch (Exception)
        {
            // Diagnostics must never break monitor control.
        }
    }
}

/// <summary>
/// Low-level DDC/CI and physical-monitor I/O shared by enumeration and the
/// brightness worker. Many external monitors do not implement the high-level
/// Monitor Configuration API, so VCP 0x10 is tried first and the high-level API
/// is retained as a fallback.
/// </summary>
internal static class DdcIo
{
    public const byte VcpLuminance = 0x10;
    private const int AcquireAttempts = 3;
    private const uint MaximumPlausibleVcpValue = 65535;

    public static bool TryAcquirePhysicalMonitors(IntPtr monitorHandle, out NativeMethods.PhysicalMonitor[] monitors)
    {
        monitors = [];
        for (var attempt = 1; attempt <= AcquireAttempts; attempt++)
        {
            var countOk = NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(monitorHandle, out var count);
            var countError = countOk ? 0 : Marshal.GetLastWin32Error();
            if (!countOk || count == 0 || count > 64)
            {
                DdcDiagnostics.Write(
                    $"    physical count attempt {attempt}/{AcquireAttempts}: " +
                    $"{(countOk ? $"count={count}" : $"failed win32=0x{countError:X8}")}");
                if (attempt < AcquireAttempts)
                {
                    Thread.Sleep(80);
                }

                continue;
            }

            var candidates = new NativeMethods.PhysicalMonitor[count];
            var acquired = NativeMethods.GetPhysicalMonitorsFromHMONITOR(monitorHandle, count, candidates);
            var acquireError = acquired ? 0 : Marshal.GetLastWin32Error();
            if (!acquired)
            {
                DdcDiagnostics.Write(
                    $"    physical handles attempt {attempt}/{AcquireAttempts}: " +
                    $"GetPhysicalMonitorsFromHMONITOR failed win32=0x{acquireError:X8} (count={count})");
                if (attempt < AcquireAttempts)
                {
                    Thread.Sleep(80);
                }

                continue;
            }

            // A successful GetPhysicalMonitorsFromHMONITOR call is the validity
            // signal. Do not discard a zero hPhysicalMonitor: dxva2 can hand out
            // handle 0 for the first physical monitor of a process, and treating
            // it as "null" makes a perfectly controllable monitor disappear.
            monitors = candidates;
            return true;
        }

        return false;
    }

    public static bool TryReadBrightness(IntPtr physicalMonitor, out DdcBrightnessReading reading)
    {
        reading = default;
        bool lowOk = false;
        var lowError = 0;
        uint codeType = 0;
        uint lowCurrent = 0;
        uint lowMaximum = 0;

        // Some monitors need a moment after wake/input switch; one retry is
        // cheap compared with missing the monitor until a manual refresh.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            lowOk = NativeMethods.GetVCPFeatureAndVCPFeatureReply(
                physicalMonitor,
                VcpLuminance,
                out codeType,
                out lowCurrent,
                out lowMaximum);
            lowError = lowOk ? 0 : Marshal.GetLastWin32Error();
            if (lowOk)
            {
                break;
            }

            if (attempt == 1)
            {
                Thread.Sleep(40);
            }
        }

        if (lowOk && lowMaximum is > 0 and <= MaximumPlausibleVcpValue)
        {
            var current = Math.Min(lowCurrent, lowMaximum);
            reading = new DdcBrightnessReading(
                DdcBrightnessMethod.LowLevelVcp10,
                0,
                current,
                lowMaximum);
            DdcDiagnostics.Write(
                $"    VCP 0x10 read: OK current={lowCurrent}, max={lowMaximum}, type={codeType}" +
                (lowCurrent > lowMaximum ? " (current clamped)" : string.Empty));
            return true;
        }

        DdcDiagnostics.Write(
            lowOk
                ? $"    VCP 0x10 read: invalid reply current={lowCurrent}, max={lowMaximum}, type={codeType}"
                : $"    VCP 0x10 read: failed win32=0x{lowError:X8}");

        var highOk = NativeMethods.GetMonitorBrightness(
            physicalMonitor,
            out var highMinimum,
            out var highCurrent,
            out var highMaximum);
        var highError = highOk ? 0 : Marshal.GetLastWin32Error();
        if (highOk && highMaximum > highMinimum)
        {
            var current = Math.Clamp(highCurrent, highMinimum, highMaximum);
            reading = new DdcBrightnessReading(
                DdcBrightnessMethod.HighLevelMonitorConfiguration,
                highMinimum,
                current,
                highMaximum);
            DdcDiagnostics.Write(
                $"    high-level brightness read: OK min={highMinimum}, current={highCurrent}, max={highMaximum}");
            return true;
        }

        DdcDiagnostics.Write(
            highOk
                ? $"    high-level brightness read: invalid range min={highMinimum}, current={highCurrent}, max={highMaximum}"
                : $"    high-level brightness read: failed win32=0x{highError:X8}");
        return false;
    }

    public static bool TrySetBrightness(IntPtr physicalMonitor, DdcBrightnessMethod method, uint rawValue)
    {
        if (method == DdcBrightnessMethod.LowLevelVcp10)
        {
            var ok = NativeMethods.SetVCPFeature(physicalMonitor, VcpLuminance, rawValue);
            if (!ok)
            {
                var error = Marshal.GetLastWin32Error();
                DdcDiagnostics.Write($"    SetVCPFeature(0x10, {rawValue}) failed win32=0x{error:X8}");
            }

            return ok;
        }

        var highOk = NativeMethods.SetMonitorBrightness(physicalMonitor, rawValue);
        if (!highOk)
        {
            var error = Marshal.GetLastWin32Error();
            DdcDiagnostics.Write($"    SetMonitorBrightness({rawValue}) failed win32=0x{error:X8}");
        }

        return highOk;
    }
}
