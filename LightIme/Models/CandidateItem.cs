namespace LightIme.Models;

public enum CandidateSource
{
    QuickPhrase = 0,   // Absolute top: user-defined quick phrases / snippets (e.g. "hf" -> full sentence)
    Personal = 1,      // High priority: user's frequently selected words
    CloudExact = 2,    // Exact full-pinyin cloud hot/common words
    LocalExact = 3     // Exact built-in local phrase match (instant offline support)
}

/// <summary>
/// Single candidate entry shown in the non-intrusive Companion Pinned Bar.
/// </summary>
public sealed class CandidateItem
{
    public required string Text { get; init; }
    public required string Pinyin { get; init; }
    public CandidateSource Source { get; init; }
    public double Score { get; init; }
    public int UsageCount { get; init; }

    public string DisplayPreview => Text.Length > 18 ? Text[..18] + "…" : Text;

    public string Badge => Source switch
    {
        CandidateSource.QuickPhrase => "短语",
        CandidateSource.Personal => "常用",
        CandidateSource.CloudExact => "云",
        _ => string.Empty
    };
}
