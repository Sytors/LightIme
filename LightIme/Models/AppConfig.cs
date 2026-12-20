using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LightIme.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CloudProviderType
{
    Google,
    Baidu,
    Custom
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NativeSwitchMethod
{
    Imm32WithShiftFallback,
    Imm32Only,
    ShiftBridge,
    CtrlSpaceBridge
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppThemeMode
{
    Auto,
    Light,
    Dark
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CompanionCommitKey
{
    Tab,
    RightCtrl,
    F2,
    Semicolon
}

/// <summary>
/// Persistent application settings saved to config.json.
/// </summary>
public sealed class AppConfig
{
    public HotkeyBinding ToggleHotkey { get; set; } = HotkeyBinding.Default();
    public int CapsLockHoldThresholdMs { get; set; } = 400;
    public NativeSwitchMethod NativeSwitchMethod { get; set; } = NativeSwitchMethod.Imm32WithShiftFallback;
    public bool EnableCompanionBar { get; set; } = true;
    public CompanionCommitKey CompanionCommitKey { get; set; } = CompanionCommitKey.Tab;
    public bool EnableEnglishPrefixSnippets { get; set; } = true;
    public string EnglishSnippetPrefix { get; set; } = ";";
    public bool EnablePerWindowState { get; set; } = true;
    public bool EnableAutoEnglishApps { get; set; } = true;
    public string AutoEnglishProcesses { get; set; } = "WindowsTerminal, cmd, powershell, pwsh, mstsc";
    public bool EnableQuickCaptureHotkey { get; set; } = true;
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.Auto;
    public bool EnableCloudLexicon { get; set; } = true;
    public CloudProviderType CloudProvider { get; set; } = CloudProviderType.Google;
    public string CustomCloudApiUrl { get; set; } = string.Empty;
    public int CloudDebounceMs { get; set; } = 65;
    public int CloudTimeoutMs { get; set; } = 450;
    public int MaxCompanionItems { get; set; } = 5;
    public bool ShowStatusToast { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool StartInChineseMode { get; set; } = true;

    public HashSet<string> GetAutoEnglishProcessSet()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(AutoEnglishProcesses)) return set;
        foreach (var raw in AutoEnglishProcesses.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string name = raw.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name[..^4];
            if (name.Length > 0) set.Add(name);
        }
        return set;
    }

    public AppConfig Clone() => new()
    {
        ToggleHotkey = ToggleHotkey.Clone(),
        CapsLockHoldThresholdMs = CapsLockHoldThresholdMs,
        NativeSwitchMethod = NativeSwitchMethod,
        EnableCompanionBar = EnableCompanionBar,
        CompanionCommitKey = CompanionCommitKey,
        EnableEnglishPrefixSnippets = EnableEnglishPrefixSnippets,
        EnglishSnippetPrefix = EnglishSnippetPrefix,
        EnablePerWindowState = EnablePerWindowState,
        EnableAutoEnglishApps = EnableAutoEnglishApps,
        AutoEnglishProcesses = AutoEnglishProcesses,
        EnableQuickCaptureHotkey = EnableQuickCaptureHotkey,
        ThemeMode = ThemeMode,
        EnableCloudLexicon = EnableCloudLexicon,
        CloudProvider = CloudProvider,
        CustomCloudApiUrl = CustomCloudApiUrl,
        CloudDebounceMs = CloudDebounceMs,
        CloudTimeoutMs = CloudTimeoutMs,
        MaxCompanionItems = MaxCompanionItems,
        ShowStatusToast = ShowStatusToast,
        StartWithWindows = StartWithWindows,
        StartInChineseMode = StartInChineseMode
    };

    public void Normalize()
    {
        ToggleHotkey ??= HotkeyBinding.Default();
        CapsLockHoldThresholdMs = Math.Clamp(CapsLockHoldThresholdMs, 200, 1500);
        CloudDebounceMs = Math.Clamp(CloudDebounceMs, 20, 250);
        CloudTimeoutMs = Math.Clamp(CloudTimeoutMs, 100, 1500);
        MaxCompanionItems = Math.Clamp(MaxCompanionItems, 3, 5);
        CustomCloudApiUrl ??= string.Empty;
        AutoEnglishProcesses ??= string.Empty;
        if (string.IsNullOrWhiteSpace(EnglishSnippetPrefix) || EnglishSnippetPrefix.Length > 1)
        {
            EnglishSnippetPrefix = ";";
        }
    }
}

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _gate = new();
    public string ConfigPath { get; }
    public string DataDirectory { get; }

    public ConfigStore(string? baseDirectory = null)
    {
        DataDirectory = ResolveWritableDirectory(baseDirectory);
        ConfigPath = Path.Combine(DataDirectory, "config.json");
    }

    public AppConfig Load()
    {
        lock (_gate)
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var json = File.ReadAllText(ConfigPath);
                    var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                    if (cfg is not null)
                    {
                        cfg.Normalize();
                        return cfg;
                    }
                }
            }
            catch
            {
                // Corrupt config safely falls back to defaults.
            }

            var defaultConfig = new AppConfig();
            defaultConfig.Normalize();
            Save(defaultConfig);
            return defaultConfig;
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Normalize();

        lock (_gate)
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonSerializer.Serialize(config, JsonOptions);
            var tempPath = ConfigPath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, ConfigPath, overwrite: true);
        }
    }

    private static string ResolveWritableDirectory(string? explicitDirectory)
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory))
        {
            Directory.CreateDirectory(explicitDirectory);
            return explicitDirectory;
        }

        var exeDir = AppContext.BaseDirectory;
        try
        {
            var probe = Path.Combine(exeDir, ".write_probe_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return exeDir;
        }
        catch
        {
            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "LightIme");
            Directory.CreateDirectory(appData);
            return appData;
        }
    }
}
