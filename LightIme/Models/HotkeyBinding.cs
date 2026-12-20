using System.Text.Json.Serialization;

namespace LightIme.Models;

/// <summary>
/// Represents a user-configurable toggle hotkey (supports both single keys and modifier combinations).
/// </summary>
public sealed class HotkeyBinding : IEquatable<HotkeyBinding>
{
    public int VirtualKey { get; set; } = Native.NativeMethods.VK_CAPITAL;
    public bool Ctrl { get; set; }
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public bool Win { get; set; }

    [JsonIgnore]
    public bool HasModifiers => Ctrl || Alt || Shift || Win;

    [JsonIgnore]
    public bool IsSingleKey => !HasModifiers;

    [JsonIgnore]
    public bool IsModifierOnlyKey => IsModifierVirtualKey(VirtualKey) && !HasModifiers;

    public static HotkeyBinding Default() => new() { VirtualKey = Native.NativeMethods.VK_CAPITAL };

    public HotkeyBinding Clone() => new()
    {
        VirtualKey = VirtualKey,
        Ctrl = Ctrl,
        Alt = Alt,
        Shift = Shift,
        Win = Win
    };

    public static bool IsModifierVirtualKey(int vk) => vk is
        Native.NativeMethods.VK_LSHIFT or Native.NativeMethods.VK_RSHIFT or Native.NativeMethods.VK_SHIFT or
        Native.NativeMethods.VK_LCONTROL or Native.NativeMethods.VK_RCONTROL or Native.NativeMethods.VK_CONTROL or
        Native.NativeMethods.VK_LMENU or Native.NativeMethods.VK_RMENU or Native.NativeMethods.VK_MENU or
        Native.NativeMethods.VK_LWIN or Native.NativeMethods.VK_RWIN;

    public static string GetVirtualKeyName(int vk) => vk switch
    {
        Native.NativeMethods.VK_CAPITAL => "CapsLock",
        Native.NativeMethods.VK_LSHIFT => "Left Shift",
        Native.NativeMethods.VK_RSHIFT => "Right Shift",
        Native.NativeMethods.VK_SHIFT => "Shift",
        Native.NativeMethods.VK_LCONTROL => "Left Ctrl",
        Native.NativeMethods.VK_RCONTROL => "Right Ctrl",
        Native.NativeMethods.VK_CONTROL => "Ctrl",
        Native.NativeMethods.VK_LMENU => "Left Alt",
        Native.NativeMethods.VK_RMENU => "Right Alt",
        Native.NativeMethods.VK_MENU => "Alt",
        Native.NativeMethods.VK_LWIN => "Left Win",
        Native.NativeMethods.VK_RWIN => "Right Win",
        Native.NativeMethods.VK_SPACE => "Space",
        Native.NativeMethods.VK_TAB => "Tab",
        Native.NativeMethods.VK_RETURN => "Enter",
        Native.NativeMethods.VK_ESCAPE => "Esc",
        Native.NativeMethods.VK_BACK => "Backspace",
        Native.NativeMethods.VK_OEM_1 => ";",
        Native.NativeMethods.VK_OEM_PLUS => "=",
        Native.NativeMethods.VK_OEM_COMMA => ",",
        Native.NativeMethods.VK_OEM_MINUS => "-",
        Native.NativeMethods.VK_OEM_PERIOD => ".",
        Native.NativeMethods.VK_OEM_2 => "/",
        Native.NativeMethods.VK_OEM_3 => "`",
        Native.NativeMethods.VK_OEM_4 => "[",
        Native.NativeMethods.VK_OEM_5 => "\\",
        Native.NativeMethods.VK_OEM_6 => "]",
        Native.NativeMethods.VK_OEM_7 => "'",
        Native.NativeMethods.VK_SCROLL => "ScrollLock",
        Native.NativeMethods.VK_PAUSE => "Pause",
        Native.NativeMethods.VK_INSERT => "Insert",
        Native.NativeMethods.VK_DELETE => "Delete",
        Native.NativeMethods.VK_HOME => "Home",
        Native.NativeMethods.VK_END => "End",
        Native.NativeMethods.VK_PRIOR => "PageUp",
        Native.NativeMethods.VK_NEXT => "PageDown",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        _ => $"VK_0x{vk:X2}"
    };

    public string ToDisplayString()
    {
        var parts = new List<string>(5);
        if (Ctrl && VirtualKey is not (Native.NativeMethods.VK_LCONTROL or Native.NativeMethods.VK_RCONTROL or Native.NativeMethods.VK_CONTROL))
            parts.Add("Ctrl");
        if (Alt && VirtualKey is not (Native.NativeMethods.VK_LMENU or Native.NativeMethods.VK_RMENU or Native.NativeMethods.VK_MENU))
            parts.Add("Alt");
        if (Shift && VirtualKey is not (Native.NativeMethods.VK_LSHIFT or Native.NativeMethods.VK_RSHIFT or Native.NativeMethods.VK_SHIFT))
            parts.Add("Shift");
        if (Win && VirtualKey is not (Native.NativeMethods.VK_LWIN or Native.NativeMethods.VK_RWIN))
            parts.Add("Win");
        parts.Add(GetVirtualKeyName(VirtualKey));
        return string.Join(" + ", parts);
    }

    /// <summary>
    /// Validates whether this binding would interfere with normal typing or critical OS shortcuts.
    /// </summary>
    public bool TryGetConflictWarning(out string warning)
    {
        warning = string.Empty;
        if (VirtualKey <= 0)
        {
            warning = "未绑定有效按键。";
            return true;
        }

        if (IsSingleKey)
        {
            if (VirtualKey is (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A)
                or Native.NativeMethods.VK_SPACE or Native.NativeMethods.VK_RETURN
                or Native.NativeMethods.VK_BACK or Native.NativeMethods.VK_TAB
                or Native.NativeMethods.VK_ESCAPE)
            {
                warning = $"单键 \"{GetVirtualKeyName(VirtualKey)}\" 会影响正常打字，建议搭配修饰键或使用 CapsLock / Right Shift。";
                return true;
            }
        }
        else
        {
            if (Alt && !Ctrl && !Shift && !Win && VirtualKey == 0x73) // Alt+F4
            {
                warning = "Alt + F4 是系统关闭窗口快捷键，不建议占用。";
                return true;
            }
            if (Ctrl && !Alt && !Shift && !Win && VirtualKey is 0x43 or 0x56 or 0x58 or 0x5A or 0x41) // C/V/X/Z/A
            {
                warning = $"{ToDisplayString()} 是常用编辑快捷键，建议更换其他组合。";
                return true;
            }
        }

        return false;
    }

    public bool Equals(HotkeyBinding? other)
    {
        if (other is null) return false;
        return VirtualKey == other.VirtualKey
               && Ctrl == other.Ctrl
               && Alt == other.Alt
               && Shift == other.Shift
               && Win == other.Win;
    }

    public override bool Equals(object? obj) => Equals(obj as HotkeyBinding);

    public override int GetHashCode() => HashCode.Combine(VirtualKey, Ctrl, Alt, Shift, Win);

    public override string ToString() => ToDisplayString();
}
