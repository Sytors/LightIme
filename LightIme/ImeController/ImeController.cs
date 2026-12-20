using LightIme.HotkeyManager;
using LightIme.Models;
using LightIme.Native;
using LightIme.WordEngine;

namespace LightIme.ImeController;

public sealed record CompanionStateSnapshot(
    bool IsVisible,
    string ObservedPinyin,
    IReadOnlyList<CandidateItem> Candidates,
    bool HasCloudResults,
    string CommitKeyLabel,
    bool IsEnglishSnippetMode);

public readonly record struct CompanionCommitRequest(
    string Text,
    bool ReleaseAltFirst,
    int BackspaceCount,
    bool DismissNativePreeditWithEsc);

/// <summary>
/// Zero-intrusion Companion IME Controller v2:
/// - Passes ALL normal typing untouched to the user's existing Windows IME.
/// - Per-window Chinese/English state tracking + automatic English mode for terminals/IDEs.
/// - Customizable commit key (Tab / RightCtrl / F2 / ;) + Alt+1..5 + mouse click.
/// - English-mode prefix snippets (e.g. ";hf" + Tab) with Backspace replacement & dynamic variable expansion.
/// - Optional Ctrl+Shift+D quick-capture hotkey to save selected text as a Quick Phrase.
/// </summary>
public sealed class ImeController : IDisposable
{
    private const int MaxObservedLength = 32;

    private readonly IWordEngine _wordEngine;
    private readonly Action<CompanionCommitRequest> _companionCommitter;
    private readonly Action<bool, NativeSwitchMethod> _nativeSwitcher;
    private readonly object _stateLock = new();
    private readonly HashSet<int> _swallowedKeys = new();
    private readonly Dictionary<IntPtr, bool> _windowStates = new();

    private AppConfig _config;
    private HashSet<string> _autoEnglishApps;
    private bool _isChineseMode;
    private bool _isAutoEnglishSuppressed;
    private IntPtr _currentWindowHwnd = IntPtr.Zero;

    private string _observedPinyin = string.Empty;
    private bool _englishSnippetArmed;
    private IReadOnlyList<CandidateItem> _candidates = Array.Empty<CandidateItem>();
    private bool _hasCloudResults;
    private IntPtr _observedForegroundHwnd = IntPtr.Zero;
    private bool _disposed;

    public bool IsChineseMode
    {
        get { lock (_stateLock) return _isChineseMode; }
    }

    public event Action<bool, bool>? ModeChanged;
    public event Action<CompanionStateSnapshot>? CompanionStateChanged;
    public event Action? QuickCaptureRequested;

    public ImeController(
        IWordEngine wordEngine,
        AppConfig config,
        Action<CompanionCommitRequest>? companionCommitter = null,
        Action<bool, NativeSwitchMethod>? nativeSwitcher = null)
    {
        _wordEngine = wordEngine;
        _config = config.Clone();
        _autoEnglishApps = _config.GetAutoEnglishProcessSet();
        _isChineseMode = config.StartInChineseMode;
        _companionCommitter = companionCommitter ?? DefaultCommitAsync;
        _nativeSwitcher = nativeSwitcher ?? SystemImeSync.SwitchNativeImeAsync;

        _wordEngine.CloudResultsUpdated += OnCloudResultsUpdated;
    }

    public void ApplyConfig(AppConfig config)
    {
        lock (_stateLock)
        {
            _config = config.Clone();
            _autoEnglishApps = _config.GetAutoEnglishProcessSet();
            if (!_config.EnableCompanionBar)
            {
                ClearObservationLocked(notify: true);
            }
        }
        _wordEngine.UpdateConfig(config);
    }

