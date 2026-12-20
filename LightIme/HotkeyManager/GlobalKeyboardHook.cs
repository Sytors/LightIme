using System.Diagnostics;
using System.Runtime.InteropServices;
using LightIme.Models;
using LightIme.Native;

namespace LightIme.HotkeyManager;

public readonly struct KeyHookEventArgs
{
    public int VirtualKey { get; init; }
    public bool IsKeyDown { get; init; }
    public bool Ctrl { get; init; }
    public bool Alt { get; init; }
    public bool Shift { get; init; }
    public bool Win { get; init; }
    public bool CapsLockToggled { get; init; }
}

/// <summary>
/// Low-level global keyboard hook manager (WH_KEYBOARD_LL).
/// Handles single-key and combination toggle hotkeys with anti-loop and CapsLock hold/Shift preservation.
/// All work inside the hook callback is O(1) and non-blocking to guarantee zero typing latency.
/// </summary>
public sealed class GlobalKeyboardHook : IDisposable
{
    private readonly NativeMethods.LowLevelKeyboardProc _hookCallback;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _disposed;

    private HotkeyBinding _binding;
    private int _capsLockHoldThresholdMs;

    // Single-key state tracking
    private bool _capsPressActive;
    private bool _capsInterrupted;
    private long _capsPressTimestamp;

    private int _pendingModifierTapVk;
    private bool _comboSwallowedDown;
    private int _comboSwallowedVk;
    private bool _singleNonModDown;

    /// <summary>
    /// Temporarily suspends hotkey & IME interception while the Settings window is recording a new hotkey.
    /// </summary>
    public volatile bool IsPausedForRecording;

    /// <summary>
    /// Raised on the hook thread when the configured toggle hotkey triggers.
    /// Subscribers should offload any heavy UI/IO work asynchronously.
    /// </summary>
    public event Action? ToggleHotkeyTriggered;

    /// <summary>
    /// Synchronous key interceptor for ImeController. Return true to swallow the key event.
    /// </summary>
    public Func<KeyHookEventArgs, bool>? KeyInterceptor { get; set; }

    public GlobalKeyboardHook(HotkeyBinding binding, int capsLockHoldThresholdMs = 400)
    {
        _binding = binding.Clone();
        _capsLockHoldThresholdMs = Math.Clamp(capsLockHoldThresholdMs, 200, 1500);
        _hookCallback = HookProc;
    }

    public void UpdateBinding(HotkeyBinding binding, int capsLockHoldThresholdMs = 400)
    {
        _binding = binding.Clone();
        _capsLockHoldThresholdMs = Math.Clamp(capsLockHoldThresholdMs, 200, 1500);
        ResetTransientState();
    }

