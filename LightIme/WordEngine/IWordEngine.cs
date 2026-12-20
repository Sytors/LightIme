using LightIme.Models;

namespace LightIme.WordEngine;

public sealed record WordQueryResult(
    string Pinyin,
    IReadOnlyList<CandidateItem> Candidates,
    bool IsFromCloud);

/// <summary>
/// Abstraction for the dual-layer local + cloud lexicon engine.
/// </summary>
public interface IWordEngine : IDisposable
{
    /// <summary>
    /// Raised asynchronously when cloud candidates arrive and merge with local results.
    /// </summary>
    event Action<WordQueryResult>? CloudResultsUpdated;

    /// <summary>
    /// Instant (<1ms) local query returning personal high-frequency + built-in dictionary candidates.
    /// Also triggers debounced asynchronous cloud lookup if enabled.
    /// </summary>
    IReadOnlyList<CandidateItem> QueryInstantAndScheduleCloud(string pinyin);

    /// <summary>
    /// Queries ONLY user-defined Quick Phrases (used for English-mode prefix snippet trigger like ";hf").
    /// </summary>
    IReadOnlyList<CandidateItem> QueryQuickPhrasesOnly(string code);

    /// <summary>
    /// Cancels any pending debounced/in-flight cloud lookup.
    /// </summary>
    void CancelPendingCloudQuery();

    /// <summary>
    /// Records a user selection asynchronously to boost personal frequency in SQLite + memory Trie.
    /// </summary>
    void RecordSelection(string pinyin, string word);

    /// <summary>
    /// Applies updated cloud/network configuration at runtime.
    /// </summary>
    void UpdateConfig(AppConfig config);
}
