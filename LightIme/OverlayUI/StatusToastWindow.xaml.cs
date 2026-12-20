using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LightIme.Native;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace LightIme.OverlayUI;

/// <summary>
/// Minimalist 0.6s auto-fade mode badge ("中" / "EN") shown near the text caret on language switch.
/// Click-through (WS_EX_TRANSPARENT) and non-activating (WS_EX_NOACTIVATE).
/// </summary>
public partial class StatusToastWindow : Window
{
    private static readonly WpfBrush ChineseBg = new SolidColorBrush(WpfColor.FromArgb(0xEE, 0x25, 0x63, 0xEB));
    private static readonly WpfBrush EnglishBg = new SolidColorBrush(WpfColor.FromArgb(0xEE, 0x33, 0x41, 0x55));

    private int _animationVersion;

    public StatusToastWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_NOACTIVATE
                 | NativeMethods.WS_EX_TOOLWINDOW
                 | NativeMethods.WS_EX_TOPMOST
                 | NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        if (HwndSource.FromHwnd(hwnd) is { } source)
        {
            source.AddHook(WndProc);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    public void ShowModeToast(bool isChineseMode)
    {
        int version = ++_animationVersion;

        BeginAnimation(OpacityProperty, null);
        Opacity = 1.0;

        ModeLabel.Text = isChineseMode ? "中" : "EN";
        PillBorder.Background = isChineseMode ? ChineseBg : EnglishBg;

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();

        var anchor = CaretLocator.LocateCurrentCaret();
        double w = ActualWidth > 10 ? ActualWidth : 52;
        double h = ActualHeight > 10 ? ActualHeight : 36;
        var wa = anchor.WorkAreaDip;

        // Place slightly above-right of caret so it never blocks active typing line
        double targetX = anchor.DipX + 12;
        double targetY = anchor.DipY - h - 2;
        if (targetY < wa.Top + 4)
        {
            targetY = anchor.DipY + anchor.LineHeightDip + 4;
        }

        Left = Math.Clamp(targetX, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - w - 4));
        Top = Math.Clamp(targetY, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - h - 4));

        // 0.6s total duration: brief hold (180ms) + smooth 420ms fade-out
        var fadeAnim = new DoubleAnimation
        {
            From = 1.0,
            To = 0.0,
            BeginTime = TimeSpan.FromMilliseconds(180),
            Duration = TimeSpan.FromMilliseconds(420),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        fadeAnim.Completed += (_, _) =>
        {
            if (_animationVersion == version)
            {
                Hide();
            }
        };

        BeginAnimation(OpacityProperty, fadeAnim);
    }
}
