using System.Runtime.InteropServices;
using LightIme.Models;
using LightIme.Native;

namespace LightIme.ImeController;

/// <summary>
/// Connects LightIme to the computer's existing Windows IME (Microsoft Pinyin, Sogou, WeType, QQ, RIME, etc.)
/// without DLL injection:
/// - Reads native conversion state via Win32 IMM32 when available
/// - Switches state via IMM32 and/or configurable native hotkey bridge (Shift / Ctrl+Space).
/// </summary>
public static class SystemImeSync
{
    public static bool TryQueryNativeChineseMode(out bool isChinese)
    {
        isChinese = false;
        try
        {
            IntPtr imeWnd = GetForegroundImeWindow();
            if (imeWnd == IntPtr.Zero) return false;

            IntPtr openOk = NativeMethods.SendMessageTimeout(
                imeWnd,
                NativeMethods.WM_IME_CONTROL,
                (IntPtr)NativeMethods.IMC_GETOPENSTATUS,
                IntPtr.Zero,
                NativeMethods.SMTO_ABORTIFHUNG,
                60,
                out IntPtr openStatus);

            if (openOk == IntPtr.Zero) return false;
            if (openStatus == IntPtr.Zero)
            {
                isChinese = false;
                return true;
            }

            IntPtr convOk = NativeMethods.SendMessageTimeout(
                imeWnd,
                NativeMethods.WM_IME_CONTROL,
                (IntPtr)NativeMethods.IMC_GETCONVERSIONMODE,
                IntPtr.Zero,
                NativeMethods.SMTO_ABORTIFHUNG,
                60,
                out IntPtr convMode);

            if (convOk == IntPtr.Zero) return false;
            isChinese = (convMode.ToInt32() & NativeMethods.IME_CMODE_NATIVE) != 0;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void SwitchNativeImeAsync(bool targetChinese, NativeSwitchMethod method)
    {
        _ = Task.Run(() => SwitchNativeIme(targetChinese, method));
    }

    public static bool SwitchNativeIme(bool targetChinese, NativeSwitchMethod method)
    {
        switch (method)
        {
            case NativeSwitchMethod.ShiftBridge:
                NativeMethods.SendVirtualKeyTap(NativeMethods.VK_LSHIFT);
                return true;

            case NativeSwitchMethod.CtrlSpaceBridge:
                NativeMethods.SendKeyCombo(NativeMethods.VK_CONTROL, NativeMethods.VK_SPACE);
                return true;

            case NativeSwitchMethod.Imm32Only:
                return TrySetNativeViaImm32(targetChinese);

            case NativeSwitchMethod.Imm32WithShiftFallback:
            default:
                if (TrySetNativeViaImm32(targetChinese))
                {
                    // Verify that IMM32 actually applied the desired conversion mode
                    if (TryQueryNativeChineseMode(out bool actual) && actual == targetChinese)
                    {
                        return true;
                    }
                }
                // Fallback for TSF/UWP/Electron/third-party IMEs that ignore IMC_SETCONVERSIONMODE
                NativeMethods.SendVirtualKeyTap(NativeMethods.VK_LSHIFT);
                return true;
        }
    }

    private static bool TrySetNativeViaImm32(bool chineseMode)
    {
        try
        {
            IntPtr imeWnd = GetForegroundImeWindow();
            if (imeWnd == IntPtr.Zero) return false;

            NativeMethods.SendMessageTimeout(
                imeWnd,
                NativeMethods.WM_IME_CONTROL,
                (IntPtr)NativeMethods.IMC_SETOPENSTATUS,
                (IntPtr)(chineseMode ? 1 : 0),
                NativeMethods.SMTO_ABORTIFHUNG,
                80,
                out _);

            IntPtr ok = NativeMethods.SendMessageTimeout(
                imeWnd,
                NativeMethods.WM_IME_CONTROL,
                (IntPtr)NativeMethods.IMC_GETCONVERSIONMODE,
                IntPtr.Zero,
                NativeMethods.SMTO_ABORTIFHUNG,
                80,
                out IntPtr currentModePtr);

            int currentMode = ok != IntPtr.Zero ? currentModePtr.ToInt32() : 0;
            int newMode = chineseMode
                ? (currentMode | NativeMethods.IME_CMODE_NATIVE | NativeMethods.IME_CMODE_SYMBOL)
                : (currentMode & ~(NativeMethods.IME_CMODE_NATIVE | NativeMethods.IME_CMODE_SYMBOL | NativeMethods.IME_CMODE_FULLSHAPE));

            IntPtr setOk = NativeMethods.SendMessageTimeout(
                imeWnd,
                NativeMethods.WM_IME_CONTROL,
                (IntPtr)NativeMethods.IMC_SETCONVERSIONMODE,
                (IntPtr)newMode,
                NativeMethods.SMTO_ABORTIFHUNG,
                80,
                out _);

            return setOk != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }

    private static IntPtr GetForegroundImeWindow()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return IntPtr.Zero;

        IntPtr targetHwnd = fg;
        uint threadId = NativeMethods.GetWindowThreadProcessId(fg, out _);
        if (threadId != 0)
        {
            var gui = new NativeMethods.GUITHREADINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>()
            };
            if (NativeMethods.GetGUIThreadInfo(threadId, ref gui) && gui.hwndFocus != IntPtr.Zero)
            {
                targetHwnd = gui.hwndFocus;
            }
        }

        IntPtr imeWnd = NativeMethods.ImmGetDefaultIMEWnd(targetHwnd);
        if (imeWnd == IntPtr.Zero && targetHwnd != fg)
        {
            imeWnd = NativeMethods.ImmGetDefaultIMEWnd(fg);
        }
        return imeWnd;
    }
}
