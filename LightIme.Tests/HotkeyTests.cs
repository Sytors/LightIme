using System.IO;
using LightIme.HotkeyManager;
using LightIme.Models;
using LightIme.Native;
using Xunit;

namespace LightIme.Tests;

public sealed class HotkeyTests
{
    [Fact]
    public void SingleRightShiftTap_TriggersToggle_WhileRightShiftPlusLetterDoesNot()
    {
        var binding = new HotkeyBinding { VirtualKey = NativeMethods.VK_RSHIFT };
        using var hook = new GlobalKeyboardHook(binding);

        int triggers = 0;
        hook.ToggleHotkeyTriggered += () => triggers++;

        // Pure Right Shift tap
        Assert.False(hook.ProcessToggleHotkey(NativeMethods.VK_RSHIFT, true, false, false, false, true, false));
        Assert.False(hook.ProcessToggleHotkey(NativeMethods.VK_RSHIFT, false, true, false, false, false, false));
        Assert.Equal(1, triggers);

        // Right Shift + 'A' (typing uppercase A) must NOT trigger toggle
        hook.ProcessToggleHotkey(NativeMethods.VK_RSHIFT, true, false, false, false, true, false);
        hook.ProcessToggleHotkey(0x41, true, false, false, false, true, false);
        hook.ProcessToggleHotkey(0x41, false, true, false, false, true, false);
        hook.ProcessToggleHotkey(NativeMethods.VK_RSHIFT, false, true, false, false, false, false);
        Assert.Equal(1, triggers);
    }

    [Fact]
    public void CapsLock_ShortPressToggles_ShiftPlusCapsLockPassesThrough()
    {
        var binding = new HotkeyBinding { VirtualKey = NativeMethods.VK_CAPITAL };
        using var hook = new GlobalKeyboardHook(binding, capsLockHoldThresholdMs: 400);

        int triggers = 0;
        hook.ToggleHotkeyTriggered += () => triggers++;

        // Shift + CapsLock passes through directly to preserve native CapsLock
        Assert.False(hook.ProcessToggleHotkey(NativeMethods.VK_CAPITAL, true, false, false, false, true, false));
        Assert.Equal(0, triggers);

        // Short plain CapsLock press+release triggers toggle and swallows OS key
        Assert.True(hook.ProcessToggleHotkey(NativeMethods.VK_CAPITAL, true, false, false, false, false, false));
        Assert.True(hook.ProcessToggleHotkey(NativeMethods.VK_CAPITAL, false, true, false, false, false, false));
        Assert.Equal(1, triggers);
    }

    [Fact]
    public void ComboCtrlSemicolon_TriggersAndSwallows()
    {
        var binding = new HotkeyBinding { VirtualKey = NativeMethods.VK_OEM_1, Ctrl = true };
        using var hook = new GlobalKeyboardHook(binding);

        int triggers = 0;
        hook.ToggleHotkeyTriggered += () => triggers++;

        // Plain ';' must NOT trigger
        Assert.False(hook.ProcessToggleHotkey(NativeMethods.VK_OEM_1, true, false, false, false, false, false));
        Assert.Equal(0, triggers);

        // Ctrl + ';' triggers and swallows both down & up
        Assert.True(hook.ProcessToggleHotkey(NativeMethods.VK_OEM_1, true, false, true, false, false, false));
        Assert.True(hook.ProcessToggleHotkey(NativeMethods.VK_OEM_1, false, true, true, false, false, false));
        Assert.Equal(1, triggers);
    }

    [Fact]
    public void ConfigStore_PersistsAndReloadsConfigJson()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "LightImeCfg_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ConfigStore(tempDir);
            var cfg = new AppConfig
            {
                ToggleHotkey = new HotkeyBinding { VirtualKey = NativeMethods.VK_SPACE, Alt = true },
                EnableCloudLexicon = false,
                CloudProvider = CloudProviderType.Google,
                CloudDebounceMs = 75,
                CloudTimeoutMs = 280
            };

            store.Save(cfg);
            var reloaded = store.Load();

            Assert.Equal(cfg.ToggleHotkey, reloaded.ToggleHotkey);
            Assert.False(reloaded.EnableCloudLexicon);
            Assert.Equal(CloudProviderType.Google, reloaded.CloudProvider);
            Assert.Equal(75, reloaded.CloudDebounceMs);
            Assert.Equal(280, reloaded.CloudTimeoutMs);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