    /// <summary>
    /// Called when Windows switches foreground window.
    /// Synchronizes per-window state and automatically switches to English for configured terminal/IDE processes.
    /// </summary>
    public void OnForegroundWindowChanged(IntPtr hwnd, string processName)
    {
        bool? notifyMode = null;
        bool needNativeSwitchToEnglish = false;
        NativeSwitchMethod method;

        lock (_stateLock)
        {
            if (_observedPinyin.Length > 0 || _englishSnippetArmed)
            {
                ClearObservationLocked(notify: true);
            }

            // Save departing window's state
            if (_config.EnablePerWindowState && _currentWindowHwnd != IntPtr.Zero && !_isAutoEnglishSuppressed)
            {
                _windowStates[_currentWindowHwnd] = _isChineseMode;
                if (_windowStates.Count > 128)
                {
                    _windowStates.Clear();
                }
            }

            _currentWindowHwnd = hwnd;
            method = _config.NativeSwitchMethod;

            // Check Auto-English process list (e.g. WindowsTerminal, cmd, powershell)
            bool isAutoEng = _config.EnableAutoEnglishApps
                             && !string.IsNullOrWhiteSpace(processName)
                             && _autoEnglishApps.Contains(processName);

            if (isAutoEng)
            {
                _isAutoEnglishSuppressed = true;
                if (_isChineseMode)
                {
                    _isChineseMode = false;
                    notifyMode = false;
                    needNativeSwitchToEnglish = true;
                }
            }
            else
            {
                _isAutoEnglishSuppressed = false;
                if (_config.EnablePerWindowState)
                {
                    bool targetMode;
                    if (_windowStates.TryGetValue(hwnd, out bool remembered))
                    {
                        targetMode = remembered;
                    }
                    else if (SystemImeSync.TryQueryNativeChineseMode(out bool nativeActual))
                    {
                        targetMode = nativeActual;
                        _windowStates[hwnd] = targetMode;
                    }
                    else
                    {
                        targetMode = _isChineseMode;
                    }

                    if (targetMode != _isChineseMode)
                    {
                        _isChineseMode = targetMode;
                        notifyMode = targetMode;
                    }
                }
            }
        }

        if (needNativeSwitchToEnglish)
        {
            _nativeSwitcher(false, method);
        }

        if (notifyMode.HasValue)
        {
            // Quiet UI sync (tray badge updates; no intrusive toast spam on Alt-Tab)
            ModeChanged?.Invoke(notifyMode.Value, false);
        }
    }

    public void ToggleMode()
    {
        bool newMode;
        NativeSwitchMethod switchMethod;

        lock (_stateLock)
        {
            if (_observedPinyin.Length > 0 || _englishSnippetArmed)
            {
                ClearObservationLocked(notify: true);
            }

            _isChineseMode = !_isChineseMode;
            _isAutoEnglishSuppressed = false;
            newMode = _isChineseMode;
            switchMethod = _config.NativeSwitchMethod;

            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (_config.EnablePerWindowState && fg != IntPtr.Zero)
            {
                _windowStates[fg] = newMode;
                _currentWindowHwnd = fg;
            }
        }

        _nativeSwitcher(newMode, switchMethod);
        ModeChanged?.Invoke(newMode, true);
    }

