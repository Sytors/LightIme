using LightIme.Models;
using Microsoft.Win32;

namespace LightIme.OverlayUI;

public static class ThemeHelper
{
    public static bool ShouldUseDarkTheme(AppThemeMode mode) => mode switch
    {
        AppThemeMode.Dark => true,
        AppThemeMode.Light => false,
        _ => IsSystemDarkMode()
    };

    public static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int val)
            {
                return val == 0;
            }
        }
        catch
        {
            // Default to light theme if registry unavailable
        }
        return false;
    }
}
