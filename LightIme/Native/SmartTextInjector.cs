using System.Windows;

namespace LightIme.Native;

/// <summary>
/// Smart text injector:
/// - Short single-line words (<= 12 chars, no newline): uses SendInput(KEYEVENTF_UNICODE) directly (zero clipboard touch).
/// - Long or multi-line quick phrases: atomically backs up clipboard text -> sets text -> Ctrl+V instant paste -> restores clipboard.
/// Also provides quick selected-text capture via Ctrl+C with clipboard restoration.
/// </summary>
public static class SmartTextInjector
{
    public static void SendTextSmart(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        bool isLongOrMultiline = text.Length > 12 || text.Contains('\n') || text.Contains('\r');
        if (!isLongOrMultiline)
        {
            NativeMethods.SendUnicodeText(text);
            return;
        }

        // Long / multi-line phrase: seamless clipboard paste + restore on STA thread
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            string? backupText = null;
            bool hadText = false;
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    backupText = System.Windows.Clipboard.GetText();
                    hadText = true;
                }

                System.Windows.Clipboard.SetText(text);
                Thread.Sleep(15);
                NativeMethods.SendKeyCombo(NativeMethods.VK_CONTROL, 0x56); // Ctrl + V
                Thread.Sleep(130);

                if (hadText && backupText is not null)
                {
                    System.Windows.Clipboard.SetText(backupText);
                }
            }
            catch
            {
                // Fallback to direct Unicode typing if clipboard is temporarily locked
                NativeMethods.SendUnicodeText(text.Replace("\r\n", "\n"));
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        done.Wait(500);
    }

    public static string? ReadClipboardTextSafe()
    {
        string? result = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    result = System.Windows.Clipboard.GetText();
                }
            }
            catch
            {
                result = null;
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        done.Wait(200);
        return result;
    }

    /// <summary>
    /// Copies the currently selected text in the foreground window via Ctrl+C and returns it,
    /// restoring the user's previous clipboard content afterwards.
    /// </summary>
    public static Task<string?> CaptureSelectedTextAsync()
    {
        var tcs = new TaskCompletionSource<string?>();
        var thread = new Thread(() =>
        {
            string? backupText = null;
            bool hadText = false;
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    backupText = System.Windows.Clipboard.GetText();
                    hadText = true;
                }

                // Release Shift/Ctrl temporarily if user just pressed Ctrl+Shift+D
                if (NativeMethods.IsKeyDown(NativeMethods.VK_LSHIFT)) NativeMethods.SendVirtualKeyUp(NativeMethods.VK_LSHIFT);
                if (NativeMethods.IsKeyDown(NativeMethods.VK_RSHIFT)) NativeMethods.SendVirtualKeyUp(NativeMethods.VK_RSHIFT);

                string sentinel = "__LIGHTIME_CAPTURE_" + Guid.NewGuid().ToString("N");
                System.Windows.Clipboard.SetText(sentinel);
                Thread.Sleep(25);

                NativeMethods.SendKeyCombo(NativeMethods.VK_CONTROL, 0x43); // Ctrl + C
                Thread.Sleep(110);

                string? captured = System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null;
                if (string.Equals(captured, sentinel, StringComparison.Ordinal))
                {
                    captured = null;
                }

                if (hadText && backupText is not null)
                {
                    System.Windows.Clipboard.SetText(backupText);
                }

                tcs.TrySetResult(captured?.Trim());
            }
            catch
            {
                tcs.TrySetResult(null);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return tcs.Task;
    }
}