    public bool HandleKey(KeyHookEventArgs args)
    {
        int vk = args.VirtualKey;
        bool triggerQuickCapture = false;

        lock (_stateLock)
        {
            if (!args.IsKeyDown)
            {
                return _swallowedKeys.Remove(vk);
            }

            // Optional Quick Capture shortcut: Ctrl + Shift + D (saves selected text as Quick Phrase)
            if (_config.EnableQuickCaptureHotkey && args.Ctrl && args.Shift && !args.Alt && !args.Win && vk == 0x44)
            {
                _swallowedKeys.Add(vk);
                triggerQuickCapture = true;
                goto DoneLock;
            }

            if (!_config.EnableCompanionBar)
            {
                return false;
            }

            if (_observedPinyin.Length > 0 || _englishSnippetArmed)
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (_observedForegroundHwnd != IntPtr.Zero && fg != IntPtr.Zero && fg != _observedForegroundHwnd)
                {
                    ClearObservationLocked(notify: true);
                }
            }

            // --- Active companion triggers (ONLY when candidates are currently visible) ---
            if (_observedPinyin.Length > 0 && _candidates.Count > 0)
            {
                if (IsConfiguredCommitKey(vk, args))
                {
                    _swallowedKeys.Add(vk);
                    CommitSlotLocked(0, releaseAltFirst: false);
                    return true;
                }

                if (args.Alt && !args.Ctrl && !args.Shift && !args.Win && vk is >= 0x31 and <= 0x35)
                {
                    int slot = vk - 0x31;
                    if (slot < _candidates.Count)
                    {
                        _swallowedKeys.Add(vk);
                        NativeMethods.SendVirtualKeyTap(NativeMethods.VK_MASK_ALT);
                        CommitSlotLocked(slot, releaseAltFirst: true);
                        return true;
                    }
                }
            }

            // Any Ctrl / Alt / Win shortcut resets passive observation and passes straight through
            if (args.Ctrl || args.Alt || args.Win)
            {
                if (_observedPinyin.Length > 0 || _englishSnippetArmed)
                {
                    ClearObservationLocked(notify: true);
                }
                return false;
            }

            if (args.CapsLockToggled)
            {
                if (_observedPinyin.Length > 0 || _englishSnippetArmed)
                {
                    ClearObservationLocked(notify: true);
                }
                return false;
            }

            bool isLetter = vk is >= 0x41 and <= 0x5A;

            // --- Mode A: English-mode Prefix Snippets (e.g. typing ";hf" in English / IDE) ---
            if (!_isChineseMode)
            {
                if (!_config.EnableEnglishPrefixSnippets)
                {
                    return false;
                }

                if (!_englishSnippetArmed)
                {
                    if (IsEnglishPrefixKey(vk, args.Shift))
                    {
                        _observedForegroundHwnd = NativeMethods.GetForegroundWindow();
                        _englishSnippetArmed = true;
                        _observedPinyin = string.Empty;
                        _candidates = Array.Empty<CandidateItem>();
                    }
                    return false;
                }

                // Already armed after ';'
                if (isLetter && !args.Shift)
                {
                    if (_observedPinyin.Length < MaxObservedLength)
                    {
                        _observedPinyin += (char)(vk + 32);
                        _candidates = _wordEngine.QueryQuickPhrasesOnly(_observedPinyin);
                        _hasCloudResults = false;
                        NotifyCompanionLocked();
                    }
                    return false;
                }

                if (vk == NativeMethods.VK_BACK)
                {
                    if (_observedPinyin.Length == 0)
                    {
                        ClearObservationLocked(notify: true);
                    }
                    else
                    {
                        _observedPinyin = _observedPinyin[..^1];
                        _candidates = _observedPinyin.Length > 0
                            ? _wordEngine.QueryQuickPhrasesOnly(_observedPinyin)
                            : Array.Empty<CandidateItem>();
                        NotifyCompanionLocked();
                    }
                    return false;
                }

                if (HotkeyBinding.IsModifierVirtualKey(vk)) return false;

                ClearObservationLocked(notify: true);
                return false;
            }

            // --- Mode B: Chinese-mode Passive Observation (NEVER swallows normal typing!) ---
            if (isLetter && !args.Shift)
            {
                if (_observedPinyin.Length == 0)
                {
                    _observedForegroundHwnd = NativeMethods.GetForegroundWindow();
                }

                if (_observedPinyin.Length < MaxObservedLength)
                {
                    _observedPinyin += (char)(vk + 32);
                    _hasCloudResults = false;
                    QueryChineseAndNotifyLocked();
                }
                return false;
            }

            if (vk == NativeMethods.VK_BACK)
            {
                if (_observedPinyin.Length <= 1)
                {
                    if (_observedPinyin.Length == 1)
                    {
                        ClearObservationLocked(notify: true);
                    }
                }
                else
                {
                    _observedPinyin = _observedPinyin[..^1];
                    _hasCloudResults = false;
                    QueryChineseAndNotifyLocked();
                }
                return false;
            }

            if (HotkeyBinding.IsModifierVirtualKey(vk)) return false;

            if (_observedPinyin.Length > 0)
            {
                ClearObservationLocked(notify: true);
            }

            return false;
        }

