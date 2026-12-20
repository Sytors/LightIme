using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows;
using LightIme.HotkeyManager;
using LightIme.Models;
using LightIme.Native;
using LightIme.OverlayUI;
using LightIme.WordEngine;
using WinForms = System.Windows.Forms;

namespace LightIme;

/// <summary>
/// Application lifecycle coordinator: single-instance mutex, system tray icon,
/// foreground app monitor, mouse-dismiss hook, and non-blocking event wiring across all modules.
/// </summary>
public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private ConfigStore? _configStore;
    private AppConfig _config = new();

    private WordEngine.WordEngine? _wordEngine;
    private ImeController.ImeController? _imeController;
    private GlobalKeyboardHook? _keyboardHook;
    private GlobalMouseDismissHook? _mouseDismissHook;
    private ForegroundAppMonitor? _foregroundMonitor;

    private CandidateWindow? _candidateWindow;
    private StatusToastWindow? _statusToastWindow;
    private SettingsWindow.SettingsWindow? _settingsWindow;

    private WinForms.NotifyIcon? _trayIcon;
    private WinForms.ToolStripMenuItem? _trayModeItem;
    private WinForms.ToolStripMenuItem? _trayCompanionItem;
    private WinForms.ToolStripMenuItem? _trayCloudItem;
    private WinForms.ToolStripMenuItem? _trayStartupItem;

    private Icon? _iconChinese;
    private Icon? _iconEnglish;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Local\LightIme_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "LightIme 已在系统托盘运行，请在右下角托盘图标中打开设置。",
                "LightIme",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // 1. Load config.json & sync startup registry state
        _configStore = new ConfigStore();
        _config = _configStore.Load();
        _config.StartWithWindows = StartupManager.IsEnabled();

        // 2. Initialize WordEngine
        string dbPath = Path.Combine(_configStore.DataDirectory, "userdata.db");
        var userStore = new UserLexiconStore(dbPath);
        var cloudClient = new CloudLexiconClient();
        _ = cloudClient.WarmUpAsync(_config);
        _wordEngine = new WordEngine.WordEngine(userStore, cloudClient, _config);

        // 3. Initialize Companion ImeController
        _imeController = new ImeController.ImeController(_wordEngine, _config);

        // 4. Initialize OverlayUI
        _candidateWindow = new CandidateWindow();
        _candidateWindow.SetThemeMode(_config.ThemeMode);
        _candidateWindow.CandidateClicked += slot => _imeController.CommitCandidateBySlot(slot);
        _candidateWindow.IdleDismissRequested += () => _imeController.DismissCompanionBar();

        _statusToastWindow = new StatusToastWindow();

        // 5. Lightweight click-outside-to-dismiss mouse hook
        _mouseDismissHook = new GlobalMouseDismissHook
        {
            IsPointInsideOverlay = (x, y) => _candidateWindow.ContainsPhysicalPoint(x, y)
        };
        _mouseDismissHook.OutsideClicked += () => _imeController.DismissCompanionBar();
        _candidateWindow.VisibilityStateChanged += visible => _mouseDismissHook.IsOverlayVisible = visible;
        _mouseDismissHook.Install();

        // 6. Foreground window monitor (per-window state + Auto-English apps)
        _foregroundMonitor = new ForegroundAppMonitor();
        _foregroundMonitor.ForegroundWindowChanged += (hwnd, procName) =>
        {
            _imeController.OnForegroundWindowChanged(hwnd, procName);
        };
        _foregroundMonitor.Start();

        // Wire ImeController events cleanly onto WPF Dispatcher
        _imeController.CompanionStateChanged += snapshot =>
        {
            Dispatcher.BeginInvoke(() => _candidateWindow.UpdateState(snapshot));
        };

        _imeController.ModeChanged += (isChinese, showToast) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                UpdateTrayVisuals(isChinese);
                _settingsWindow?.UpdateLiveMode(isChinese);
                if (showToast && _config.ShowStatusToast)
                {
                    _statusToastWindow.ShowModeToast(isChinese);
                }
            });
        };

        _imeController.QuickCaptureRequested += () =>
        {
            _ = HandleQuickCaptureAsync();
        };

        // 7. Install GlobalKeyboardHook
        _keyboardHook = new GlobalKeyboardHook(_config.ToggleHotkey, _config.CapsLockHoldThresholdMs);
        _keyboardHook.KeyInterceptor = _imeController.HandleKey;
        _keyboardHook.ToggleHotkeyTriggered += () => _imeController.ToggleMode();
        _keyboardHook.Install();

        // 8. Initialize System Tray Icon
        InitializeTrayIcon();
        UpdateTrayVisuals(_imeController.IsChineseMode);

        // 9. Show SettingsWindow unless started with --minimized
        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            OpenSettingsWindow();
        }
    }

    private async Task HandleQuickCaptureAsync()
    {
        string? captured = await SmartTextInjector.CaptureSelectedTextAsync().ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            OpenSettingsWindow();
            if (!string.IsNullOrWhiteSpace(captured))
            {
                _settingsWindow?.OpenQuickCaptureWithText(captured);
            }
        });
    }

    private void InitializeTrayIcon()
    {
        _iconChinese = CreateBadgeIcon("中", Color.FromArgb(0x25, 0x63, 0xEB));
        _iconEnglish = CreateBadgeIcon("EN", Color.FromArgb(0x33, 0x41, 0x55));

        var menu = new WinForms.ContextMenuStrip();

        _trayModeItem = new WinForms.ToolStripMenuItem("切换中 / 英文")
        {
            Font = new Font("Microsoft YaHei UI", 9F, System.Drawing.FontStyle.Bold)
        };
        _trayModeItem.Click += (_, _) => _imeController?.ToggleMode();
        menu.Items.Add(_trayModeItem);

        var openSettingsItem = new WinForms.ToolStripMenuItem("打开设置与常用语管理...");
        openSettingsItem.Click += (_, _) => OpenSettingsWindow();
        menu.Items.Add(openSettingsItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        _trayCompanionItem = new WinForms.ToolStripMenuItem("启用伴侣置顶推荐条")
        {
            CheckOnClick = true,
            Checked = _config.EnableCompanionBar
        };
        _trayCompanionItem.Click += (_, _) =>
        {
            _config.EnableCompanionBar = _trayCompanionItem.Checked;
            ApplyAndPersistConfig(_config);
            _settingsWindow?.SyncExternalConfig(_config);
        };
        menu.Items.Add(_trayCompanionItem);

        _trayCloudItem = new WinForms.ToolStripMenuItem("联网云端热词联想")
        {
            CheckOnClick = true,
            Checked = _config.EnableCloudLexicon
        };
        _trayCloudItem.Click += (_, _) =>
        {
            _config.EnableCloudLexicon = _trayCloudItem.Checked;
            ApplyAndPersistConfig(_config);
            _settingsWindow?.SyncExternalConfig(_config);
        };
        menu.Items.Add(_trayCloudItem);

        _trayStartupItem = new WinForms.ToolStripMenuItem("开机自动启动")
        {
            CheckOnClick = true,
            Checked = _config.StartWithWindows
        };
        _trayStartupItem.Click += (_, _) =>
        {
            _config.StartWithWindows = _trayStartupItem.Checked;
            ApplyAndPersistConfig(_config);
            _settingsWindow?.SyncExternalConfig(_config);
        };
        menu.Items.Add(_trayStartupItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var exitItem = new WinForms.ToolStripMenuItem("退出 LightIme");
        exitItem.Click += (_, _) => ExitApplication();
        menu.Items.Add(exitItem);

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _iconChinese,
            Visible = true,
            ContextMenuStrip = menu,
            Text = "LightIme - 输入法优化伴侣"
        };

        _trayIcon.DoubleClick += (_, _) => OpenSettingsWindow();
    }

    private void UpdateTrayVisuals(bool isChinese)
    {
        if (_trayIcon is null) return;
        _trayIcon.Icon = isChinese ? _iconChinese : _iconEnglish;
        string modeStr = isChinese ? "中文" : "英文";
        string hk = _config.ToggleHotkey.ToDisplayString();
        string tooltip = $"LightIme [{modeStr}] ({hk})";
        _trayIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;

        if (_trayModeItem is not null)
        {
            _trayModeItem.Text = $"当前：{modeStr}（点击切换 / {hk}）";
        }
    }

    private void OpenSettingsWindow()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow.SettingsWindow(
                _config,
                _configStore?.ConfigPath ?? "config.json",
                _imeController?.IsChineseMode ?? true,
                _wordEngine?.GetLearnedWordCount() ?? 0,
                _wordEngine?.GetQuickPhrases() ?? Array.Empty<QuickPhrase>());

            _settingsWindow.RecordingStateChanged += isRecording =>
            {
                if (_keyboardHook is not null)
                {
                    _keyboardHook.IsPausedForRecording = isRecording;
                }
            };

            _settingsWindow.ConfigUpdated += newConfig => ApplyAndPersistConfig(newConfig);
            _settingsWindow.ToggleModeRequested += () => _imeController?.ToggleMode();
            _settingsWindow.ClearHistoryRequested += () => _wordEngine?.ClearPersonalHistory();

            _settingsWindow.PhraseAdded += (code, content) =>
            {
                var saved = _wordEngine!.AddOrUpdateQuickPhrase(code, content);
                _settingsWindow.RefreshPhrases(_wordEngine.GetQuickPhrases());
                return saved;
            };

            _settingsWindow.PhraseUpdated += (id, code, content) =>
            {
                var updated = _wordEngine!.UpdateQuickPhrase(id, code, content);
                _settingsWindow.RefreshPhrases(_wordEngine.GetQuickPhrases());
                return updated;
            };

            _settingsWindow.PhraseDeleted += id =>
            {
                _wordEngine?.DeleteQuickPhrase(id);
                _settingsWindow.RefreshPhrases(_wordEngine?.GetQuickPhrases() ?? Array.Empty<QuickPhrase>());
            };

            _settingsWindow.PhrasesImportRequested += path =>
            {
                int count = _wordEngine?.ImportQuickPhrases(path) ?? 0;
                _settingsWindow.RefreshPhrases(_wordEngine?.GetQuickPhrases() ?? Array.Empty<QuickPhrase>());
                return count;
            };

            _settingsWindow.ExportRequested += (path, format) =>
                _wordEngine?.ExportUserLexicon(path, format) ?? 0;
        }
        else
        {
            _settingsWindow.UpdateLiveMode(_imeController?.IsChineseMode ?? true);
            _settingsWindow.UpdateLearnedCount(_wordEngine?.GetLearnedWordCount() ?? 0);
            _settingsWindow.RefreshPhrases(_wordEngine?.GetQuickPhrases() ?? Array.Empty<QuickPhrase>());
        }

        if (!_settingsWindow.IsVisible)
        {
            _settingsWindow.Show();
        }

        if (_settingsWindow.WindowState == WindowState.Minimized)
        {
            _settingsWindow.WindowState = WindowState.Normal;
        }

        _settingsWindow.Activate();
    }

    private void ApplyAndPersistConfig(AppConfig newConfig)
    {
        _config = newConfig.Clone();
        _config.Normalize();

        _configStore?.Save(_config);
        _keyboardHook?.UpdateBinding(_config.ToggleHotkey, _config.CapsLockHoldThresholdMs);
        _imeController?.ApplyConfig(_config);
        _candidateWindow?.SetThemeMode(_config.ThemeMode);
        StartupManager.SetEnabled(_config.StartWithWindows);

        if (_trayCompanionItem is not null) _trayCompanionItem.Checked = _config.EnableCompanionBar;
        if (_trayCloudItem is not null) _trayCloudItem.Checked = _config.EnableCloudLexicon;
        if (_trayStartupItem is not null) _trayStartupItem.Checked = _config.StartWithWindows;
        UpdateTrayVisuals(_imeController?.IsChineseMode ?? true);
    }

    private void ExitApplication()
    {
        _keyboardHook?.Dispose();
        _mouseDismissHook?.Dispose();
        _foregroundMonitor?.Dispose();
        _imeController?.Dispose();
        _wordEngine?.Dispose();

        _candidateWindow?.Close();
        _statusToastWindow?.Close();
        _settingsWindow?.ForceClose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        _iconChinese?.Dispose();
        _iconEnglish?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();

        Shutdown();
    }

    private static Icon CreateBadgeIcon(string label, Color bgColor)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(bgColor);
        using var path = RoundedRect(new Rectangle(1, 1, 30, 30), 7);
        g.FillPath(bgBrush, path);

        float fontSize = label.Length > 1 ? 11.5f : 15f;
        using var font = new Font("Microsoft YaHei UI", fontSize, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };
        g.DrawString(label, font, Brushes.White, new RectangleF(0, 1, 32, 31), sf);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
