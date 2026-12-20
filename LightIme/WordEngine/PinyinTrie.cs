namespace LightIme.WordEngine;

public sealed class TrieWordEntry
{
    public required string Pinyin { get; init; }
    public required string Word { get; init; }
    public int BaseWeight { get; set; }
    public int UsageCount { get; set; }
    public DateTime LastUsedAtUtc { get; set; }
}

/// <summary>
/// High-speed in-memory prefix tree (Trie) storing built-in words and personal usage frequency.
/// Optimized for sub-millisecond reads during typing.
/// </summary>
public sealed class PinyinTrie
{
    private sealed class Node
    {
        public Dictionary<char, Node>? Children;
        public List<TrieWordEntry>? Entries;
    }

    private readonly Node _root = new();
    private readonly ReaderWriterLockSlim _rwLock = new(LockRecursionPolicy.NoRecursion);

    public void InsertBase(string pinyin, string word, int baseWeight)
    {
        if (string.IsNullOrEmpty(pinyin) || string.IsNullOrEmpty(word)) return;
        pinyin = pinyin.ToLowerInvariant();

        _rwLock.EnterWriteLock();
        try
        {
            var node = GetOrCreateNodeLocked(pinyin);
            node.Entries ??= new List<TrieWordEntry>(4);

            for (int i = 0; i < node.Entries.Count; i++)
            {
                if (string.Equals(node.Entries[i].Word, word, StringComparison.Ordinal))
                {
                    if (baseWeight > node.Entries[i].BaseWeight)
                        node.Entries[i].BaseWeight = baseWeight;
                    return;
                }
            }

            node.Entries.Add(new TrieWordEntry
            {
                Pinyin = pinyin,
                Word = word,
                BaseWeight = baseWeight
            });
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void UpsertPersonalUsage(string pinyin, string word, int usageCount, DateTime lastUsedAtUtc)
    {
        if (string.IsNullOrEmpty(pinyin) || string.IsNullOrEmpty(word)) return;
        pinyin = pinyin.ToLowerInvariant();

        _rwLock.EnterWriteLock();
        try
        {
            var node = GetOrCreateNodeLocked(pinyin);
            node.Entries ??= new List<TrieWordEntry>(4);

            for (int i = 0; i < node.Entries.Count; i++)
            {
                if (string.Equals(node.Entries[i].Word, word, StringComparison.Ordinal))
                {
                    node.Entries[i].UsageCount = usageCount;
                    node.Entries[i].LastUsedAtUtc = lastUsedAtUtc;
                    return;
                }
            }

            node.Entries.Add(new TrieWordEntry
            {
                Pinyin = pinyin,
                Word = word,
                BaseWeight = 10,
                UsageCount = usageCount,
                LastUsedAtUtc = lastUsedAtUtc
            });
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public int IncrementPersonalUsage(string pinyin, string word, DateTime usedAtUtc)
    {
        if (string.IsNullOrEmpty(pinyin) || string.IsNullOrEmpty(word)) return 0;
        pinyin = pinyin.ToLowerInvariant();

        _rwLock.EnterWriteLock();
        try
        {
            var node = GetOrCreateNodeLocked(pinyin);
            node.Entries ??= new List<TrieWordEntry>(4);

            for (int i = 0; i < node.Entries.Count; i++)
            {
                if (string.Equals(node.Entries[i].Word, word, StringComparison.Ordinal))
                {
                    node.Entries[i].UsageCount++;
                    node.Entries[i].LastUsedAtUtc = usedAtUtc;
                    return node.Entries[i].UsageCount;
                }
            }

            var entry = new TrieWordEntry
            {
                Pinyin = pinyin,
                Word = word,
                BaseWeight = 10,
                UsageCount = 1,
                LastUsedAtUtc = usedAtUtc
            };
            node.Entries.Add(entry);
            return 1;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void ClearAllPersonalUsage()
    {
        _rwLock.EnterWriteLock();
        try
        {
            ClearUsageRecursive(_root);
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    private static void ClearUsageRecursive(Node node)
    {
        if (node.Entries is not null)
        {
            foreach (var e in node.Entries)
            {
                e.UsageCount = 0;
                e.LastUsedAtUtc = default;
            }
        }
        if (node.Children is not null)
        {
            foreach (var child in node.Children.Values)
            {
                ClearUsageRecursive(child);
            }
        }
    }

    public List<TrieWordEntry> QueryExact(string pinyin)
    {
        var result = new List<TrieWordEntry>();
        if (string.IsNullOrEmpty(pinyin)) return result;

        _rwLock.EnterReadLock();
        try
        {
            var node = FindNodeLocked(pinyin);
            if (node?.Entries is not null)
            {
                result.AddRange(node.Entries);
            }
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
        return result;
    }

    /// <summary>
    /// Collects words matching prefixes of the typed pinyin (longest prefix first),
    /// enabling offline continuous phrase typing when full input has no exact entry.
    /// </summary>
    public List<(TrieWordEntry Entry, int MatchedLength)> QueryPrefixSegments(string pinyin, int maxPerLength = 12)
    {
        var result = new List<(TrieWordEntry, int)>();
        if (string.IsNullOrEmpty(pinyin)) return result;

        _rwLock.EnterReadLock();
        try
        {
            var node = _root;
            var stack = new List<(List<TrieWordEntry> Entries, int Length)>();

            for (int i = 0; i < pinyin.Length; i++)
            {
                if (node.Children is null || !node.Children.TryGetValue(pinyin[i], out node))
                {
                    break;
                }

                // Skip full length (handled by QueryExact)
                if (i + 1 < pinyin.Length && node.Entries is { Count: > 0 })
                {
                    stack.Add((node.Entries, i + 1));
                }
            }

            // Longest matched prefix first
            for (int s = stack.Count - 1; s >= 0; s--)
            {
                var (entries, len) = stack[s];
                int taken = 0;
                foreach (var entry in entries)
                {
                    result.Add((entry, len));
                    if (++taken >= maxPerLength) break;
                }
            }
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
        return result;
    }

    /// <summary>
    /// Finds words whose pinyin starts with the typed prefix (for autocomplete while typing).
    /// </summary>
    public List<TrieWordEntry> QueryCompletions(string pinyinPrefix, int maxResults = 30)
    {
        var result = new List<TrieWordEntry>();
        if (string.IsNullOrEmpty(pinyinPrefix)) return result;

        _rwLock.EnterReadLock();
        try
        {
            var startNode = FindNodeLocked(pinyinPrefix);
            if (startNode is null) return result;

            var queue = new Queue<Node>();
            if (startNode.Children is not null)
            {
                foreach (var child in startNode.Children.Values)
                {
                    queue.Enqueue(child);
                }
            }

            // BFS favors shorter (closer) completions first
            while (queue.Count > 0 && result.Count < maxResults)
            {
                var current = queue.Dequeue();
                if (current.Entries is not null)
                {
                    foreach (var entry in current.Entries)
                    {
                        result.Add(entry);
                        if (result.Count >= maxResults) break;
                    }
                }

                if (current.Children is not null && result.Count < maxResults)
                {
                    foreach (var child in current.Children.Values)
                    {
                        queue.Enqueue(child);
                    }
                }
            }
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
        return result;
    }

    private Node GetOrCreateNodeLocked(string pinyin)
    {
        var current = _root;
        foreach (char ch in pinyin)
        {
            current.Children ??= new Dictionary<char, Node>(4);
            if (!current.Children.TryGetValue(ch, out var next))
            {
                next = new Node();
                current.Children[ch] = next;
            }
            current = next;
        }
        return current;
    }

    private Node? FindNodeLocked(string pinyin)
    {
        var current = _root;
        foreach (char ch in pinyin)
        {
            if (current.Children is null || !current.Children.TryGetValue(ch, out current))
            {
                return null;
            }
        }
        return current;
    }
}