    DoneLock:
        if (triggerQuickCapture)
        {
            QuickCaptureRequested?.Invoke();
            return true;
        }
        return false;
    }

    public void CommitCandidateBySlot(int slot)
    {
        lock (_stateLock)
        {
            if (_observedPinyin.Length == 0 || slot < 0 || slot >= _candidates.Count) return;
            CommitSlotLocked(slot, releaseAltFirst: false);
        }
    }

    public void DismissCompanionBar()
    {
        lock (_stateLock)
        {
            if (_observedPinyin.Length > 0 || _englishSnippetArmed)
            {
                ClearObservationLocked(notify: true);
            }
        }
    }

    private bool IsConfiguredCommitKey(int vk, KeyHookEventArgs args)
    {
        return _config.CompanionCommitKey switch
        {
            CompanionCommitKey.Tab => vk == NativeMethods.VK_TAB && !args.Ctrl && !args.Alt && !args.Shift && !args.Win,
            CompanionCommitKey.RightCtrl => vk == NativeMethods.VK_RCONTROL && !args.Alt && !args.Shift && !args.Win,
            CompanionCommitKey.F2 => vk == 0x71 && !args.Ctrl && !args.Alt && !args.Shift && !args.Win,
            CompanionCommitKey.Semicolon => vk == NativeMethods.VK_OEM_1 && !args.Ctrl && !args.Alt && !args.Shift && !args.Win,
            _ => vk == NativeMethods.VK_TAB && !args.Ctrl && !args.Alt && !args.Shift && !args.Win
        };
    }

    private string GetCommitKeyLabelLocked() => _config.CompanionCommitKey switch
    {
        CompanionCommitKey.Tab => "Tab",
        CompanionCommitKey.RightCtrl => "RCtrl",
        CompanionCommitKey.F2 => "F2",
        CompanionCommitKey.Semicolon => ";",
        _ => "Tab"
    };

    private bool IsEnglishPrefixKey(int vk, bool shift)
    {
        char prefix = _config.EnglishSnippetPrefix.Length > 0 ? _config.EnglishSnippetPrefix[0] : ';';
        return prefix switch
        {
            ';' => vk == NativeMethods.VK_OEM_1 && !shift,
            '/' => vk == NativeMethods.VK_OEM_2 && !shift,
            '`' => vk == NativeMethods.VK_OEM_3 && !shift,
            '\\' => vk == NativeMethods.VK_OEM_5 && !shift,
            _ => vk == NativeMethods.VK_OEM_1 && !shift
        };
    }

    private void OnCloudResultsUpdated(WordQueryResult result)
    {
        lock (_stateLock)
        {
            if (_disposed || _observedPinyin.Length == 0 || _englishSnippetArmed) return;
            if (!string.Equals(_observedPinyin, result.Pinyin, StringComparison.Ordinal)) return;

            _candidates = result.Candidates;
            _hasCloudResults = result.IsFromCloud;
            NotifyCompanionLocked();
        }
    }

    private void QueryChineseAndNotifyLocked()
    {
        _candidates = _wordEngine.QueryInstantAndScheduleCloud(_observedPinyin);
        NotifyCompanionLocked();
    }

    private void CommitSlotLocked(int slot, bool releaseAltFirst)
    {
        if (slot < 0 || slot >= _candidates.Count) return;
        CandidateItem chosen = _candidates[slot];
        string pinyin = _observedPinyin;
        bool isEngSnippet = _englishSnippetArmed;

        if (chosen.Source != CandidateSource.QuickPhrase)
        {
            _wordEngine.RecordSelection(pinyin, chosen.Text);
        }

        // Expand dynamic variables like {date}, {time}, {datetime}, {clipboard}
        string expandedText = PhraseExpander.Expand(chosen.Text);

        var request = new CompanionCommitRequest(
            Text: expandedText,
            ReleaseAltFirst: releaseAltFirst,
            BackspaceCount: isEngSnippet ? (1 + pinyin.Length) : 0,
            DismissNativePreeditWithEsc: !isEngSnippet);

        ClearObservationLocked(notify: true);
        _companionCommitter(request);
    }

    private void ClearObservationLocked(bool notify)
    {
        _observedPinyin = string.Empty;
        _englishSnippetArmed = false;
        _candidates = Array.Empty<CandidateItem>();
        _hasCloudResults = false;
        _observedForegroundHwnd = IntPtr.Zero;
        _wordEngine.CancelPendingCloudQuery();

        if (notify)
        {
            NotifyCompanionLocked();
        }
    }

    private void NotifyCompanionLocked()
    {
        bool shouldShow = _observedPinyin.Length > 0 && _candidates.Count > 0;
        var snapshot = new CompanionStateSnapshot(
            IsVisible: shouldShow,
            ObservedPinyin: _englishSnippetArmed ? $"{_config.EnglishSnippetPrefix}{_observedPinyin}" : _observedPinyin,
            Candidates: shouldShow ? _candidates : Array.Empty<CandidateItem>(),
            HasCloudResults: _hasCloudResults,
            CommitKeyLabel: GetCommitKeyLabelLocked(),
            IsEnglishSnippetMode: _englishSnippetArmed);

        CompanionStateChanged?.Invoke(snapshot);
    }

    private static void DefaultCommitAsync(CompanionCommitRequest req)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                if (req.ReleaseAltFirst)
                {
                    if (NativeMethods.IsKeyDown(NativeMethods.VK_LMENU))
                        NativeMethods.SendVirtualKeyUp(NativeMethods.VK_LMENU);
                    if (NativeMethods.IsKeyDown(NativeMethods.VK_RMENU))
                        NativeMethods.SendVirtualKeyUp(NativeMethods.VK_RMENU);
                }

                if (req.DismissNativePreeditWithEsc)
                {
                    NativeMethods.SendVirtualKeyTap(NativeMethods.VK_ESCAPE);
                    await Task.Delay(18).ConfigureAwait(false);
                }
                else if (req.BackspaceCount > 0)
                {
                    for (int i = 0; i < req.BackspaceCount; i++)
                    {
                        NativeMethods.SendVirtualKeyTap(NativeMethods.VK_BACK);
                    }
                    await Task.Delay(15).ConfigureAwait(false);
                }

                SmartTextInjector.SendTextSmart(req.Text);
            }
            catch
            {
                // Never crash background commit helper
            }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wordEngine.CloudResultsUpdated -= OnCloudResultsUpdated;
    }
}
