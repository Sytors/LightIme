using LightIme.Models;

namespace LightIme.WordEngine;

/// <summary>
/// Dual-layer companion lexicon engine connecting to the user's existing Windows IME.
/// Strictly ranks high-value suggestions (deduplicated) for the non-intrusive Companion Bar:
///   1. User-defined Quick Phrases / Snippets (absolute #1 pin, e.g. "hf" -> full sentence)
///   2. Personal high-frequency words (SQLite usage_count + recency decay)
///   3. Exact full-pinyin cloud hot/common words (debounced async + LRU + timeout circuit-breaker)
///   4. Built-in exact multi-char phrases (instant offline fallback, avoids noisy single-char popups)
/// </summary>
public sealed class WordEngine : IWordEngine
{
    private readonly PinyinTrie _trie = new();
    private readonly UserLexiconStore _store;
    private readonly CloudLexiconClient _cloud;
    private readonly object _queryLock = new();
    private readonly object _phraseLock = new();

    private List<QuickPhrase> _quickPhrases = new();
    private AppConfig _config;
    private CancellationTokenSource? _activeCloudCts;
    private bool _disposed;

    public event Action<WordQueryResult>? CloudResultsUpdated;

    public WordEngine(UserLexiconStore store, CloudLexiconClient cloud, AppConfig config, bool loadBuiltinDictionary = true)
    {
        _store = store;
        _cloud = cloud;
        _config = config.Clone();

        if (loadBuiltinDictionary)
        {
            BuiltinDictionary.Populate(_trie);
        }

        LoadPersonalHistoryIntoTrie();
        ReloadQuickPhrases();
    }

    private void LoadPersonalHistoryIntoTrie()
    {
        try
        {
            var records = _store.LoadAll();
            foreach (var r in records)
            {
                _trie.UpsertPersonalUsage(r.Pinyin, r.Word, r.UsageCount, r.LastUsedAtUtc);
            }
        }
        catch
        {
            // Never fail startup on transient db read error
        }
    }

    public IReadOnlyList<QuickPhrase> GetQuickPhrases()
    {
        lock (_phraseLock)
        {
            return _quickPhrases.ToList();
        }
    }

    public QuickPhrase AddOrUpdateQuickPhrase(string triggerCode, string content, string note = "")
    {
        var saved = _store.UpsertQuickPhrase(triggerCode, content, note);
        ReloadQuickPhrases();
        return saved;
    }

    public QuickPhrase UpdateQuickPhrase(long id, string triggerCode, string content, string note = "")
    {
        var updated = _store.UpdateQuickPhrase(id, triggerCode, content, note);
        ReloadQuickPhrases();
        return updated;
    }

    public void DeleteQuickPhrase(long id)
    {
        _store.DeleteQuickPhrase(id);
        ReloadQuickPhrases();
    }

    public int ImportQuickPhrases(string filePath)
    {
        var items = LexiconExporter.ImportFromFile(filePath);
        int imported = 0;
        foreach (var (code, content) in items)
        {
            _store.UpsertQuickPhrase(code, content);
            imported++;
        }
        if (imported > 0)
        {
            ReloadQuickPhrases();
        }
        return imported;
    }

    public IReadOnlyList<CandidateItem> QueryQuickPhrasesOnly(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return Array.Empty<CandidateItem>();
        code = code.ToLowerInvariant();

        List<QuickPhrase> snapshot;
        lock (_phraseLock) snapshot = _quickPhrases;

        var matched = new List<CandidateItem>();
        foreach (var phrase in snapshot)
        {
            if (string.Equals(phrase.TriggerCode, code, StringComparison.OrdinalIgnoreCase))
            {
                matched.Add(new CandidateItem
                {
                    Text = phrase.Content,
                    Pinyin = phrase.TriggerCode,
                    Source = CandidateSource.QuickPhrase,
                    Score = 100000.0 + phrase.Id
                });
            }
            else if (phrase.TriggerCode.StartsWith(code, StringComparison.OrdinalIgnoreCase))
            {
                matched.Add(new CandidateItem
                {
                    Text = phrase.Content,
                    Pinyin = phrase.TriggerCode,
                    Source = CandidateSource.QuickPhrase,
                    Score = 50000.0 - (phrase.TriggerCode.Length - code.Length) * 100.0
                });
            }
        }

        int limit;
        lock (_queryLock) limit = _config.MaxCompanionItems;
        return matched.OrderByDescending(c => c.Score).Take(limit).ToList();
    }