    public void Install()
    {
        if (_hookHandle != IntPtr.Zero) return;

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _hookCallback, moduleHandle, 0);
        if (_hookHandle == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"无法安装全局键盘钩子 (Win32 Error {err})。");
        }
    }

    public void Uninstall()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
        ResetTransientState();
    }

    private void ResetTransientState()
    {
        _capsPressActive = false;
        _capsInterrupted = false;
        _pendingModifierTapVk = 0;
        _comboSwallowedDown = false;
        _comboSwallowedVk = 0;
        _singleNonModDown = false;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || IsPausedForRecording)
        {
            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        int msg = wParam.ToInt32();
        bool isKeyDown = msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
        bool isKeyUp = msg is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;
        if (!isKeyDown && !isKeyUp)
        {
            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);

        // Anti-loop guard: immediately pass through any event we ourselves injected.
        if (kb.dwExtraInfo == NativeMethods.INJECTED_EXTRA_INFO)
        {
            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        int vk = (int)kb.vkCode;
        bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
        bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
        bool shift = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
        bool win = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);

        // 1. Check toggle hotkey first.
        if (ProcessToggleHotkey(vk, isKeyDown, isKeyUp, ctrl, alt, shift, win))
        {
            return (IntPtr)1; // Swallow key
        }

        // 2. Delegate to ImeController key interceptor.
        var interceptor = KeyInterceptor;
        if (interceptor is not null)
        {
            var args = new KeyHookEventArgs
            {
                VirtualKey = vk,
                IsKeyDown = isKeyDown,
                Ctrl = ctrl,
                Alt = alt,
                Shift = shift,
                Win = win,
                CapsLockToggled = NativeMethods.IsCapsLockToggled()
            };

            if (interceptor(args))
            {
                return (IntPtr)1;
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    /// <summary>
    /// Pure testable state machine for toggle hotkey matching.
    /// Returns true if the OS key event should be swallowed.
    /// </summary>
    internal bool ProcessToggleHotkey(int vk, bool isKeyDown, bool isKeyUp, bool ctrl, bool alt, bool shift, bool win)
    {
        var binding = _binding;

        // Case A: Bound to single CapsLock
        if (binding.IsSingleKey && binding.VirtualKey == NativeMethods.VK_CAPITAL)
        {
            if (vk == NativeMethods.VK_CAPITAL)
            {
                // Shift + CapsLock preserves native Caps Lock directly.
                if (shift && !_capsPressActive)
                {
                    return false;
                }

                if (isKeyDown)
                {
                    if (!_capsPressActive)
                    {
                        _capsPressActive = true;
                        _capsInterrupted = ctrl || alt || win;
                        _capsPressTimestamp = Stopwatch.GetTimestamp();
                    }
                    return true; // Swallow CapsLock down (including auto-repeat)
                }

                if (isKeyUp && _capsPressActive)
                {
                    _capsPressActive = false;
                    double elapsedMs = Stopwatch.GetElapsedTime(_capsPressTimestamp).TotalMilliseconds;
                    bool interrupted = _capsInterrupted;
                    _capsInterrupted = false;

                    if (!interrupted)
                    {
                        if (elapsedMs >= _capsLockHoldThresholdMs)
                        {
                            // Long press preserves native CapsLock toggle.
                            NativeMethods.SendVirtualKeyTap(NativeMethods.VK_CAPITAL);
                        }
                        else
                        {
                            ToggleHotkeyTriggered?.Invoke();
                        }
                    }

                    return true; // Swallow CapsLock up
                }
            }
            else if (_capsPressActive && isKeyDown)
            {
                _capsInterrupted = true;
            }

            return false;
        }

        // Case B: Bound to single modifier key (e.g. Right Shift, Right Ctrl, Left Alt)
        if (binding.IsModifierOnlyKey)
        {
            if (vk == binding.VirtualKey)
            {
                if (isKeyDown)
                {
                    // Start tap tracking only if no other modifier is already held.
                    bool otherModHeld = HasOtherModifierHeld(vk, ctrl, alt, shift, win);
                    if (!otherModHeld && _pendingModifierTapVk == 0)
                    {
                        _pendingModifierTapVk = vk;
                    }
                    else if (otherModHeld)
                    {
                        _pendingModifierTapVk = 0;
                    }
                }
                else if (isKeyUp)
                {
                    if (_pendingModifierTapVk == vk)
                    {
                        _pendingModifierTapVk = 0;
                        ToggleHotkeyTriggered?.Invoke();
                    }
                }
            }
            else if (isKeyDown)
            {
                // Any other key pressed while modifier is down cancels single-tap toggle (e.g. Right Shift + A).
                _pendingModifierTapVk = 0;
            }

            // Never swallow modifier keys themselves so normal Shift/Ctrl shortcuts keep working.
            return false;
        }

        // Case C: Bound to another non-modifier single key (e.g. ScrollLock, Pause, F12)
        if (binding.IsSingleKey)
        {
            if (vk == binding.VirtualKey && !ctrl && !alt && !shift && !win)
            {
                if (isKeyDown)
                {
                    if (!_singleNonModDown)
                    {
                        _singleNonModDown = true;
                        ToggleHotkeyTriggered?.Invoke();
                    }
                    return true;
                }
                if (isKeyUp && _singleNonModDown)
                {
                    _singleNonModDown = false;
                    return true;
                }
            }
            return false;
        }

        // Case D: Modifier combination (e.g. Alt + Space, Ctrl + ;)
        if (vk == binding.VirtualKey)
        {
            if (isKeyDown && MatchesModifiers(binding, ctrl, alt, shift, win))
            {
                if (!_comboSwallowedDown)
                {
                    _comboSwallowedDown = true;
                    _comboSwallowedVk = vk;
                    if (alt && !ctrl && !win)
                    {
                        // Prevent Alt release from focusing the foreground app's menu bar.
                        NativeMethods.SendVirtualKeyTap(NativeMethods.VK_MASK_ALT);
                    }
                    ToggleHotkeyTriggered?.Invoke();
                }
                return true;
            }

            if (isKeyUp && _comboSwallowedDown && _comboSwallowedVk == vk)
            {
                _comboSwallowedDown = false;
                _comboSwallowedVk = 0;
                return true;
            }
        }

        return false;
    }

    private static bool MatchesModifiers(HotkeyBinding binding, bool ctrl, bool alt, bool shift, bool win)
    {
        return binding.Ctrl == ctrl
               && binding.Alt == alt
               && binding.Shift == shift
               && binding.Win == win;
    }

    private static bool HasOtherModifierHeld(int vk, bool ctrl, bool alt, bool shift, bool win)
    {
        bool isShift = vk is NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or NativeMethods.VK_SHIFT;
        bool isCtrl = vk is NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or NativeMethods.VK_CONTROL;
        bool isAlt = vk is NativeMethods.VK_LMENU or NativeMethods.VK_RMENU or NativeMethods.VK_MENU;
        bool isWin = vk is NativeMethods.VK_LWIN or NativeMethods.VK_RWIN;

        return (!isCtrl && ctrl) || (!isAlt && alt) || (!isShift && shift) || (!isWin && win);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Uninstall();
    }
}
