using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using LightIme.Native;
using WinFormsScreen = System.Windows.Forms.Screen;

namespace LightIme.OverlayUI;

public readonly record struct CaretAnchor(
    double DipX,
    double DipY,
    double LineHeightDip,
    Rect WorkAreaDip,
    bool IsMouseFallback);

/// <summary>
/// 3-tier DPI-aware caret locator:
/// 1. Win32 GetGUIThreadInfo (instant 0.02ms for classic Win32/WinForms editors)
/// 2. UI Automation TextPattern2 / TextPattern (Chrome, Edge, VS Code, Win11 Notepad, Word, WPF)
/// 3. Cursor position fallback (games, custom canvas, terminals without caret accessibility)
/// Protected with a strict timeout so sluggish foreground apps can never stall typing.
/// </summary>
public static class CaretLocator
{
    private const int UiaTimeoutMs = 70;

    public static CaretAnchor LocateCurrentCaret()
    {
        // Tier 1: Fast Win32 GetGUIThreadInfo
        if (TryLocateViaGuiThreadInfo(out var win32Rect))
        {
            return ToDipAnchor(win32Rect, isMouseFallback: false);
        }

        // Tier 2: UI Automation (guarded with strict timeout to guarantee zero typing lag)
        if (TryLocateViaUiAutomation(out var uiaRect))
        {
            return ToDipAnchor(uiaRect, isMouseFallback: false);
        }

        // Tier 3: Mouse cursor fallback
        if (NativeMethods.GetCursorPos(out var pt))
        {
            var fallbackRect = new Rect(pt.X + 8, pt.Y + 4, 2, 22);
            return ToDipAnchor(fallbackRect, isMouseFallback: true);
        }

        return new CaretAnchor(200, 200, 22, new Rect(0, 0, 1280, 720), IsMouseFallback: true);
    }

    private static bool TryLocateViaGuiThreadInfo(out Rect physicalRect)
    {
        physicalRect = Rect.Empty;
        try
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            uint threadId = NativeMethods.GetWindowThreadProcessId(fg, out _);
            if (threadId == 0) return false;

            var gui = new NativeMethods.GUITHREADINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>()
            };

            if (!NativeMethods.GetGUIThreadInfo(threadId, ref gui) || gui.hwndCaret == IntPtr.Zero)
            {
                return false;
            }

            int height = gui.rcCaret.Bottom - gui.rcCaret.Top;
            if (height < 4 || height > 160)
            {
                return false;
            }

            var pt = new NativeMethods.POINT { X = gui.rcCaret.Left, Y = gui.rcCaret.Top };
            if (!NativeMethods.ClientToScreen(gui.hwndCaret, ref pt))
            {
                return false;
            }

            // Guard against bogus (0,0) coordinates reported by some custom frameworks
            if (pt.X == 0 && pt.Y == 0 && gui.rcCaret.Left == 0 && gui.rcCaret.Top == 0)
            {
                return false;
            }

            physicalRect = new Rect(pt.X, pt.Y, Math.Max(2, gui.rcCaret.Right - gui.rcCaret.Left), height);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryLocateViaUiAutomation(out Rect physicalRect)
    {
        physicalRect = Rect.Empty;
        try
        {
            var task = Task.Run(QueryUiAutomationRect);
            if (task.Wait(UiaTimeoutMs) && !task.Result.IsEmpty)
            {
                physicalRect = task.Result;
                return true;
            }
        }
        catch
        {
            // Ignore COM / UIA exceptions from protected or terminating windows
        }

        return false;
    }

    private static Rect QueryUiAutomationRect()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null) return Rect.Empty;

            // TextPattern.GetSelection returns the active caret range in Chrome, Edge, VS Code, Win11 Notepad, Word, WPF
            if (focused.TryGetCurrentPattern(TextPattern.Pattern, out object patternObj) && patternObj is TextPattern tp)
            {
                var selections = tp.GetSelection();
                if (selections is { Length: > 0 })
                {
                    var rect = ExtractRectFromTextRange(selections[0]);
                    if (!rect.IsEmpty) return rect;
                }
            }

            // Fallback within UIA: small single-line input control bounding box (e.g. search bar / address bar)
            var bounds = focused.Current.BoundingRectangle;
            if (!bounds.IsEmpty && bounds.Width > 20 && bounds.Height is >= 14 and <= 64 &&
                !double.IsInfinity(bounds.X) && !double.IsInfinity(bounds.Y))
            {
                return new Rect(bounds.X + 8, bounds.Y, 2, bounds.Height);
            }
        }
        catch
        {
            // Swallow UIA COM faults
        }

        return Rect.Empty;
    }

    private static Rect ExtractRectFromTextRange(TextPatternRange? range)
    {
        if (range is null) return Rect.Empty;

        var rects = range.GetBoundingRectangles();
        if (rects is { Length: > 0 } && IsValidRect(rects[^1]))
        {
            return rects[^1];
        }

        // Degenerate caret at end/start of line: clone & expand 1 character backward or forward
        try
        {
            var clone = range.Clone();
            int moved = clone.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
            if (moved != 0)
            {
                var backRects = clone.GetBoundingRectangles();
                if (backRects is { Length: > 0 } && IsValidRect(backRects[^1]))
                {
                    var r = backRects[^1];
                    return new Rect(r.Right, r.Top, 2, r.Height);
                }
            }

            var fwdClone = range.Clone();
            int fwdMoved = fwdClone.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 1);
            if (fwdMoved != 0)
            {
                var fwdRects = fwdClone.GetBoundingRectangles();
                if (fwdRects is { Length: > 0 } && IsValidRect(fwdRects[0]))
                {
                    var r = fwdRects[0];
                    return new Rect(r.Left, r.Top, 2, r.Height);
                }
            }
        }
        catch
        {
            // Ignore unsupported TextUnit expansion
        }

        return Rect.Empty;
    }

    private static bool IsValidRect(Rect r)
    {
        return !r.IsEmpty
               && !double.IsNaN(r.X) && !double.IsNaN(r.Y)
               && !double.IsInfinity(r.X) && !double.IsInfinity(r.Y)
               && r.Height is >= 4 and <= 200;
    }

    private static CaretAnchor ToDipAnchor(Rect physicalRect, bool isMouseFallback)
    {
        var centerPt = new NativeMethods.POINT
        {
            X = (int)Math.Round(physicalRect.X),
            Y = (int)Math.Round(physicalRect.Y)
        };

        double scale = GetMonitorScale(centerPt);
        var screen = WinFormsScreen.FromPoint(new System.Drawing.Point(centerPt.X, centerPt.Y));
        var wa = screen.WorkingArea;

        var workAreaDip = new Rect(
            wa.Left / scale,
            wa.Top / scale,
            wa.Width / scale,
            wa.Height / scale);

        double dipX = physicalRect.X / scale;
        double dipY = physicalRect.Y / scale;
        double lineHeightDip = Math.Clamp(physicalRect.Height / scale, 16, 60);

        return new CaretAnchor(dipX, dipY, lineHeightDip, workAreaDip, isMouseFallback);
    }

    private static double GetMonitorScale(NativeMethods.POINT pt)
    {
        try
        {
            IntPtr hmon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (hmon != IntPtr.Zero && NativeMethods.GetDpiForMonitor(hmon, 0, out uint dpiX, out _) == 0 && dpiX >= 96)
            {
                return dpiX / 96.0;
            }
        }
        catch
        {
            // Fallback to 100% DPI
        }
        return 1.0;
    }
}
