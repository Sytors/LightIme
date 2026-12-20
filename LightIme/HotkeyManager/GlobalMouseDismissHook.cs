using System.Diagnostics;
using System.Runtime.InteropServices;
using LightIme.Native;

namespace LightIme.HotkeyManager;

/// <summary>
/// Ultra-lightweight WH_MOUSE_LL listener that instantly dismisses the Companion Bar
/// when the user clicks anywhere outside it. When the bar is hidden, callback returns in nanoseconds.
/// </summary>
public sealed class GlobalMouseDismissHook : IDisposable
{
    private readonly NativeMethods.LowLevelMouseProc _callback;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _disposed;

    /// <summary>
    /// Predicate returning true if the given physical screen point falls inside the Companion Bar window.
    /// </summary>
    public Func<int, int, bool>? IsPointInsideOverlay { get; set; }

    /// <summary>
    /// Fast volatile flag checked before reading hook struct so idle overhead is practically zero.
    /// </summary>
    public volatile bool IsOverlayVisible;

    public event Action? OutsideClicked;

    public GlobalMouseDismissHook()
    {
        _callback = HookProc;
    }

    public void Install()
    {
        if (_hookHandle != IntPtr.Zero) return;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _callback, moduleHandle, 0);
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsOverlayVisible)
        {
            int msg = wParam.ToInt32();
            if (msg is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                bool inside = IsPointInsideOverlay?.Invoke(info.pt.X, info.pt.Y) ?? false;
                if (!inside)
                {
                    OutsideClicked?.Invoke();
                }
            }
        }
        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
