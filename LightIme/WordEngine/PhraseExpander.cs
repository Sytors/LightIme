using LightIme.Native;

namespace LightIme.WordEngine;

/// <summary>
/// Expands dynamic placeholders inside quick phrases at commit time:
///   {date} -> yyyy-MM-dd
///   {time} -> HH:mm
///   {datetime} -> yyyy-MM-dd HH:mm
///   {weekday} -> 星期一..星期日
///   {clipboard} -> current clipboard text
/// </summary>
public static class PhraseExpander
{
    private static readonly string[] Weekdays = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };

    public static string Expand(string template, DateTime? nowLocal = null, Func<string?>? clipboardReader = null)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains('{'))
            return template;

        DateTime now = nowLocal ?? DateTime.Now;
        string result = template
            .Replace("{date}", now.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HH:mm"), StringComparison.OrdinalIgnoreCase)
            .Replace("{datetime}", now.ToString("yyyy-MM-dd HH:mm"), StringComparison.OrdinalIgnoreCase)
            .Replace("{weekday}", Weekdays[(int)now.DayOfWeek], StringComparison.OrdinalIgnoreCase);

        if (result.Contains("{clipboard}", StringComparison.OrdinalIgnoreCase))
        {
            string clip = (clipboardReader ?? SmartTextInjector.ReadClipboardTextSafe)?.Invoke() ?? string.Empty;
            result = result.Replace("{clipboard}", clip, StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }
}
