using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LightIme.ImeController;
using LightIme.Models;
using LightIme.Native;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;

namespace LightIme.OverlayUI;

/// <summary>
/// Non-activating (WS_EX_NOACTIVATE + WM_MOUSEACTIVATE=MA_NOACTIVATE) Companion Pinned Bar.
/// Supports Light / Dark / Auto system theme and floats cleanly ABOVE the caret.
/// </summary>
public partial class CandidateWindow : Window
{
    // Light palette
    private static readonly WpfBrush LightCardBg = new SolidColorBrush(WpfColor.FromArgb(0xFA, 0xFF, 0xFF, 0xFF));
    private static readonly WpfBrush LightCardBorder = new SolidColorBrush(WpfColor.FromRgb(0xCB, 0xD5, 0xE1));
    private static readonly WpfBrush LightPrimaryBg = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));
    private static readonly WpfBrush LightHoverBg = new SolidColorBrush(WpfColor.FromRgb(0xF1, 0xF5, 0xF9));
    private static readonly WpfBrush LightNormalFg = new SolidColorBrush(WpfColor.FromRgb(0x1E, 0x29, 0x3B));
    private static readonly WpfBrush LightPinyinFg = new SolidColorBrush(WpfColor.FromRgb(0x47, 0x55, 0x69));
    private static readonly WpfBrush LightHintFg = new SolidColorBrush(WpfColor.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly WpfBrush LightKeycapBg = new SolidColorBrush(WpfColor.FromRgb(0xF1, 0xF5, 0xF9));
    private static readonly WpfBrush LightKeycapFg = new SolidColorBrush(WpfColor.FromRgb(0x64, 0x74, 0x8B));
    private static readonly WpfBrush LightTitlePillBg = new SolidColorBrush(WpfColor.FromRgb(0xEF, 0xF6, 0xFF));
    private static readonly WpfBrush LightTitlePillFg = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

    // Dark palette
    private static readonly WpfBrush DarkCardBg = new SolidColorBrush(WpfColor.FromArgb(0xF5, 0x1E, 0x29, 0x3B));
    private static readonly WpfBrush DarkCardBorder = new SolidColorBrush(WpfColor.FromRgb(0x33, 0x41, 0x55));
    private static readonly WpfBrush DarkPrimaryBg = new SolidColorBrush(WpfColor.FromRgb(0x3B, 0x82, 0xF6));
    private static readonly WpfBrush DarkHoverBg = new SolidColorBrush(WpfColor.FromRgb(0x33, 0x41, 0x55));
    private static readonly WpfBrush DarkNormalFg = new SolidColorBrush(WpfColor.FromRgb(0xF1, 0xF5, 0xF9));
    private static readonly WpfBrush DarkPinyinFg = new SolidColorBrush(WpfColor.FromRgb(0xCB, 0xD5, 0xE1));
    private static readonly WpfBrush DarkHintFg = new SolidColorBrush(WpfColor.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly WpfBrush DarkKeycapBg = new SolidColorBrush(WpfColor.FromRgb(0x33, 0x41, 0x55));
    private static readonly WpfBrush DarkKeycapFg = new SolidColorBrush(WpfColor.FromRgb(0xCB, 0xD5, 0xE1));
    private static readonly WpfBrush DarkTitlePillBg = new SolidColorBrush(WpfColor.FromRgb(0x1E, 0x3A, 0x5F));
    private static readonly WpfBrush DarkTitlePillFg = new SolidColorBrush(WpfColor.FromRgb(0x93, 0xC5, 0xFD));

    private static readonly WpfBrush KeycapPrimaryBg = new SolidColorBrush(WpfColor.FromArgb(0x36, 0xFF, 0xFF, 0xFF));
    private static readonly WpfBrush PhraseBadgeBg = new SolidColorBrush(WpfColor.FromRgb(0xED, 0xE9, 0xFE));
    private static readonly WpfBrush PhraseBadgeFg = new SolidColorBrush(WpfColor.FromRgb(0x6D, 0x28, 0xD9));
    private static readonly WpfBrush PersonalBadgeBg = new SolidColorBrush(WpfColor.FromRgb(0xFE, 0xF3, 0xC7));
    private static readonly WpfBrush PersonalBadgeFg = new SolidColorBrush(WpfColor.FromRgb(0xB4, 0x53, 0x09));
    private static readonly WpfBrush CloudBadgeBg = new SolidColorBrush(WpfColor.FromRgb(0xE0, 0xF2, 0xFE));
    private static readonly WpfBrush CloudBadgeFg = new SolidColorBrush(WpfColor.FromRgb(0x03, 0x69, 0xA1));

    private readonly DispatcherTimer _idleTimer;
    private AppThemeMode _themeMode = AppThemeMode.Auto;
    private CaretAnchor _lastAnchor;
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _wasVisible;

    public event Action<int>? CandidateClicked;
    public event Action? IdleDismissRequested;
    public event Action<bool>? VisibilityStateChanged;

    public CandidateWindow()
    {
        InitializeComponent();
        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _idleTimer.Tick += (_, _) =>
        {
            _idleTimer.Stop();
            IdleDismissRequested?.Invoke();
        };
    }

    public void SetThemeMode(AppThemeMode mode) => _themeMode = mode;

    public bool ContainsPhysicalPoint(int screenX, int screenY)
    {
        IntPtr h = _hwnd;
        if (h == IntPtr.Zero || !_wasVisible) return false;
        if (!NativeMethods.GetWindowRect(h, out var rect)) return false;
        return screenX >= rect.Left && screenX <= rect.Right && screenY >= rect.Top && screenY <= rect.Bottom;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        if (HwndSource.FromHwnd(_hwnd) is { } source)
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

    public void UpdateState(CompanionStateSnapshot snapshot)
    {
        if (!snapshot.IsVisible || snapshot.Candidates.Count == 0)
        {
            _idleTimer.Stop();
            if (_wasVisible)
            {
                _wasVisible = false;
                VisibilityStateChanged?.Invoke(false);
            }
            if (IsVisible)
            {
                Hide();
            }
            return;
        }

        _idleTimer.Stop();
        _idleTimer.Start();

        bool dark = ThemeHelper.ShouldUseDarkTheme(_themeMode);
        ApplyChromeTheme(dark, snapshot);

        PinyinText.Text = snapshot.ObservedPinyin;
        CloudBadge.Visibility = snapshot.HasCloudResults ? Visibility.Visible : Visibility.Collapsed;
        RebuildItems(snapshot.Candidates, snapshot.CommitKeyLabel, dark);

        bool firstAppear = !_wasVisible;
        _wasVisible = true;
        if (firstAppear)
        {
            VisibilityStateChanged?.Invoke(true);
        }

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        if (firstAppear)
        {
            _lastAnchor = CaretLocator.LocateCurrentCaret();
        }

        if (_lastAnchor.WorkAreaDip.Width > 0)
        {
            PlaceAboveCaret(_lastAnchor);
        }
    }

    private void ApplyChromeTheme(bool dark, CompanionStateSnapshot snapshot)
    {
        RootCard.Background = dark ? DarkCardBg : LightCardBg;
        RootCard.BorderBrush = dark ? DarkCardBorder : LightCardBorder;
        TitlePill.Background = dark ? DarkTitlePillBg : LightTitlePillBg;
        TitlePillText.Foreground = dark ? DarkTitlePillFg : LightTitlePillFg;
        TitlePillText.Text = snapshot.IsEnglishSnippetMode ? "快捷短语" : "置顶推荐";
        PinyinText.Foreground = dark ? DarkPinyinFg : LightPinyinFg;
        HintText.Foreground = dark ? DarkHintFg : LightHintFg;
        HintText.Text = $"{snapshot.CommitKeyLabel} 上屏首选 · 忽略不打扰原输入法";
    }

    private void RebuildItems(IReadOnlyList<CandidateItem> items, string commitKeyLabel, bool dark)
    {
        CandidatesPanel.Children.Clear();

        WpfBrush primaryBg = dark ? DarkPrimaryBg : LightPrimaryBg;
        WpfBrush hoverBg = dark ? DarkHoverBg : LightHoverBg;
        WpfBrush normalFg = dark ? DarkNormalFg : LightNormalFg;
        WpfBrush keycapBg = dark ? DarkKeycapBg : LightKeycapBg;
        WpfBrush keycapFg = dark ? DarkKeycapFg : LightKeycapFg;

        for (int i = 0; i < items.Count; i++)
        {
            int slotIndex = i;
            CandidateItem item = items[i];
            bool isPrimary = i == 0;

            var row = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            var keycap = new Border
            {
                Padding = new Thickness(4.5, 1, 4.5, 1),
                Margin = new Thickness(0, 0, 5, 0),
                CornerRadius = new CornerRadius(4),
                Background = isPrimary ? KeycapPrimaryBg : keycapBg,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isPrimary ? commitKeyLabel : $"Alt+{i + 1}",
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = isPrimary ? WpfBrushes.White : keycapFg
                }
            };
            row.Children.Add(keycap);

            row.Children.Add(new TextBlock
            {
                Text = item.DisplayPreview.Replace("\r", "").Replace("\n", " ↵ "),
                FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
                FontSize = 14,
                FontWeight = isPrimary ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isPrimary ? WpfBrushes.White : normalFg,
                VerticalAlignment = VerticalAlignment.Center
            });

            if (!string.IsNullOrEmpty(item.Badge))
            {
                (WpfBrush bg, WpfBrush fg) = item.Source switch
                {
                    CandidateSource.QuickPhrase => (PhraseBadgeBg, PhraseBadgeFg),
                    CandidateSource.Personal => (PersonalBadgeBg, PersonalBadgeFg),
                    _ => (CloudBadgeBg, CloudBadgeFg)
                };

                var badge = new Border
                {
                    Margin = new Thickness(5, 0, 0, 0),
                    Padding = new Thickness(4, 0.5, 4, 0.5),
                    CornerRadius = new CornerRadius(3),
                    Background = isPrimary
                        ? new SolidColorBrush(WpfColor.FromArgb(0x36, 0xFF, 0xFF, 0xFF))
                        : bg,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = item.Badge,
                        FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
                        FontSize = 9.5,
                        Foreground = isPrimary ? WpfBrushes.White : fg
                    }
                };
                row.Children.Add(badge);
            }

            var container = new Border
            {
                Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0),
                Padding = new Thickness(7, 3.5, 8, 3.5),
                CornerRadius = new CornerRadius(6),
                Background = isPrimary ? primaryBg : WpfBrushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = item.Text,
                Child = row
            };

            container.MouseEnter += (_, _) =>
            {
                if (!isPrimary) container.Background = hoverBg;
            };
            container.MouseLeave += (_, _) =>
            {
                if (!isPrimary) container.Background = WpfBrushes.Transparent;
            };
            container.MouseLeftButtonDown += (_, args) =>
            {
                args.Handled = true;
                CandidateClicked?.Invoke(slotIndex);
            };

            CandidatesPanel.Children.Add(container);
        }
    }

    private void PlaceAboveCaret(CaretAnchor anchor)
    {
        double width = ActualWidth > 10 ? ActualWidth : 340;
        double height = ActualHeight > 10 ? ActualHeight : 64;
        var wa = anchor.WorkAreaDip;

        double targetX = anchor.DipX - 6;
        double targetY = anchor.DipY - height - 6;

        if (targetY < wa.Top + 4)
        {
            targetY = anchor.DipY + anchor.LineHeightDip + 6;
        }

        targetX = Math.Clamp(targetX, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - width - 4));
        targetY = Math.Clamp(targetY, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - height - 4));

        Left = targetX;
        Top = targetY;
    }
}
