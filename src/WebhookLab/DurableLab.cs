using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WebhookLab;

public sealed record DurableResult(int CommittedSteps, Effect[] NewEffects, Report Report);

public static class DurableLab
{
    private const int ApplicationId = 0x57484C31;
    private const string JournalName = "sqlite-journal";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static DurableResult Apply(string path, Archive batch) => Apply(path, batch, null);

    internal static DurableResult Apply(string path, Archive batch, Action<CommitBoundary>? observe)
    {
        using SqliteConnection connection = Open(path, SqliteOpenMode.ReadWriteCreate);
        using (SqliteCommand configuration = Sql(connection, null, "PRAGMA synchronous = FULL"))
            configuration.ExecuteNonQuery();
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        EnsureSchema(connection, transaction, allowCreate: true);

        var engine = new Lab();
        foreach (ArchiveStep step in ReadSteps(connection, transaction))
            engine.Apply(step);

        Effect[] previous = engine.Result(JournalName).Effects;
        if (!previous.SequenceEqual(ReadEffects(connection, transaction)))
            throw new InvalidDataException("Stored effects disagree with the committed journal.");

        foreach (ArchiveStep step in batch.Steps)
        {
            engine.Apply(step);
            using SqliteCommand insert = Sql(connection, transaction, "INSERT INTO journal(step_json) VALUES ($step)");
            insert.Parameters.AddWithValue("$step", JsonSerializer.Serialize(step, Json));
            insert.ExecuteNonQuery();
        }

        Report report = engine.Result(JournalName);
        var priorIds = previous.Select(effect => effect.OperationId).ToHashSet(StringComparer.Ordinal);
        Effect[] added = report.Effects.Where(effect => !priorIds.Contains(effect.OperationId)).ToArray();
        foreach (Effect effect in added)
        {
            using SqliteCommand insert = Sql(connection, transaction, """
                INSERT INTO effects(operation_id, amount_minor, currency, writer_version)
                VALUES ($operation, $amount, $currency, $writer)
                """);
            insert.Parameters.AddWithValue("$operation", effect.OperationId);
            insert.Parameters.AddWithValue("$amount", effect.AmountMinor);
            insert.Parameters.AddWithValue("$currency", effect.Currency);
            insert.Parameters.AddWithValue("$writer", effect.WriterVersion);
            insert.ExecuteNonQuery();
        }

        observe?.Invoke(CommitBoundary.Before);
        transaction.Commit();
        observe?.Invoke(CommitBoundary.After);
        return new DurableResult(batch.Steps.Length, added, report);
    }

    public static Report Replay(string path)
    {
        using SqliteConnection connection = Open(path, SqliteOpenMode.ReadOnly);
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        EnsureSchema(connection, transaction, allowCreate: false);
        return Lab.Run(new Archive(JournalName, ReadSteps(connection, transaction)), readOnly: true);
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var options = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path),
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 15
        };
        var connection = new SqliteConnection(options.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void EnsureSchema(SqliteConnection connection, SqliteTransaction transaction, bool allowCreate)
    {
        using SqliteCommand mainId = Sql(connection, transaction, "PRAGMA application_id");
        long actual = (long)mainId.ExecuteScalar()!;
        if (actual == ApplicationId)
        {
            using SqliteCommand version = Sql(connection, transaction, "PRAGMA user_version");
            if ((long)version.ExecuteScalar()! != 1)
                throw new InvalidDataException("Unsupported webhook journal schema.");
            return;
        }

        using SqliteCommand tables = Sql(connection, transaction, "SELECT COUNT(*) FROM sqlite_schema");
        if (!allowCreate || actual != 0 || (long)tables.ExecuteScalar()! != 0)
            throw new InvalidDataException("The file is not a webhook lab database.");

        using SqliteCommand schema = Sql(connection, transaction, $"""
            CREATE TABLE journal (
                position INTEGER PRIMARY KEY,
                step_json TEXT NOT NULL
            ) STRICT;
            CREATE TABLE effects (
                operation_id TEXT PRIMARY KEY,
                amount_minor INTEGER NOT NULL CHECK (amount_minor > 0),
                currency TEXT NOT NULL CHECK (currency IN ('EUR', 'USD')),
                writer_version TEXT NOT NULL CHECK (writer_version IN ('legacy-1', 'candidate-2'))
            ) STRICT;
            PRAGMA application_id = {ApplicationId};
            PRAGMA user_version = 1;
            """);
        schema.ExecuteNonQuery();
    }

    private static ArchiveStep[] ReadSteps(SqliteConnection connection, SqliteTransaction transaction)
    {
        using SqliteCommand select = Sql(connection, transaction, "SELECT step_json FROM journal ORDER BY position");
        using SqliteDataReader reader = select.ExecuteReader();
        var steps = new List<ArchiveStep>();
        while (reader.Read())
            steps.Add(JsonSerializer.Deserialize<ArchiveStep>(reader.GetString(0), Json)
                ?? throw new InvalidDataException("Empty journal step."));
        return [.. steps];
    }

    private static Effect[] ReadEffects(SqliteConnection connection, SqliteTransaction transaction)
    {
        using SqliteCommand select = Sql(connection, transaction,
            "SELECT operation_id, amount_minor, currency, writer_version FROM effects");
        using SqliteDataReader reader = select.ExecuteReader();
        var effects = new List<Effect>();
        while (reader.Read())
            effects.Add(new Effect(reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3)));
        return effects.OrderBy(effect => effect.OperationId, StringComparer.Ordinal).ToArray();
    }

    private static SqliteCommand Sql(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }
}

internal enum CommitBoundary { Before, After }
