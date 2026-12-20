namespace LightIme.Models;

/// <summary>
/// User-defined quick phrase / text snippet triggered by a short pinyin/code (e.g. "hf" -> "好的，没问题，我马上处理！").
/// </summary>
public sealed class QuickPhrase
{
    public long Id { get; set; }
    public string TriggerCode { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}