    public int ExportUserLexicon(string filePath, ExportLexiconFormat format)
    {
        var phrases = GetQuickPhrases();
        var personal = _store.LoadAll();
        return LexiconExporter.ExportToFile(filePath, phrases, personal, format);
    }

    private void ReloadQuickPhrases()
    {
        try
        {
            var loaded = _store.LoadQuickPhrases();
            lock (_phraseLock)
            {
                _quickPhrases = loaded;
            }
        }
        catch
        {
            // Ignore transient load errors
        }
    }

    public void UpdateConfig(AppConfig config)
    {
        lock (_queryLock)
        {
            bool providerChanged = _config.CloudProvider != config.CloudProvider
                                   || !string.Equals(_config.CustomCloudApiUrl, config.CustomCloudApiUrl, StringComparison.Ordinal);
            _config = config.Clone();
            if (providerChanged)
            {
                _cloud.ClearCache();
            }
        }
    }

    public IReadOnlyList<CandidateItem> QueryInstantAndScheduleCloud(string pinyin)
    {
        if (string.IsNullOrWhiteSpace(pinyin))
        {
            CancelPendingCloudQuery();
            return Array.Empty<CandidateItem>();
        }

        pinyin = pinyin.ToLowerInvariant();
        AppConfig cfgSnapshot;
        CancellationTokenSource? ctsToStart = null;

        lock (_queryLock)
        {
            cfgSnapshot = _config.Clone();
            CancelPendingCloudQueryLocked();

            // Only query cloud for >=2 characters so single keystrokes never spam HTTP
            bool shouldUseCloud = cfgSnapshot.EnableCloudLexicon && pinyin.Length >= 2;
            if (shouldUseCloud && _cloud.TryGetCached(pinyin, cfgSnapshot, out var cachedCloud))
            {
                return BuildRankedCandidates(pinyin, cachedCloud);
            }

            if (shouldUseCloud)
            {
                ctsToStart = new CancellationTokenSource();
                _activeCloudCts = ctsToStart;
            }
        }

        var localOnly = BuildRankedCandidates(pinyin, cloudCandidates: null);

        if (ctsToStart is not null)
        {
            _ = FetchCloudDebouncedAsync(pinyin, cfgSnapshot, ctsToStart.Token);
        }

        return localOnly;
    }

    public void CancelPendingCloudQuery()
    {
        lock (_queryLock)
        {
            CancelPendingCloudQueryLocked();
        }
    }

    public void RecordSelection(string pinyin, string word)
    {
        if (string.IsNullOrWhiteSpace(pinyin) || string.IsNullOrWhiteSpace(word)) return;
        pinyin = pinyin.ToLowerInvariant();
        var now = DateTime.UtcNow;

        _trie.IncrementPersonalUsage(pinyin, word, now);
        _store.EnqueueRecordUsage(pinyin, word, now);
    }

    public int GetLearnedWordCount() => _store.GetTotalLearnedCount();

    public void ClearPersonalHistory()
    {
        _store.ClearAll();
        _trie.ClearAllPersonalUsage();
    }

    private void CancelPendingCloudQueryLocked()
    {
        if (_activeCloudCts is not null)
        {
            try { _activeCloudCts.Cancel(); } catch { }
            _activeCloudCts.Dispose();
            _activeCloudCts = null;
        }
    }

