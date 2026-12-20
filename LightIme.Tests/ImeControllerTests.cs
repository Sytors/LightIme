using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using LightIme.HotkeyManager;
using LightIme.ImeController;
using LightIme.Models;
using LightIme.Native;
using LightIme.WordEngine;
using Xunit;

namespace LightIme.Tests;

public sealed class ImeControllerTests : IDisposable
{
    private readonly string _tempDir;

    public ImeControllerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "LightImeCtrl_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static KeyHookEventArgs Down(int vk, bool shift = false, bool ctrl = false, bool alt = false) => new()
    {
        VirtualKey = vk,
        IsKeyDown = true,
        Shift = shift,
        Ctrl = ctrl,
        Alt = alt
    };

    private static KeyHookEventArgs Up(int vk) => new()
    {
        VirtualKey = vk,
        IsKeyDown = false
    };

    [Fact]
    public void NormalTyping_NeverSwallowed_AndTabCommitsPinnedQuickPhrase()
    {
        var committed = new List<CompanionCommitRequest>();
        var config = new AppConfig
        {
            EnableCloudLexicon = false,
            EnableCompanionBar = true,
            StartInChineseMode = true
        };

        using var store = new UserLexiconStore(Path.Combine(_tempDir, "ctrl1.db"), seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new DummyHandler()));
        using var engine = new WordEngine.WordEngine(store, cloud, config);
        engine.AddOrUpdateQuickPhrase("hf", "好的，没问题，我马上处理！");

        using var controller = new ImeController.ImeController(
            engine,
            config,
            companionCommitter: req => committed.Add(req),
            nativeSwitcher: (_, _) => { });

        Assert.False(controller.HandleKey(Down('H')));
        Assert.False(controller.HandleKey(Up('H')));
        Assert.False(controller.HandleKey(Down('F')));
        Assert.False(controller.HandleKey(Up('F')));

        Assert.True(controller.HandleKey(Down(NativeMethods.VK_TAB)));
        Assert.True(controller.HandleKey(Up(NativeMethods.VK_TAB)));

