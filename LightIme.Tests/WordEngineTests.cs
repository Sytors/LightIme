using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using LightIme.Models;
using LightIme.WordEngine;
using Xunit;

namespace LightIme.Tests;

public sealed class WordEngineTests : IDisposable
{
    private readonly string _tempDir;

    public WordEngineTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "LightImeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void Ranking_QuickPhrase_AbovePersonal_AboveCloudExact_AboveLocalExact()
    {
        string dbPath = Path.Combine(_tempDir, "rank.db");
        using var store = new UserLexiconStore(dbPath, seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new StubHandler(_ => "{}")));
        var config = new AppConfig { EnableCloudLexicon = true };
        using var engine = new WordEngine.WordEngine(store, cloud, config);

        // Add Quick Phrase for "nihao"
        engine.AddOrUpdateQuickPhrase("nihao", "你好，请问有什么可以帮您？");
        // Record personal high-frequency word
        engine.RecordSelection("nihao", "拟好");

        var cloudCandidates = new List<CloudCandidate>
        {
            new("你好世界", 5, 0),
            new("你好", 5, 1)
        };

        var ranked = engine.BuildRankedCandidates("nihao", cloudCandidates);

        Assert.True(ranked.Count >= 3);
        Assert.Equal("你好，请问有什么可以帮您？", ranked[0].Text);
        Assert.Equal(CandidateSource.QuickPhrase, ranked[0].Source);
        Assert.Equal("拟好", ranked[1].Text);
        Assert.Equal(CandidateSource.Personal, ranked[1].Source);
        Assert.Equal("你好世界", ranked[2].Text);
        Assert.Equal(CandidateSource.CloudExact, ranked[2].Source);
        Assert.Equal(ranked.Count, ranked.Select(c => c.Text).Distinct().Count());
    }

    [Fact]
    public void BuiltinPhrases_IncludeBiru_AndAvoidSingleCharNoise()
    {
        string dbPath = Path.Combine(_tempDir, "biru.db");
        using var store = new UserLexiconStore(dbPath, seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new StubHandler(_ => "{}")));
        var config = new AppConfig { EnableCloudLexicon = false };
        using var engine = new WordEngine.WordEngine(store, cloud, config);

        // Single character "b" should NOT spam single-char noise in Companion Bar
        var single = engine.QueryInstantAndScheduleCloud("b");
        Assert.Empty(single);

        // Exact multi-char phrase "biru" returns "比如" immediately offline
        var biru = engine.QueryInstantAndScheduleCloud("biru");
        Assert.NotEmpty(biru);
        Assert.Equal("比如", biru[0].Text);
    }

    [Fact]
    public async Task OfflineOrTimeoutCloud_FallsBackInstantlyToLocalWithoutBlocking()
    {
        string dbPath = Path.Combine(_tempDir, "offline.db");
        using var store = new UserLexiconStore(dbPath, seedDefaultPhrases: false);
        using var http = new HttpClient(new FailingHandler());
        using var cloud = new CloudLexiconClient(http);
        var config = new AppConfig
        {
            EnableCloudLexicon = true,
            CloudDebounceMs = 20,
            CloudTimeoutMs = 150
        };
        using var engine = new WordEngine.WordEngine(store, cloud, config);

        bool cloudCallbackFired = false;
        engine.CloudResultsUpdated += _ => cloudCallbackFired = true;

        var instant = engine.QueryInstantAndScheduleCloud("shurufa");
        Assert.NotEmpty(instant);
        Assert.Equal("输入法", instant[0].Text);
        Assert.Equal(CandidateSource.LocalExact, instant[0].Source);

        await Task.Delay(120);
        Assert.False(cloudCallbackFired);
    }

    [Fact]
    public async Task CloudResponse_CachedInLru_SecondQueryIsInstantWithZeroExtraHttpCalls()
    {
        int httpCallCount = 0;
        string googleJson = """["SUCCESS",[["reci",["热词测试","热词"],[],{"matched_length":[4,4]}]]]""";

        string dbPath = Path.Combine(_tempDir, "lru.db");
        using var store = new UserLexiconStore(dbPath, seedDefaultPhrases: false);
        using var http = new HttpClient(new StubHandler(_ =>
        {
            Interlocked.Increment(ref httpCallCount);
            return googleJson;
        }));
        using var cloud = new CloudLexiconClient(http);
        var config = new AppConfig
        {
            EnableCloudLexicon = true,
            CloudProvider = CloudProviderType.Google,
            CloudDebounceMs = 25,
            CloudTimeoutMs = 300
        };
        using var engine = new WordEngine.WordEngine(store, cloud, config);

        var tcs = new TaskCompletionSource<WordQueryResult>();
        engine.CloudResultsUpdated += res => tcs.TrySetResult(res);

        engine.QueryInstantAndScheduleCloud("reci");
        var cloudResult = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(cloudResult.IsFromCloud);
        Assert.Equal("热词测试", cloudResult.Candidates[0].Text);
        Assert.Equal(1, httpCallCount);

        var secondInstant = engine.QueryInstantAndScheduleCloud("reci");
        Assert.Equal("热词测试", secondInstant[0].Text);
        await Task.Delay(80);
        Assert.Equal(1, httpCallCount);
    }

    [Fact]
    public async Task UserLexiconStore_AndLexiconExporter_PersistAndExportCleanly()
    {
        string dbPath = Path.Combine(_tempDir, "persist.db");
        using (var store1 = new UserLexiconStore(dbPath, seedDefaultPhrases: false))
        {
            store1.UpsertQuickPhrase("dz", "北京市朝阳区示例路 88 号");
            store1.EnqueueRecordUsage("ceshi", "测试专属词", DateTime.UtcNow);
            store1.EnqueueRecordUsage("ceshi", "测试专属词", DateTime.UtcNow);
            await store1.FlushAsync();
        }

        using var store2 = new UserLexiconStore(dbPath, seedDefaultPhrases: false);
        var phrases = store2.LoadQuickPhrases();
        Assert.Single(phrases);
        Assert.Equal("dz", phrases[0].TriggerCode);

        var words = store2.LoadAll();
        var item = Assert.Single(words);
        Assert.Equal(2, item.UsageCount);

        string stdExport = Path.Combine(_tempDir, "std.txt");
        int stdCount = LexiconExporter.ExportToFile(stdExport, phrases, words, ExportLexiconFormat.StandardCustomPhrase);
        Assert.Equal(2, stdCount);
        Assert.Contains("dz,1=北京市朝阳区示例路 88 号", File.ReadAllText(stdExport));

        string rimeExport = Path.Combine(_tempDir, "rime.yaml");
        int rimeCount = LexiconExporter.ExportToFile(rimeExport, phrases, words, ExportLexiconFormat.RimeYaml);
        Assert.Equal(2, rimeCount);
        Assert.Contains("测试专属词\tceshi\t", File.ReadAllText(rimeExport));

        // Round-trip import test
        var imported = LexiconExporter.ImportFromFile(stdExport);
        Assert.Equal(2, imported.Count);
        Assert.Contains(imported, x => x.TriggerCode == "dz" && x.Content == "北京市朝阳区示例路 88 号");
    }

    [Fact]
    public void BuiltinInitials_AndPhraseExpander_WorkAsExpected()
    {
        string dbPath = Path.Combine(_tempDir, "init.db");
        using var store = new UserLexiconStore(dbPath, seedDefaultPhrases: false);
        using var cloud = new CloudLexiconClient(new HttpClient(new StubHandler(_ => "{}")));
        var config = new AppConfig { EnableCloudLexicon = false };
        using var engine = new WordEngine.WordEngine(store, cloud, config);

        // Initials "rgzn" -> "人工智能"
        var initials = engine.QueryInstantAndScheduleCloud("rgzn");
        Assert.NotEmpty(initials);
        Assert.Equal("人工智能", initials[0].Text);

        // Dynamic variables expansion
        var dt = new DateTime(2026, 12, 20, 14, 5, 0);
        string expanded = PhraseExpander.Expand(
            "日期：{date} 时间：{time} 剪贴板：{clipboard}",
            nowLocal: dt,
            clipboardReader: () => "测试内容");
        Assert.Equal("日期：2026-12-20 时间：14:05 剪贴板：测试内容", expanded);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, string> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responder(request), Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw new HttpRequestException("Simulated offline network");
        }
    }
}