    private async Task FetchCloudDebouncedAsync(string pinyin, AppConfig config, CancellationToken ct)
    {
        try
        {
            int debounceMs = Math.Clamp(config.CloudDebounceMs, 20, 250);
            await Task.Delay(debounceMs, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return;

            var cloudCandidates = await _cloud.QueryAsync(pinyin, config, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || cloudCandidates is null || cloudCandidates.Count == 0)
            {
                return;
            }

            var merged = BuildRankedCandidates(pinyin, cloudCandidates);
            if (!ct.IsCancellationRequested && merged.Count > 0)
            {
                CloudResultsUpdated?.Invoke(new WordQueryResult(pinyin, merged, IsFromCloud: true));
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke
        }
        catch
        {
            // Seamless silent fallback to local candidates
        }
    }

    /// <summary>
    /// Companion-mode deterministic ranking (deduplicated, top MaxCompanionItems):
    ///   1. QuickPhrase (user custom snippets matching trigger_code)
    ///   2. Personal high-frequency words (usage_count > 0)
    ///   3. CloudExact full-pinyin hot/common words
    ///   4. LocalExact multi-char phrases (length >= 2)
    /// </summary>
    internal IReadOnlyList<CandidateItem> BuildRankedCandidates(
        string pinyin,
        IReadOnlyList<CloudCandidate>? cloudCandidates)
    {
        var now = DateTime.UtcNow;
        var bestByWord = new Dictionary<string, CandidateItem>(StringComparer.Ordinal);

        void AddOrUpgrade(CandidateItem item)
        {
            if (!bestByWord.TryGetValue(item.Text, out var existing))
            {
                bestByWord[item.Text] = item;
                return;
            }

            if (item.Source < existing.Source || (item.Source == existing.Source && item.Score > existing.Score))
            {
                bestByWord[item.Text] = item;
            }
        }

        // 1. User-defined Quick Phrases (absolute #1 pin)
        List<QuickPhrase> phrasesSnapshot;
        lock (_phraseLock)
        {
            phrasesSnapshot = _quickPhrases;
        }

        foreach (var phrase in phrasesSnapshot)
        {
            if (string.Equals(phrase.TriggerCode, pinyin, StringComparison.OrdinalIgnoreCase))
            {
                AddOrUpgrade(new CandidateItem
                {
                    Text = phrase.Content,
                    Pinyin = phrase.TriggerCode,
                    Source = CandidateSource.QuickPhrase,
                    Score = 100000.0 + phrase.Id
                });
            }
            else if (pinyin.Length >= 2 && phrase.TriggerCode.StartsWith(pinyin, StringComparison.OrdinalIgnoreCase))
            {
                AddOrUpgrade(new CandidateItem
                {
                    Text = phrase.Content,
                    Pinyin = phrase.TriggerCode,
                    Source = CandidateSource.QuickPhrase,
                    Score = 50000.0 - (phrase.TriggerCode.Length - pinyin.Length) * 100.0
                });
            }
        }

        // 2. Exact local Trie entries -> Personal (Tier 1) and multi-char LocalExact (Tier 3)
        var exactLocal = _trie.QueryExact(pinyin);
        foreach (var entry in exactLocal)
        {
            if (entry.UsageCount > 0)
            {
                double personalScore = ComputePersonalScore(entry.UsageCount, entry.LastUsedAtUtc, now);
                AddOrUpgrade(new CandidateItem
                {
                    Text = entry.Word,
                    Pinyin = entry.Pinyin,
                    Source = CandidateSource.Personal,
                    Score = personalScore,
                    UsageCount = entry.UsageCount
                });
            }
            else if (pinyin.Length >= 2 && entry.Word.Length >= 2)
            {
                // Companion mode skips single-char noise so native IME stays clean for 1-char typing
                AddOrUpgrade(new CandidateItem
                {
                    Text = entry.Word,
                    Pinyin = entry.Pinyin,
                    Source = CandidateSource.LocalExact,
                    Score = entry.BaseWeight,
                    UsageCount = 0
                });
            }
        }

        // 3. Exact full-pinyin cloud hot/common words (Tier 2)
        if (cloudCandidates is not null && pinyin.Length >= 2)
        {
            foreach (var cc in cloudCandidates)
            {
                if (cc.MatchedLength >= pinyin.Length)
                {
                    double cloudScore = 15000.0 - cc.RankIndex * 50.0;
                    AddOrUpgrade(new CandidateItem
                    {
                        Text = cc.Word,
                        Pinyin = pinyin,
                        Source = CandidateSource.CloudExact,
                        Score = cloudScore,
                        UsageCount = 0
                    });
                }
            }
        }

        int limit;
        lock (_queryLock)
        {
            limit = _config.MaxCompanionItems;
        }

        return bestByWord.Values
            .OrderBy(c => (int)c.Source)
            .ThenByDescending(c => c.Score)
            .ThenBy(c => c.Text.Length)
            .Take(limit)
            .ToList();
    }

    private static double ComputePersonalScore(int usageCount, DateTime lastUsedUtc, DateTime nowUtc)
    {
        double daysAgo = Math.Max(0.0, (nowUtc - lastUsedUtc).TotalDays);
        double recencyFactor = 1.0 / (1.0 + daysAgo * 0.08);
        return 10000.0 + usageCount * 1000.0 * recencyFactor + recencyFactor * 100.0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPendingCloudQuery();
        _cloud.Dispose();
        _store.Dispose();
    }
}
