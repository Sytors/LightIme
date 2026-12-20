using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LightIme.Models;
using LightIme.Native;
using LightIme.WordEngine;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace LightIme.SettingsWindow;

public partial class SettingsWindow : Window
{
    private static readonly WpfBrush ChineseBadgeBg = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));
    private static readonly WpfBrush EnglishBadgeBg = new SolidColorBrush(WpfColor.FromRgb(0x47, 0x55, 0x69));

    private AppConfig _config;
    private bool _isLoading;
    private bool _allowRealClose;
    private long? _editingPhraseId;

    public event Action<bool>? RecordingStateChanged;
    public event Action<AppConfig>? ConfigUpdated;
    public event Action? ToggleModeRequested;
    public event Action? ClearHistoryRequested;
    public event Func<string, string, QuickPhrase>? PhraseAdded;
    public event Func<long, string, string, QuickPhrase>? PhraseUpdated;
    public event Action<long>? PhraseDeleted;
    public event Func<string, int>? PhrasesImportRequested;
    public event Func<string, ExportLexiconFormat, int>? ExportRequested;

    public SettingsWindow(
        AppConfig initialConfig,
        string configPath,
        bool isChineseMode,
        int learnedCount,
        IReadOnlyList<QuickPhrase> phrases)
    {
        InitializeComponent();
        _config = initialConfig.Clone();
        ConfigPathText.Text = $"配置文件路径：{configPath}";

        HotkeyRecorder.RecordingStateChanged += recording => RecordingStateChanged?.Invoke(recording);
        HotkeyRecorder.BindingChanged += OnHotkeyBindingChanged;

        BindConfigToUi(_config);
        UpdateLiveMode(isChineseMode);
        UpdateLearnedCount(learnedCount);
        RefreshPhrases(phrases);
    }

    public void UpdateLiveMode(bool isChineseMode)
    {
        LiveModeBadge.Background = isChineseMode ? ChineseBadgeBg : EnglishBadgeBg;
        LiveModeText.Text = isChineseMode ? "当前：中（点此切换）" : "当前：EN（点此切换）";
    }

    public void UpdateLearnedCount(int count)
    {
        LearnedCountText.Text = $"本地 SQLite 已学习 {count} 条个人高频词（越用越懂你的习惯）";
    }

    public void RefreshPhrases(IReadOnlyList<QuickPhrase> phrases)
    {
        PhrasesListView.ItemsSource = null;
        PhrasesListView.ItemsSource = phrases;
    }

    public void OpenQuickCaptureWithText(string capturedText)
    {
        CancelEditMode();
        MainTabs.SelectedItem = PhrasesTab;
        NewContentBox.Text = capturedText;
        NewCodeBox.Clear();
        SaveStatusText.Text = "已自动填入划选文字，输入触发码后按 Enter 即可保存";
        NewCodeBox.Focus();
    }

    public void SyncExternalConfig(AppConfig updated)
    {
        _config = updated.Clone();
        BindConfigToUi(_config);
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            HotkeyRecorder.StopRecording();
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void BindConfigToUi(AppConfig cfg)
    {
        _isLoading = true;
        try
        {
            HotkeyRecorder.Binding = cfg.ToggleHotkey;
            ShowConflictWarningIfAny(cfg.ToggleHotkey);

            SwitchMethodCombo.SelectedIndex = cfg.NativeSwitchMethod switch
            {
                NativeSwitchMethod.Imm32WithShiftFallback => 0,
                NativeSwitchMethod.Imm32Only => 1,
                NativeSwitchMethod.ShiftBridge => 2,
                NativeSwitchMethod.CtrlSpaceBridge => 3,
                _ => 0
            };

            CommitKeyCombo.SelectedIndex = cfg.CompanionCommitKey switch
            {
                CompanionCommitKey.Tab => 0,
                CompanionCommitKey.RightCtrl => 1,
                CompanionCommitKey.F2 => 2,
                CompanionCommitKey.Semicolon => 3,
                _ => 0
            };

            ThemeModeCombo.SelectedIndex = cfg.ThemeMode switch
            {
                AppThemeMode.Auto => 0,
                AppThemeMode.Light => 1,
                AppThemeMode.Dark => 2,
                _ => 0
            };

            EnableCompanionCheck.IsChecked = cfg.EnableCompanionBar;
            EnableEngPrefixCheck.IsChecked = cfg.EnableEnglishPrefixSnippets;
            EnableQuickCaptureCheck.IsChecked = cfg.EnableQuickCaptureHotkey;
            ShowToastCheck.IsChecked = cfg.ShowStatusToast;
            StartWithWindowsCheck.IsChecked = cfg.StartWithWindows;

            EnablePerWindowCheck.IsChecked = cfg.EnablePerWindowState;
            EnableAutoEnglishCheck.IsChecked = cfg.EnableAutoEnglishApps;
            AutoEnglishBox.Text = cfg.AutoEnglishProcesses;

            EnableCloudCheck.IsChecked = cfg.EnableCloudLexicon;
            CloudProviderCombo.SelectedIndex = cfg.CloudProvider switch
            {
                CloudProviderType.Google => 0,
                CloudProviderType.Baidu => 1,
                CloudProviderType.Custom => 2,
                _ => 0
            };
            CustomApiUrlBox.Text = cfg.CustomCloudApiUrl;
            CustomApiRow.Visibility = cfg.CloudProvider == CloudProviderType.Custom
                ? Visibility.Visible
                : Visibility.Collapsed;

            DebounceBox.Text = cfg.CloudDebounceMs.ToString();
            TimeoutBox.Text = cfg.CloudTimeoutMs.ToString();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void OnHotkeyBindingChanged(HotkeyBinding binding)
    {
        _config.ToggleHotkey = binding.Clone();
        ShowConflictWarningIfAny(binding);
        EmitConfigChanged($"已绑定快捷键：{binding.ToDisplayString()}");
    }

    private void ShowConflictWarningIfAny(HotkeyBinding binding)
    {
        if (binding.TryGetConflictWarning(out string warning))
        {
            ConflictWarningText.Text = $"⚠ {warning}";
            ConflictWarningText.Visibility = Visibility.Visible;
        }
        else
        {
            ConflictWarningText.Visibility = Visibility.Collapsed;
        }
    }

    private void PresetHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string tag) return;

        HotkeyBinding binding = tag switch
        {
            "CapsLock" => new HotkeyBinding { VirtualKey = NativeMethods.VK_CAPITAL },
            "RShift" => new HotkeyBinding { VirtualKey = NativeMethods.VK_RSHIFT },
            "RCtrl" => new HotkeyBinding { VirtualKey = NativeMethods.VK_RCONTROL },
            "AltSpace" => new HotkeyBinding { VirtualKey = NativeMethods.VK_SPACE, Alt = true },
            "CtrlSemicolon" => new HotkeyBinding { VirtualKey = NativeMethods.VK_OEM_1, Ctrl = true },
            _ => HotkeyBinding.Default()
        };

        HotkeyRecorder.Binding = binding;
        OnHotkeyBindingChanged(binding);
    }

    private void SwitchMethodCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        _config.NativeSwitchMethod = SwitchMethodCombo.SelectedIndex switch
        {
            0 => NativeSwitchMethod.Imm32WithShiftFallback,
            1 => NativeSwitchMethod.Imm32Only,
            2 => NativeSwitchMethod.ShiftBridge,
            3 => NativeSwitchMethod.CtrlSpaceBridge,
            _ => NativeSwitchMethod.Imm32WithShiftFallback
        };
        EmitConfigChanged("已更新输入法底层切换方式");
    }

    private void CommitKeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        _config.CompanionCommitKey = CommitKeyCombo.SelectedIndex switch
        {
            0 => CompanionCommitKey.Tab,
            1 => CompanionCommitKey.RightCtrl,
            2 => CompanionCommitKey.F2,
            3 => CompanionCommitKey.Semicolon,
            _ => CompanionCommitKey.Tab
        };
        EmitConfigChanged("已更新伴侣条上屏触发键");
    }

    private void ThemeModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        _config.ThemeMode = ThemeModeCombo.SelectedIndex switch
        {
            0 => AppThemeMode.Auto,
            1 => AppThemeMode.Light,
            2 => AppThemeMode.Dark,
            _ => AppThemeMode.Auto
        };
        EmitConfigChanged("已更新悬浮条主题");
    }

    private void SettingControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;

        _config.EnableCompanionBar = EnableCompanionCheck.IsChecked == true;
        _config.EnableEnglishPrefixSnippets = EnableEngPrefixCheck.IsChecked == true;
        _config.EnableQuickCaptureHotkey = EnableQuickCaptureCheck.IsChecked == true;
        _config.ShowStatusToast = ShowToastCheck.IsChecked == true;
        _config.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        _config.EnablePerWindowState = EnablePerWindowCheck.IsChecked == true;
        _config.EnableAutoEnglishApps = EnableAutoEnglishCheck.IsChecked == true;
        _config.EnableCloudLexicon = EnableCloudCheck.IsChecked == true;

        EmitConfigChanged("配置已保存并立即生效");
    }

    private void AutoEnglishBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        string trimmed = AutoEnglishBox.Text.Trim();
        if (!string.Equals(_config.AutoEnglishProcesses, trimmed, StringComparison.Ordinal))
        {
            _config.AutoEnglishProcesses = trimmed;
            EmitConfigChanged("已更新自动英文应用列表");
        }
    }

    private void CloudProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;

        _config.CloudProvider = CloudProviderCombo.SelectedIndex switch
        {
            0 => CloudProviderType.Google,
            1 => CloudProviderType.Baidu,
            2 => CloudProviderType.Custom,
            _ => CloudProviderType.Google
        };

        CustomApiRow.Visibility = _config.CloudProvider == CloudProviderType.Custom
            ? Visibility.Visible
            : Visibility.Collapsed;

        EmitConfigChanged("已切换云端词库源");
    }

    private void CustomApiUrlBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        string trimmed = CustomApiUrlBox.Text.Trim();
        if (!string.Equals(_config.CustomCloudApiUrl, trimmed, StringComparison.Ordinal))
        {
            _config.CustomCloudApiUrl = trimmed;
            EmitConfigChanged("已保存自定义 API 地址");
        }
    }

    private void NumericBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        bool changed = false;

        if (int.TryParse(DebounceBox.Text.Trim(), out int debounce))
        {
            debounce = Math.Clamp(debounce, 20, 250);
            if (_config.CloudDebounceMs != debounce)
            {
                _config.CloudDebounceMs = debounce;
                changed = true;
            }
        }
        DebounceBox.Text = _config.CloudDebounceMs.ToString();

        if (int.TryParse(TimeoutBox.Text.Trim(), out int timeout))
        {
            timeout = Math.Clamp(timeout, 100, 1500);
            if (_config.CloudTimeoutMs != timeout)
            {
                _config.CloudTimeoutMs = timeout;
                changed = true;
            }
        }
        TimeoutBox.Text = _config.CloudTimeoutMs.ToString();

        if (changed)
        {
            EmitConfigChanged("已更新防抖/超时参数");
        }
    }

    private void NewCodeBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (string.IsNullOrWhiteSpace(NewContentBox.Text))
            {
                NewContentBox.Focus();
            }
            else
            {
                SubmitPhraseForm();
            }
        }
    }

    private void NewContentBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                // Shift + Enter inserts a newline for multi-line quick phrases
                e.Handled = true;
                int caret = NewContentBox.CaretIndex;
                NewContentBox.Text = NewContentBox.Text.Insert(caret, Environment.NewLine);
                NewContentBox.CaretIndex = caret + Environment.NewLine.Length;
                return;
            }

            e.Handled = true;
            SubmitPhraseForm();
        }
    }

    private void AddPhraseBtn_Click(object sender, RoutedEventArgs e)
    {
        SubmitPhraseForm();
    }

    private void SubmitPhraseForm()
    {
        string code = NewCodeBox.Text.Trim().ToLowerInvariant();
        string content = NewContentBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(code) || !code.All(c => c is >= 'a' and <= 'z'))
        {
            System.Windows.MessageBox.Show("触发码请填写纯英文字母（如 hf、dz、yx、biru）。", "LightIme", MessageBoxButton.OK, MessageBoxImage.Warning);
            NewCodeBox.Focus();
            return;
        }
        if (string.IsNullOrWhiteSpace(content))
        {
            System.Windows.MessageBox.Show("请填写常用语内容。", "LightIme", MessageBoxButton.OK, MessageBoxImage.Warning);
            NewContentBox.Focus();
            return;
        }

        if (_editingPhraseId.HasValue)
        {
            PhraseUpdated?.Invoke(_editingPhraseId.Value, code, content);
            SaveStatusText.Text = $"已更新常用语：{code}";
            CancelEditMode();
        }
        else
        {
            PhraseAdded?.Invoke(code, content);
            SaveStatusText.Text = $"已添加常用语：{code} → {(content.Length > 20 ? content[..20] + "…" : content)}";
        }

        NewCodeBox.Clear();
        NewContentBox.Clear();
        NewCodeBox.Focus();
    }

    private void PhrasesListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PhrasesListView.SelectedItem is not QuickPhrase phrase) return;
        _editingPhraseId = phrase.Id;
        NewCodeBox.Text = phrase.TriggerCode;
        NewContentBox.Text = phrase.Content;
        PhraseFormTitle.Text = $"正在编辑常用语（原触发码：{phrase.TriggerCode}）";
        AddPhraseBtn.Content = "保存";
        CancelEditBtn.Visibility = Visibility.Visible;
        NewContentBox.Focus();
        NewContentBox.CaretIndex = NewContentBox.Text.Length;
    }

    private void CancelEditBtn_Click(object sender, RoutedEventArgs e)
    {
        CancelEditMode();
        NewCodeBox.Clear();
        NewContentBox.Clear();
    }

    private void CancelEditMode()
    {
        _editingPhraseId = null;
        PhraseFormTitle.Text = "添加自定义常用语（中文敲触发码 / 英文敲 ;触发码 → 一键整段秒发）";
        AddPhraseBtn.Content = "添加";
        CancelEditBtn.Visibility = Visibility.Collapsed;
    }

    private void DeletePhraseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is long id)
        {
            if (_editingPhraseId == id) CancelEditMode();
            PhraseDeleted?.Invoke(id);
            SaveStatusText.Text = "已删除该条常用语";
        }
    }

    private void ImportPhrasesBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "短语与词典文件 (*.txt;*.ini;*.yaml)|*.txt;*.ini;*.yaml|所有文件 (*.*)|*.*",
            Title = "导入搜狗 / 微信 / QQ / RIME 自定义短语"
        };

        if (dlg.ShowDialog() == true && PhrasesImportRequested is not null)
        {
            int count = PhrasesImportRequested(dlg.FileName);
            System.Windows.MessageBox.Show(
                count > 0
                    ? $"成功导入 {count} 条常用语，已立即生效！"
                    : "未解析到有效短语（支持 \"触发码,1=内容\" 或 \"触发码=内容\" 格式）。",
                "LightIme 导入结果",
                MessageBoxButton.OK,
                count > 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
    }

    private void ExportStandardBtn_Click(object sender, RoutedEventArgs e)
    {
        ExportWithDialog(ExportLexiconFormat.StandardCustomPhrase, "LightIme_自定义短语.txt", "自定义短语文本 (*.txt)|*.txt");
    }

    private void ExportRimeBtn_Click(object sender, RoutedEventArgs e)
    {
        ExportWithDialog(ExportLexiconFormat.RimeYaml, "lightime_user.dict.yaml", "RIME 词典 (*.yaml)|*.yaml");
    }

    private void ExportWithDialog(ExportLexiconFormat format, string defaultFileName, string filter)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = defaultFileName,
            Filter = filter,
            Title = "导出 LightIme 常用语与个人高频词"
        };

        if (dlg.ShowDialog() == true && ExportRequested is not null)
        {
            int count = ExportRequested(dlg.FileName, format);
            System.Windows.MessageBox.Show(
                $"已成功导出 {count} 条常用语与高频词到：\n{dlg.FileName}",
                "LightIme 导出成功",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void ClearHistoryBtn_Click(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            "确定要清空个人高频词记录吗？（自定义常用语不受影响）",
            "LightIme",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer == MessageBoxResult.Yes)
        {
            ClearHistoryRequested?.Invoke();
            UpdateLearnedCount(0);
            SaveStatusText.Text = "已清空个人高频词记录";
        }
    }

    private void LiveModeBadge_Click(object sender, MouseButtonEventArgs e)
    {
        ToggleModeRequested?.Invoke();
    }

    private void MinimizeToTrayBtn_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void EmitConfigChanged(string statusMessage)
    {
        _config.Normalize();
        SaveStatusText.Text = $"{statusMessage}（{DateTime.Now:HH:mm:ss}）";
        ConfigUpdated?.Invoke(_config.Clone());
    }
}
