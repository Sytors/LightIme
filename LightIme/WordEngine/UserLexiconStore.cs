using System.IO;
using System.Threading.Channels;
using LightIme.Models;
using Microsoft.Data.Sqlite;

namespace LightIme.WordEngine;

public sealed record UserWordRecord(string Pinyin, string Word, int UsageCount, DateTime LastUsedAtUtc);

/// <summary>
/// SQLite WAL-backed persistence store for:
/// 1. User-selected personal high-frequency words (usage_count + last_used_at, async channel writes)
/// 2. User-defined quick phrases / text snippets (quick_phrases table)
/// </summary>
public sealed class UserLexiconStore : IDisposable
{
    private readonly string _connectionString;
    private readonly Channel<(string Pinyin, string Word, DateTime UsedAtUtc)> _writeChannel;
    private readonly Task _writerTask;
    private readonly CancellationTokenSource _cts = new();
    private int _pendingWrites;
    private bool _disposed;

    public string DatabasePath { get; }

    public UserLexiconStore(string databasePath, bool seedDefaultPhrases = true)
    {
        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        InitializeSchema(seedDefaultPhrases);

        _writeChannel = Channel.CreateUnbounded<(string, string, DateTime)>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        _writerTask = Task.Run(ProcessWriteQueueAsync);
    }

    private void InitializeSchema(bool seedDefaultPhrases)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS user_words (
                pinyin TEXT NOT NULL,
                word TEXT NOT NULL,
                usage_count INTEGER NOT NULL DEFAULT 1,
                last_used_at TEXT NOT NULL,
                PRIMARY KEY (pinyin, word)
            );
            CREATE INDEX IF NOT EXISTS idx_user_words_pinyin ON user_words(pinyin);

            CREATE TABLE IF NOT EXISTS quick_phrases (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                trigger_code TEXT NOT NULL,
                content TEXT NOT NULL,
                note TEXT NOT NULL DEFAULT '',
                UNIQUE(trigger_code, content)
            );
            CREATE INDEX IF NOT EXISTS idx_quick_phrases_code ON quick_phrases(trigger_code);

            CREATE TABLE IF NOT EXISTS meta (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();

        if (!seedDefaultPhrases) return;

        using var checkSeed = conn.CreateCommand();
        checkSeed.CommandText = "SELECT value FROM meta WHERE key = 'seeded_phrases'";
        if (checkSeed.ExecuteScalar() is null)
        {
            using var tx = conn.BeginTransaction();
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT OR IGNORE INTO quick_phrases (trigger_code, content, note) VALUES
                    ('hf', '好的，没问题，我马上处理！', '快捷工作回复'),
                    ('sd', '收到，已安排跟进！', '确认收到'),
                    ('xx', '谢谢，辛苦了！', '常用致谢');
                INSERT OR REPLACE INTO meta (key, value) VALUES ('seeded_phrases', '1');
                """;
            insert.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public List<UserWordRecord> LoadAll()
    {
        var list = new List<UserWordRecord>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT pinyin, word, usage_count, last_used_at FROM user_words";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string pinyin = reader.GetString(0);
            string word = reader.GetString(1);
            int count = reader.GetInt32(2);
            string ts = reader.GetString(3);
            if (!DateTime.TryParse(ts, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime dt))
            {
                dt = DateTime.UtcNow;
            }
            list.Add(new UserWordRecord(pinyin, word, count, dt));
        }

        return list;
    }

    public List<QuickPhrase> LoadQuickPhrases()
    {
        var list = new List<QuickPhrase>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, trigger_code, content, note FROM quick_phrases ORDER BY id DESC";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new QuickPhrase
            {
                Id = reader.GetInt64(0),
                TriggerCode = reader.GetString(1),
                Content = reader.GetString(2),
                Note = reader.GetString(3)
            });
        }
        return list;
    }

    public QuickPhrase UpsertQuickPhrase(string triggerCode, string content, string note = "")
    {
        triggerCode = triggerCode.Trim().ToLowerInvariant();
        content = content.Trim();
        note = note.Trim();

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO quick_phrases (trigger_code, content, note)
            VALUES ($code, $content, $note)
            ON CONFLICT(trigger_code, content) DO UPDATE SET note = $note;
            SELECT id FROM quick_phrases WHERE trigger_code = $code AND content = $content;
            """;
        cmd.Parameters.AddWithValue("$code", triggerCode);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$note", note);

        long id = Convert.ToInt64(cmd.ExecuteScalar());
        return new QuickPhrase
        {
            Id = id,
            TriggerCode = triggerCode,
            Content = content,
            Note = note
        };
    }

    public QuickPhrase UpdateQuickPhrase(long id, string triggerCode, string content, string note = "")
    {
        triggerCode = triggerCode.Trim().ToLowerInvariant();
        content = content.Trim();
        note = note.Trim();

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE quick_phrases
            SET trigger_code = $code, content = $content, note = $note
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$code", triggerCode);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$note", note);
        cmd.ExecuteNonQuery();

        return new QuickPhrase
        {
            Id = id,
            TriggerCode = triggerCode,
            Content = content,
            Note = note
        };
    }

    public void DeleteQuickPhrase(long id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM quick_phrases WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public int GetTotalLearnedCount()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM user_words";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        catch
        {
            return 0;
        }
    }

    public void EnqueueRecordUsage(string pinyin, string word, DateTime usedAtUtc)
    {
        if (_disposed || string.IsNullOrWhiteSpace(pinyin) || string.IsNullOrWhiteSpace(word)) return;
        Interlocked.Increment(ref _pendingWrites);
        if (!_writeChannel.Writer.TryWrite((pinyin.ToLowerInvariant(), word, usedAtUtc)))
        {
            Interlocked.Decrement(ref _pendingWrites);
        }
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        int guard = 0;
        while (Volatile.Read(ref _pendingWrites) > 0 && guard++ < 200 && !ct.IsCancellationRequested)
        {
            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }

    public void ClearAll()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM user_words";
        cmd.ExecuteNonQuery();
    }

    private async Task ProcessWriteQueueAsync()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(_cts.Token).ConfigureAwait(false);

            using var upsertCmd = conn.CreateCommand();
            upsertCmd.CommandText = """
                INSERT INTO user_words (pinyin, word, usage_count, last_used_at)
                VALUES ($pinyin, $word, 1, $ts)
                ON CONFLICT(pinyin, word) DO UPDATE SET
                    usage_count = usage_count + 1,
                    last_used_at = $ts;
                """;
            var pPinyin = upsertCmd.Parameters.Add("$pinyin", SqliteType.Text);
            var pWord = upsertCmd.Parameters.Add("$word", SqliteType.Text);
            var pTs = upsertCmd.Parameters.Add("$ts", SqliteType.Text);

            await foreach (var item in _writeChannel.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                try
                {
                    pPinyin.Value = item.Pinyin;
                    pWord.Value = item.Word;
                    pTs.Value = item.UsedAtUtc.ToString("O");
                    await upsertCmd.ExecuteNonQueryAsync(_cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore transient write errors
                }
                finally
                {
                    Interlocked.Decrement(ref _pendingWrites);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown
        }
        catch
        {
            // Never throw unhandled exception from background writer
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writeChannel.Writer.TryComplete();
        try
        {
            _writerTask.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            // Best-effort flush on exit
        }
        _cts.Cancel();
        _cts.Dispose();
    }
}
