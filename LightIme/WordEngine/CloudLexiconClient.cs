using System.Net;
using System.Net.Http;
using System.Text.Json;
using LightIme.Models;

namespace LightIme.WordEngine;

public sealed record CloudCandidate(string Word, int MatchedLength, int RankIndex);

/// <summary>
/// Async cloud pinyin lexicon client with built-in Baidu Cloud Input, Google Input Tools,
/// and Custom API support, strict timeout circuit-breaker, and O(1) memory LRU cache.
/// </summary>
public sealed class CloudLexiconClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly LruCache<string, IReadOnlyList<CloudCandidate>> _cache;
    private readonly bool _ownsHttpClient;
    private bool _disposed;

    public CloudLexiconClient(HttpClient? httpClient = null, int cacheCapacity = 512)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectTimeout = TimeSpan.FromMilliseconds(500)
            };
            _http = new HttpClient(handler)
            {
                // Per-request timeout is enforced via CancellationTokenSource
                Timeout = TimeSpan.FromSeconds(5)
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("LightIme/1.0");
            _ownsHttpClient = true;
        }

        _cache = new LruCache<string, IReadOnlyList<CloudCandidate>>(cacheCapacity);
    }

    public int CacheCount => _cache.Count;

    public void ClearCache() => _cache.Clear();

    public bool TryGetCached(string pinyin, AppConfig config, out IReadOnlyList<CloudCandidate> cached)
    {
        string key = BuildCacheKey(pinyin, config);
        return _cache.TryGet(key, out cached);
    }

    /// <summary>
    /// Pre-warms DNS/TLS connection pool on startup so the first user query hits a warm keep-alive socket.
    /// </summary>
    public async Task WarmUpAsync(AppConfig config)
    {
        if (!config.EnableCloudLexicon) return;
        string? url = BuildRequestUrl("a", config);
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
        }
        catch
        {
            // Ignore warm-up errors (offline startup is completely fine)
        }
    }

    public async Task<IReadOnlyList<CloudCandidate>?> QueryAsync(
        string pinyin,
        AppConfig config,
        CancellationToken outerCt)
    {
        if (!config.EnableCloudLexicon || string.IsNullOrWhiteSpace(pinyin))
        {
            return null;
        }

        string cacheKey = BuildCacheKey(pinyin, config);
        if (_cache.TryGet(cacheKey, out var cached))
        {
            return cached;
        }

        string? url = BuildRequestUrl(pinyin, config);
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        // Strict timeout circuit-breaker (default 300ms) so slow/offline networks never stall typing
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        timeoutCts.CancelAfter(Math.Clamp(config.CloudTimeoutMs, 100, 1500));

        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, timeoutCts.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string payload = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            var parsed = ParseResponse(payload, pinyin, config.CloudProvider);
            if (parsed.Count > 0)
            {
                _cache.Set(cacheKey, parsed);
            }
            return parsed;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            // Network unavailable, DNS error, SSL error, malformed JSON -> seamless local fallback
            return null;
        }
    }

    public static string? BuildRequestUrl(string pinyin, AppConfig config)
    {
        string escaped = Uri.EscapeDataString(pinyin);
        return config.CloudProvider switch
        {
            CloudProviderType.Baidu =>
                $"https://olime.baidu.com/py?input={escaped}&inputtype=py&bg=0&ed=15&result=hanzi&resultcoding=utf-8&ch_en=0&clientinfo=web&version=1",
            CloudProviderType.Google =>
                $"https://inputtools.google.com/request?text={escaped}&itc=zh-t-i0-pinyin&num=12&cp=0&cs=1&ie=utf-8&oe=utf-8&app=demopage",
            CloudProviderType.Custom => BuildCustomUrl(config.CustomCloudApiUrl, escaped),
            _ => null
        };
    }

    private static string? BuildCustomUrl(string template, string escapedPinyin)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        template = template.Trim();
        if (template.Contains("{pinyin}", StringComparison.OrdinalIgnoreCase))
        {
            return template.Replace("{pinyin}", escapedPinyin, StringComparison.OrdinalIgnoreCase);
        }

        string sep = template.Contains('?') ? "&" : "?";
        return $"{template}{sep}q={escapedPinyin}";
    }

    private static string BuildCacheKey(string pinyin, AppConfig config)
    {
        return config.CloudProvider == CloudProviderType.Custom
            ? $"C|{config.CustomCloudApiUrl}|{pinyin}"
            : $"{(int)config.CloudProvider}|{pinyin}";
    }

    /// <summary>
    /// Parses Baidu Cloud Input, Google Input Tools, or flexible Custom JSON payloads.
    /// </summary>
    public static IReadOnlyList<CloudCandidate> ParseResponse(string json, string pinyin, CloudProviderType provider)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<CloudCandidate>();

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            return provider switch
            {
                CloudProviderType.Baidu => ParseBaidu(root, pinyin),
                CloudProviderType.Google => ParseGoogle(root, pinyin),
                CloudProviderType.Custom => ParseCustomFlexible(root, pinyin),
                _ => Array.Empty<CloudCandidate>()
            };
        }
        catch
        {
            return Array.Empty<CloudCandidate>();
        }
    }

    private static IReadOnlyList<CloudCandidate> ParseBaidu(JsonElement root, string pinyin)
    {
        // Format: {"status":"T","result":[[["你好",5,{"pinyin":"ni'hao"}],...],"nihao"]}
        if (root.ValueKind != JsonValueKind.Object) return Array.Empty<CloudCandidate>();
        if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Array)
            return Array.Empty<CloudCandidate>();
        if (resultEl.GetArrayLength() == 0) return Array.Empty<CloudCandidate>();

        var firstBucket = resultEl[0];
        if (firstBucket.ValueKind != JsonValueKind.Array) return Array.Empty<CloudCandidate>();

        var list = new List<CloudCandidate>();
        int rank = 0;
        foreach (var entry in firstBucket.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() == 0) continue;
            string? word = entry[0].ValueKind == JsonValueKind.String ? entry[0].GetString() : null;
            if (string.IsNullOrWhiteSpace(word)) continue;

            int matchedLen = pinyin.Length;
            if (entry.GetArrayLength() >= 2 && entry[1].ValueKind == JsonValueKind.Number && entry[1].TryGetInt32(out int parsedLen))
            {
                matchedLen = Math.Clamp(parsedLen, 1, pinyin.Length);
            }

            list.Add(new CloudCandidate(word, matchedLen, rank++));
        }

        return list;
    }

    private static IReadOnlyList<CloudCandidate> ParseGoogle(JsonElement root, string pinyin)
    {
        // Format: ["SUCCESS",[["nihao",["你好","拟好"],[],{"matched_length":[5,5]}]]]
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2) return Array.Empty<CloudCandidate>();
        if (root[0].ValueKind != JsonValueKind.String || !string.Equals(root[0].GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
            return Array.Empty<CloudCandidate>();

        var outer = root[1];
        if (outer.ValueKind != JsonValueKind.Array || outer.GetArrayLength() == 0) return Array.Empty<CloudCandidate>();

        var group = outer[0];
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() < 2) return Array.Empty<CloudCandidate>();

        var wordsEl = group[1];
        if (wordsEl.ValueKind != JsonValueKind.Array) return Array.Empty<CloudCandidate>();

        int[]? matchedLengths = null;
        string[]? annotations = null;
        if (group.GetArrayLength() >= 4 && group[3].ValueKind == JsonValueKind.Object)
        {
            if (group[3].TryGetProperty("matched_length", out var mlEl) && mlEl.ValueKind == JsonValueKind.Array)
            {
                matchedLengths = new int[mlEl.GetArrayLength()];
                int idx = 0;
                foreach (var item in mlEl.EnumerateArray())
                {
                    matchedLengths[idx++] = item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int v)
                        ? v
                        : pinyin.Length;
                }
            }

            if (group[3].TryGetProperty("annotation", out var annEl) && annEl.ValueKind == JsonValueKind.Array)
            {
                annotations = new string[annEl.GetArrayLength()];
                int idx = 0;
                foreach (var item in annEl.EnumerateArray())
                {
                    annotations[idx++] = item.ValueKind == JsonValueKind.String ? (item.GetString() ?? string.Empty) : string.Empty;
                }
            }
        }

        var list = new List<CloudCandidate>();
        int rank = 0;
        foreach (var wordEl in wordsEl.EnumerateArray())
        {
            if (wordEl.ValueKind != JsonValueKind.String) continue;
            string? word = wordEl.GetString();
            if (string.IsNullOrWhiteSpace(word)) continue;

            int matchedLen = pinyin.Length;
            if (matchedLengths is not null && rank < matchedLengths.Length)
            {
                matchedLen = Math.Clamp(matchedLengths[rank], 1, pinyin.Length);
            }
            else if (annotations is not null && rank < annotations.Length && !string.IsNullOrEmpty(annotations[rank]))
            {
                int compactLen = annotations[rank].Replace(" ", string.Empty).Length;
                if (compactLen > 0)
                {
                    matchedLen = Math.Clamp(compactLen, 1, pinyin.Length);
                }
            }

            list.Add(new CloudCandidate(word, matchedLen, rank));
            rank++;
        }

        return list;
    }

    private static IReadOnlyList<CloudCandidate> ParseCustomFlexible(JsonElement root, string pinyin)
    {
        // Try standard Baidu or Google formats first
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("result", out _))
        {
            var baidu = ParseBaidu(root, pinyin);
            if (baidu.Count > 0) return baidu;
        }
        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() >= 2 && root[0].ValueKind == JsonValueKind.String &&
            string.Equals(root[0].GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
        {
            var google = ParseGoogle(root, pinyin);
            if (google.Count > 0) return google;
        }

        // Plain string array or array of objects
        if (root.ValueKind == JsonValueKind.Array)
        {
            return ParseGenericArray(root, pinyin);
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (string prop in new[] { "candidates", "words", "results", "data", "items" })
            {
                if (root.TryGetProperty(prop, out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    var parsed = ParseGenericArray(arr, pinyin);
                    if (parsed.Count > 0) return parsed;
                }
            }
        }

        return Array.Empty<CloudCandidate>();
    }

    private static IReadOnlyList<CloudCandidate> ParseGenericArray(JsonElement arr, string pinyin)
    {
        var list = new List<CloudCandidate>();
        int rank = 0;
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                string? w = el.GetString();
                if (!string.IsNullOrWhiteSpace(w))
                {
                    list.Add(new CloudCandidate(w, pinyin.Length, rank++));
                }
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                string? w = null;
                if (el.TryGetProperty("word", out var wEl) && wEl.ValueKind == JsonValueKind.String) w = wEl.GetString();
                else if (el.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String) w = tEl.GetString();

                if (!string.IsNullOrWhiteSpace(w))
                {
                    int len = pinyin.Length;
                    if (el.TryGetProperty("matchedLength", out var mlEl) && mlEl.TryGetInt32(out int parsed))
                    {
                        len = Math.Clamp(parsed, 1, pinyin.Length);
                    }
                    list.Add(new CloudCandidate(w, len, rank++));
                }
            }
        }
        return list;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }
}
