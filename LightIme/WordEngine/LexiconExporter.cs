using System.IO;
using System.Text;
using LightIme.Models;

namespace LightIme.WordEngine;

public enum ExportLexiconFormat
{
    /// <summary>
    /// Standard "code,1=content" format compatible with Sogou Pinyin, WeType, QQ Pinyin, and Microsoft Pinyin phrase tools.
    /// </summary>
    StandardCustomPhrase,
    /// <summary>
    /// RIME (Weasel / 小狼毫) YAML user dictionary format ("word\tpinyin\tweight").
    /// </summary>
    RimeYaml
}

/// <summary>
/// Exports LightIme quick phrases & personal high-frequency words so the user can also import them
/// natively into Sogou / WeType / Microsoft Pinyin / RIME.
/// </summary>
public static class LexiconExporter
{
    public static int ExportToFile(
        string filePath,
        IReadOnlyList<QuickPhrase> phrases,
        IReadOnlyList<UserWordRecord> personalWords,
        ExportLexiconFormat format)
    {
        var sb = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int exported = 0;

        if (format == ExportLexiconFormat.RimeYaml)
        {
            sb.AppendLine("# LightIme 导出词库（RIME / 小狼毫）");
            sb.AppendLine("---");
            sb.AppendLine("name: lightime_user");
            sb.AppendLine($"version: \"{DateTime.Now:yyyy.MM.dd}\"");
            sb.AppendLine("sort: by_weight");
            sb.AppendLine("...");

            foreach (var p in phrases)
            {
                string key = $"{p.TriggerCode}\t{p.Content}";
                if (seen.Add(key))
                {
                    sb.AppendLine($"{p.Content}\t{p.TriggerCode}\t100000");
                    exported++;
                }
            }

            foreach (var w in personalWords.OrderByDescending(x => x.UsageCount))
            {
                string key = $"{w.Pinyin}\t{w.Word}";
                if (seen.Add(key))
                {
                    sb.AppendLine($"{w.Word}\t{w.Pinyin}\t{1000 + w.UsageCount * 100}");
                    exported++;
                }
            }

            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return exported;
        }

        // Standard custom phrase format: code,1=content (compatible with Sogou / WeType / QQ / MS Pinyin phrase import)
        sb.AppendLine("; LightIme 导出常用语与个人高频词（可直接导入搜狗 / 微信 / QQ 输入法自定义短语）");
        foreach (var p in phrases)
        {
            string key = $"{p.TriggerCode}|{p.Content}";
            if (seen.Add(key))
            {
                string safeContent = p.Content.Replace("\r\n", "\n");
                sb.AppendLine($"{p.TriggerCode},1={safeContent}");
                exported++;
            }
        }

        foreach (var w in personalWords.OrderByDescending(x => x.UsageCount))
        {
            string key = $"{w.Pinyin}|{w.Word}";
            if (seen.Add(key))
            {
                sb.AppendLine($"{w.Pinyin},1={w.Word}");
                exported++;
            }
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return exported;
    }

    /// <summary>
    /// Imports custom phrases from Sogou/WeType/QQ/MS format ("code,1=content" or "code=content")
    /// or RIME TSV format ("content\tcode\tweight").
    /// </summary>
    public static List<(string TriggerCode, string Content)> ImportFromFile(string filePath)
    {
        var results = new List<(string TriggerCode, string Content)>();
        if (!File.Exists(filePath)) return results;

        foreach (string rawLine in File.ReadLines(filePath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line is "---" or "...")
                continue;

            int eqIdx = line.IndexOf('=');
            if (eqIdx > 0 && eqIdx < line.Length - 1)
            {
                string left = line[..eqIdx].Trim();
                string content = line[(eqIdx + 1)..].Trim();
                int commaIdx = left.IndexOf(',');
                string code = (commaIdx > 0 ? left[..commaIdx] : left).Trim().ToLowerInvariant();
                if (IsValidTriggerCode(code) && content.Length > 0)
                {
                    results.Add((code, content));
                }
                continue;
            }

            // Tab-separated RIME format: content\tcode[\tweight]
            string[] cols = line.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length >= 2)
            {
                string c0 = cols[0].Trim();
                string c1 = cols[1].Trim().ToLowerInvariant().Replace(" ", string.Empty);
                if (IsValidTriggerCode(c1) && c0.Length > 0)
                {
                    results.Add((c1, c0));
                }
            }
        }

        return results;
    }

    private static bool IsValidTriggerCode(string code) =>
        code.Length is >= 1 and <= 24 && code.All(c => c is >= 'a' and <= 'z');
}
