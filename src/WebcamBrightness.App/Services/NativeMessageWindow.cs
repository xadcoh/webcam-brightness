using System.Runtime.InteropServices;

namespace WebcamBrightness.App.Services;

/// <summary>
/// A hidden message-only-style native window that owns the global hotkey and
/// listens for display changes. Both callbacks are raised on the UI thread.
/// </summary>
internal sealed class NativeMessageWindow : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int WmDisplayChange = 0x007E;
    private const int ToggleGestureHotkeyId = 0x5742;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const uint VirtualKeyB = 0x42;

    private bool _hotkeyRegistered;
    private bool _disposed;

    public NativeMessageWindow()
    {
        CreateHandle(new CreateParams());
        _hotkeyRegistered = RegisterHotKey(
            Handle,
            ToggleGestureHotkeyId,
            ModControl | ModAlt | ModNoRepeat,
            VirtualKeyB);
    }

    public event Action? HotkeyPressed;
    public event Action? DisplayChanged;

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmHotkey && message.WParam.ToInt64() == ToggleGestureHotkeyId)
        {
            try
            {
                HotkeyPressed?.Invoke();
            }
            catch (Exception)
            {
                // Never let a listener exception escape the window procedure.
            }

            return;
        }

        if (message.Msg == WmDisplayChange)
        {
            try
            {
                DisplayChanged?.Invoke();
            }
            catch (Exception)
            {
            }
        }

        base.WndProc(ref message);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Handle != IntPtr.Zero)
        {
            if (_hotkeyRegistered)
            {
                UnregisterHotKey(Handle, ToggleGestureHotkeyId);
                _hotkeyRegistered = false;
            }

            DestroyHandle();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
