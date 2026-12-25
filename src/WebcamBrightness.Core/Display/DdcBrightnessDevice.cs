namespace WebcamBrightness.Core.Display;

/// <summary>
/// Owns the physical-monitor handles for one HMONITOR and reads/writes VCP 0x10
/// through the Windows high-level monitor configuration API (dxva2.dll).
/// Callers must not use an instance concurrently from several threads.
/// </summary>
public sealed class DdcBrightnessDevice : IDisposable
{
    private NativeMethods.PhysicalMonitor[] _physicalMonitors;
    private readonly int _index;
    private bool _disposed;

    private DdcBrightnessDevice(NativeMethods.PhysicalMonitor[] physicalMonitors, int index)
    {
        _physicalMonitors = physicalMonitors;
        _index = index;
    }

    public uint MinimumRaw { get; private set; }
    public uint CurrentRaw { get; private set; }
    public uint MaximumRaw { get; private set; }

    private IntPtr Handle => _physicalMonitors[_index].Handle;

    public static DdcBrightnessDevice? Open(MonitorDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(descriptor.MonitorHandle, out var count) ||
            count == 0 ||
            count > 64 ||
            descriptor.PhysicalIndex < 0 ||
            descriptor.PhysicalIndex >= count)
        {
            return null;
        }

        var physical = new NativeMethods.PhysicalMonitor[count];
        if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(descriptor.MonitorHandle, count, physical))
        {
            return null;
        }

        var device = new DdcBrightnessDevice(physical, descriptor.PhysicalIndex);
        if (!device.TryRead(out var current, out var minimum, out var maximum) || maximum <= minimum)
        {
            device.Dispose();
            return null;
        }

        device.CurrentRaw = current;
        device.MinimumRaw = minimum;
        device.MaximumRaw = maximum;
        return device;
    }

    public bool TryRead(out uint current, out uint minimum, out uint maximum)
    {
        if (_disposed)
        {
            current = minimum = maximum = 0;
            return false;
        }

        return NativeMethods.GetMonitorBrightness(Handle, out minimum, out current, out maximum);
    }

    public bool TrySet(uint raw)
    {
        if (_disposed || raw < MinimumRaw || raw > MaximumRaw)
        {
            return false;
        }

        return NativeMethods.SetMonitorBrightness(Handle, raw);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_physicalMonitors.Length > 0)
        {
            NativeMethods.DestroyPhysicalMonitors((uint)_physicalMonitors.Length, _physicalMonitors);
            _physicalMonitors = [];
        }
    }
}
