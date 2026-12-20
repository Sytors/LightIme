using System.Diagnostics;
using LightIme.Native;

namespace LightIme.Native;

/// <summary>
/// Watches Windows foreground window switches via lightweight EVENT_SYSTEM_FOREGROUND hook
/// to support per-window Chinese/English state tracking and automatic English mode for terminals/IDEs.
/// </summary>
public sealed class ForegroundAppMonitor : IDisposable
{
    private readonly NativeMethods.WinEventDelegate _callback;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _disposed;

    public event Action<IntPtr, string>? ForegroundWindowChanged;

    public ForegroundAppMonitor()
    {
        _callback = OnWinEvent;
    }

    public void Start()
    {
        if (_hookHandle != IntPtr.Zero) return;
        _hookHandle = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _callback,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
    }

    public static string GetProcessNameForWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return string.Empty;
        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return string.Empty;
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd == IntPtr.Zero) return;
        string procName = GetProcessNameForWindow(hwnd);
        ForegroundWindowChanged?.Invoke(hwnd, procName);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
