using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WebcamBrightness.Core.Display;

/// <summary>A DDC/CI-brightness-capable physical monitor found on the interactive desktop.</summary>
public sealed record MonitorDescriptor(
    string StableId,
    string FriendlyName,
    string DeviceName,
    bool IsPrimary,
    int PhysicalIndex,
    uint MinimumRaw,
    uint CurrentRaw,
    uint MaximumRaw,
    IntPtr MonitorHandle)
{
    public string DisplayName =>
        $"{FriendlyName} — {DeviceName}{(IsPrimary ? " (primary)" : string.Empty)}";
}

/// <summary>
/// Enumerates the physical monitors attached to the current interactive desktop
/// and keeps only those whose luminance can be read over DDC/CI.
/// </summary>
public static class MonitorCatalog
{
    public static IReadOnlyList<MonitorDescriptor> Enumerate()
    {
        var displays = GetDisplayMonitors();
        var result = new List<MonitorDescriptor>();

        foreach (var display in displays)
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(display.Handle, out var count) ||
                count == 0 ||
                count > 64)
            {
                continue;
            }

            var physical = new NativeMethods.PhysicalMonitor[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(display.Handle, count, physical))
            {
                continue;
            }

            try
            {
                var device = default(NativeMethods.DisplayDevice);
                device.Size = Marshal.SizeOf<NativeMethods.DisplayDevice>();
                var haveDisplayDevice = NativeMethods.EnumDisplayDevices(
                    display.Info.DeviceName,
                    0,
                    ref device,
                    0);

                var deviceId = haveDisplayDevice ? device.DeviceId?.Trim() : null;
                var deviceString = haveDisplayDevice ? device.DeviceString?.Trim() : null;
                var deviceBaseId = string.IsNullOrWhiteSpace(deviceId)
                    ? display.Info.DeviceName
                    : deviceId;

                for (var i = 0; i < physical.Length; i++)
                {
                    var handle = physical[i].Handle;
                    if (handle == IntPtr.Zero)
                    {
                        continue;
                    }

                    if (!NativeMethods.GetMonitorBrightness(handle, out var minimum, out var current, out var maximum) ||
                        maximum == 0 ||
                        maximum <= minimum)
                    {
                        continue;
                    }

                    var description = physical[i].Description?.Trim();
                    var friendlyName = !string.IsNullOrWhiteSpace(description)
                        ? description
                        : !string.IsNullOrWhiteSpace(deviceString)
                            ? deviceString
                            : display.Info.DeviceName;

                    result.Add(new MonitorDescriptor(
                        $"{deviceBaseId}#{i}",
                        friendlyName,
                        display.Info.DeviceName,
                        (display.Info.Flags & NativeMethods.MonitorInfoPrimary) != 0,
                        i,
                        minimum,
                        current,
                        maximum,
                        display.Handle));
                }
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, physical);
            }
        }

        return result;
    }

    private static List<(IntPtr Handle, NativeMethods.MonitorInfoEx Info)> GetDisplayMonitors()
    {
        var displays = new List<(IntPtr Handle, NativeMethods.MonitorInfoEx Info)>();
        NativeMethods.MonitorEnumProc callback = (hMonitor, hdcMonitor, ref monitorRect, data) =>
        {
            var info = default(NativeMethods.MonitorInfoEx);
            info.Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>();
            if (NativeMethods.GetMonitorInfo(hMonitor, ref info))
            {
                displays.Add((hMonitor, info));
            }

            return true;
        };

        if (!NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enumerate the desktop displays.");
        }

        GC.KeepAlive(callback);
        return displays;
    }
}
