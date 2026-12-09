using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Desk.Explain;
using Microsoft.Data.Sqlite;

namespace Desk.Governance;

public sealed record GovernanceEntry(
    long Seq,
    string OccurredAt,
    string EventType,
    string Actor,
    string PayloadJson,
    string PrevHash,
    string RowHash);

public static class GovEvents
{
    public const string BookGenerated = "book_generated";
    public const string BacktestCompleted = "backtest_completed";
    public const string ModelPromoted = "model_promoted";
    public const string ModelRejected = "model_rejected";
    public const string ModelPending = "model_pending_signoff";
    public const string ActionDrafted = "action_drafted";
    public const string ActionApproved = "action_approved";
    public const string ActionRejected = "action_rejected";
    public const string DriftNoted = "drift_noted";
    public const string RetrainEvaluated = "retrain_evaluated";
    public const string ExplainerEvaluated = "explainer_evaluated";
    public const string ExplainerPromoted = "explainer_promoted";
}

public sealed class GovernanceLog : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();

    public GovernanceLog(string connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (!string.IsNullOrWhiteSpace(builder.DataSource)
            && !string.Equals(builder.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
            && !builder.DataSource.Contains("mode=memory", StringComparison.OrdinalIgnoreCase))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(builder.DataSource));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        _connection = new SqliteConnection(connectionString);
        _connection.Open();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText =
            """
            CREATE TABLE IF NOT EXISTS governance_log (
              seq INTEGER PRIMARY KEY AUTOINCREMENT,
              occurred_at TEXT NOT NULL,
              event_type TEXT NOT NULL,
              actor TEXT NOT NULL,
              payload_json TEXT NOT NULL,
              prev_hash TEXT NOT NULL,
              row_hash TEXT NOT NULL
            );
            CREATE TRIGGER IF NOT EXISTS governance_no_update
            BEFORE UPDATE ON governance_log
            BEGIN
              SELECT RAISE(ABORT, 'governance log is append-only');
            END;
            CREATE TRIGGER IF NOT EXISTS governance_no_delete
            BEFORE DELETE ON governance_log
            BEGIN
              SELECT RAISE(ABORT, 'governance log is append-only');
            END;
            """;
        cmd.ExecuteNonQuery();
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                using var cmd = _connection.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM governance_log;";
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }
    }

    public void Append(string eventType, string actor, object payload, DateTimeOffset? when = null)
    {
        lock (_gate)
        {
            var previous = LatestHash() ?? "genesis";
            var at = (when ?? DateTimeOffset.UtcNow).ToString("O");
            var json = JsonSerializer.Serialize(payload, JsonDefaults.Options);
            var hash = Hash(previous, eventType, actor, json, at);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                INSERT INTO governance_log (occurred_at, event_type, actor, payload_json, prev_hash, row_hash)
                VALUES ($at, $type, $actor, $json, $prev, $hash);
                """;
            cmd.Parameters.AddWithValue("$at", at);
            cmd.Parameters.AddWithValue("$type", eventType);
            cmd.Parameters.AddWithValue("$actor", actor);
            cmd.Parameters.AddWithValue("$json", json);
            cmd.Parameters.AddWithValue("$prev", previous);
            cmd.Parameters.AddWithValue("$hash", hash);
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<GovernanceEntry> ReadAll()
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                SELECT seq, occurred_at, event_type, actor, payload_json, prev_hash, row_hash
                FROM governance_log ORDER BY seq ASC;
                """;
            using var reader = cmd.ExecuteReader();
            var rows = new List<GovernanceEntry>();
            while (reader.Read())
            {
                rows.Add(new GovernanceEntry(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6)));
            }

            return rows;
        }
    }

    public bool VerifyChain(out string? error)
    {
        var rows = ReadAll();
        var previous = "genesis";
        foreach (var row in rows)
        {
            if (row.PrevHash != previous)
            {
                error = $"Row {row.Seq} does not follow the previous hash.";
                return false;
            }

            var expected = Hash(row.PrevHash, row.EventType, row.Actor, row.PayloadJson, row.OccurredAt);
            if (!string.Equals(expected, row.RowHash, StringComparison.Ordinal))
            {
                error = $"Row {row.Seq} hash does not match its payload.";
                return false;
            }

            previous = row.RowHash;
        }

        error = null;
        return true;
    }

    public void ExecuteRaw(string sql)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose() => _connection.Dispose();

    private string? LatestHash()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT row_hash FROM governance_log ORDER BY seq DESC LIMIT 1;";
        return cmd.ExecuteScalar() as string;
    }

    private static string Hash(string previous, string eventType, string actor, string json, string at)
    {
        var raw = previous + "\n" + eventType + "\n" + actor + "\n" + json + "\n" + at;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
