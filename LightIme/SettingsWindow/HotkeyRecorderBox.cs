using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LightIme.Models;
using LightIme.Native;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace LightIme.SettingsWindow;

/// <summary>
/// Interactive hotkey recorder control: click to start recording, then press any single key
/// (e.g. CapsLock, Right Shift, Right Ctrl) or key combination (e.g. Alt + Space, Ctrl + ;).
/// </summary>
public sealed class HotkeyRecorderBox : Border
{
    private static readonly WpfBrush IdleBorderBrush = new SolidColorBrush(WpfColor.FromRgb(0xCB, 0xD5, 0xE1));
    private static readonly WpfBrush IdleBackground = new SolidColorBrush(WpfColor.FromRgb(0xF8, 0xFA, 0xFC));
    private static readonly WpfBrush RecordingBorderBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));
    private static readonly WpfBrush RecordingBackground = new SolidColorBrush(WpfColor.FromRgb(0xEF, 0xF6, 0xFF));
    private static readonly WpfBrush NormalTextBrush = new SolidColorBrush(WpfColor.FromRgb(0x0F, 0x17, 0x2A));
    private static readonly WpfBrush RecordingTextBrush = new SolidColorBrush(WpfColor.FromRgb(0x1D, 0x4E, 0xD8));

    private readonly TextBlock _label;
    private HotkeyBinding _binding = HotkeyBinding.Default();
    private bool _isRecording;
    private int _pendingSingleModifierVk;

    public event Action<bool>? RecordingStateChanged;
    public event Action<HotkeyBinding>? BindingChanged;

    public HotkeyBinding Binding
    {
        get => _binding.Clone();
        set
        {
            _binding = (value ?? HotkeyBinding.Default()).Clone();
            if (!_isRecording)
            {
                RefreshVisual();
            }
        }
    }

    public HotkeyRecorderBox()
    {
        Focusable = true;
        Cursor = System.Windows.Input.Cursors.Hand;
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1.5);
        Padding = new Thickness(12, 9, 12, 9);
        MinHeight = 40;

        _label = new TextBlock
        {
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        Child = _label;
        RefreshVisual();

        MouseLeftButtonDown += OnMouseDown;
        LostKeyboardFocus += OnLostFocus;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += OnPreviewKeyUp;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        Keyboard.Focus(this);
        StartRecording();
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_isRecording)
        {
            StopRecording();
        }
    }

    public void StartRecording()
    {
        if (_isRecording) return;
        _isRecording = true;
        _pendingSingleModifierVk = 0;
        RecordingStateChanged?.Invoke(true);
        RefreshVisual("请按下目标键位（单键或组合键，Esc 取消）...");
    }

    public void StopRecording()
    {
        if (!_isRecording) return;
        _isRecording = false;
        _pendingSingleModifierVk = 0;
        RecordingStateChanged?.Invoke(false);
        RefreshVisual();
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isRecording) return;
        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;

        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0;
        bool alt = (mods & ModifierKeys.Alt) != 0;
        bool shift = (mods & ModifierKeys.Shift) != 0;
        bool win = (mods & ModifierKeys.Windows) != 0;

        // Plain Esc cancels recording
        if (vk == NativeMethods.VK_ESCAPE && !ctrl && !alt && !shift && !win)
        {
            StopRecording();
            return;
        }

        // If a modifier key is pressed, hold it as a candidate for single-modifier binding (e.g. Right Shift)
        if (HotkeyBinding.IsModifierVirtualKey(vk))
        {
            if (_pendingSingleModifierVk == 0)
            {
                _pendingSingleModifierVk = vk;
                RefreshVisual($"{HotkeyBinding.GetVirtualKeyName(vk)}（松开绑定单键，或继续按其他键组合）");
            }
            return;
        }

        // Non-modifier key pressed -> finalize binding immediately (single key or combo)
        _pendingSingleModifierVk = 0;
        var newBinding = new HotkeyBinding
        {
            VirtualKey = vk,
            Ctrl = ctrl,
            Alt = alt,
            Shift = shift,
            Win = win
        };

        CommitBinding(newBinding);
    }

    private void OnPreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isRecording) return;
        e.Handled = true;

        if (_pendingSingleModifierVk == 0) return;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == _pendingSingleModifierVk)
        {
            int singleModVk = _pendingSingleModifierVk;
            _pendingSingleModifierVk = 0;
            CommitBinding(new HotkeyBinding { VirtualKey = singleModVk });
        }
    }

    private void CommitBinding(HotkeyBinding binding)
    {
        _binding = binding.Clone();
        StopRecording();
        BindingChanged?.Invoke(_binding.Clone());
    }

    private void RefreshVisual(string? overrideText = null)
    {
        BorderBrush = _isRecording ? RecordingBorderBrush : IdleBorderBrush;
        Background = _isRecording ? RecordingBackground : IdleBackground;
        _label.Foreground = _isRecording ? RecordingTextBrush : NormalTextBrush;
        _label.Text = overrideText ?? $"{_binding.ToDisplayString()}    （点击修改）";
    }
}
