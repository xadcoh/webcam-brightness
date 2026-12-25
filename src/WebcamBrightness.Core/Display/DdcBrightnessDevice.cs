namespace WebcamBrightness.Core.Display;

/// <summary>
/// Owns the physical-monitor handles for one HMONITOR and reads/writes VCP 0x10
/// through dxva2.dll. Direct low-level VCP 0x10 is preferred because many
/// external monitors do not implement the high-level Monitor Configuration API;
/// the high-level API is used when a monitor does not answer low-level reads.
/// Callers must not use an instance concurrently from several threads.
/// </summary>
public sealed class DdcBrightnessDevice : IDisposable
{
    private NativeMethods.PhysicalMonitor[] _physicalMonitors;
    private readonly int _index;
    private DdcBrightnessMethod _method;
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
        if (!DdcIo.TryAcquirePhysicalMonitors(descriptor.MonitorHandle, out var physical))
        {
            return null;
        }

        if (descriptor.PhysicalIndex < 0 || descriptor.PhysicalIndex >= physical.Length)
        {
            NativeMethods.DestroyPhysicalMonitors((uint)physical.Length, physical);
            return null;
        }

        var device = new DdcBrightnessDevice(physical, descriptor.PhysicalIndex);
        if (!DdcIo.TryReadBrightness(device.Handle, out var reading))
        {
            device.Dispose();
            return null;
        }

        device._method = reading.Method;
        device.CurrentRaw = reading.Current;
        device.MinimumRaw = reading.Minimum;
        device.MaximumRaw = reading.Maximum;
        DdcDiagnostics.Write(
            $"  opened '{descriptor.FriendlyName}' via {reading.Method}: " +
            $"raw={reading.Current} ({reading.Minimum}..{reading.Maximum})");
        return device;
    }

    public bool TryRead(out uint current, out uint minimum, out uint maximum)
    {
        if (_disposed)
        {
            current = minimum = maximum = 0;
            return false;
        }

        if (DdcIo.TryReadBrightness(Handle, out var reading))
        {
            current = reading.Current;
            minimum = reading.Minimum;
            maximum = reading.Maximum;
            return true;
        }

        current = minimum = maximum = 0;
        return false;
    }

    public bool TrySet(uint raw)
    {
        if (_disposed || raw < MinimumRaw || raw > MaximumRaw)
        {
            return false;
        }

        return DdcIo.TrySetBrightness(Handle, _method, raw);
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