        Assert.Single(committed);
        Assert.Equal("好的，没问题，我马上处理！", committed[0].Text);
        Assert.True(committed[0].DismissNativePreeditWithEsc);
        Assert.Equal(0, committed[0].BackspaceCount);
    }

    [Fact]
    public void EnglishPrefixSnippet_ReplacesPrefixAndCodeWithBackspaces()
    {
        var committed = new List<CompanionCommitRequest>();
        var config = new AppConfig
        {
            EnableCloudLexicon = false,
            EnableCompanionBar = true,
            EnableEnglishPrefixSnippets = true,
            EnglishSnippetPrefix = ";",
            StartInChineseMode = false
        };

        using var store = new UserLexiconStore(Path.Combine(_tempDir, "ctrl_eng.db"), seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new DummyHandler()));
        using var engine = new WordEngine.WordEngine(store, cloud, config);
        engine.AddOrUpdateQuickPhrase("yx", "hello@example.com");

        using var controller = new ImeController.ImeController(
            engine,
            config,
            companionCommitter: req => committed.Add(req),
            nativeSwitcher: (_, _) => { });

        // Normal English word "yx" without ';' does NOT trigger Tab
        Assert.False(controller.HandleKey(Down('Y')));
        Assert.False(controller.HandleKey(Down('X')));
        Assert.False(controller.HandleKey(Down(NativeMethods.VK_TAB)));
        Assert.Empty(committed);

        // With ';' prefix: ";yx" + Tab replaces 3 chars via Backspace
        Assert.False(controller.HandleKey(Down(NativeMethods.VK_OEM_1)));
        Assert.False(controller.HandleKey(Down('Y')));
        Assert.False(controller.HandleKey(Down('X')));
        Assert.True(controller.HandleKey(Down(NativeMethods.VK_TAB)));

        Assert.Single(committed);
        Assert.Equal("hello@example.com", committed[0].Text);
        Assert.False(committed[0].DismissNativePreeditWithEsc);
        Assert.Equal(3, committed[0].BackspaceCount);
    }

    [Fact]
    public void SpacePassesThroughToNativeIme_AndDismissesCompanionBar()
    {
        var snapshots = new List<CompanionStateSnapshot>();
        var config = new AppConfig
        {
            EnableCloudLexicon = false,
            EnableCompanionBar = true,
            StartInChineseMode = true
        };

        using var store = new UserLexiconStore(Path.Combine(_tempDir, "ctrl2.db"), seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new DummyHandler()));
        using var engine = new WordEngine.WordEngine(store, cloud, config);
        using var controller = new ImeController.ImeController(
            engine,
            config,
            companionCommitter: _ => { },
            nativeSwitcher: (_, _) => { });

        controller.CompanionStateChanged += s => snapshots.Add(s);

        foreach (char c in "BIRU")
        {
            Assert.False(controller.HandleKey(Down(c)));
        }

        Assert.True(snapshots.Last().IsVisible);
        Assert.Equal("比如", snapshots.Last().Candidates[0].Text);

        Assert.False(controller.HandleKey(Down(NativeMethods.VK_SPACE)));
        Assert.False(snapshots.Last().IsVisible);
    }

    [Fact]
    public void AutoEnglishProcess_SwitchesToEnglishAutomatically_AndRestoresPreviousWindow()
    {
        var switches = new List<bool>();
        var config = new AppConfig
        {
            EnablePerWindowState = true,
            EnableAutoEnglishApps = true,
            AutoEnglishProcesses = "WindowsTerminal, cmd",
            StartInChineseMode = true
        };

        using var store = new UserLexiconStore(Path.Combine(_tempDir, "ctrl4.db"), seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new DummyHandler()));
        using var engine = new WordEngine.WordEngine(store, cloud, config);
        using var controller = new ImeController.ImeController(
            engine,
            config,
            companionCommitter: _ => { },
            nativeSwitcher: (ch, _) => switches.Add(ch));

        // Start in Notepad (Chinese)
        controller.OnForegroundWindowChanged(new IntPtr(100), "notepad");
        Assert.True(controller.IsChineseMode);

        // Switch to WindowsTerminal -> auto English
        controller.OnForegroundWindowChanged(new IntPtr(200), "WindowsTerminal");
        Assert.False(controller.IsChineseMode);
        Assert.Contains(false, switches);

        // Switch back to Notepad -> restores Chinese
        controller.OnForegroundWindowChanged(new IntPtr(100), "notepad");
        Assert.True(controller.IsChineseMode);
    }

    [Fact]
    public void AltPlusNumber_CommitsSlotWithAltReleaseFlag_AndToggleDrivesNativeBridge()
    {
        var committed = new List<CompanionCommitRequest>();
        var nativeSwitches = new List<(bool TargetChinese, NativeSwitchMethod Method)>();
        var config = new AppConfig
        {
            EnableCloudLexicon = false,
            EnableCompanionBar = true,
            StartInChineseMode = true,
            NativeSwitchMethod = NativeSwitchMethod.Imm32WithShiftFallback
        };

        using var store = new UserLexiconStore(Path.Combine(_tempDir, "ctrl3.db"), seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new DummyHandler()));
        using var engine = new WordEngine.WordEngine(store, cloud, config);
        using var controller = new ImeController.ImeController(
            engine,
            config,
            companionCommitter: req => committed.Add(req),
            nativeSwitcher: (ch, m) => nativeSwitches.Add((ch, m)));

        foreach (char c in "BIRU") controller.HandleKey(Down(c));

        Assert.True(controller.HandleKey(Down('2', alt: true)));
        Assert.True(controller.HandleKey(Up('2')));
        Assert.Single(committed);
        Assert.Equal("比喻", committed[0].Text);
        Assert.True(committed[0].ReleaseAltFirst);

        controller.ToggleMode();
        Assert.False(controller.IsChineseMode);
        Assert.Single(nativeSwitches);
        Assert.False(nativeSwitches[0].TargetChinese);
    }

    private sealed class DummyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            });
    }
}
