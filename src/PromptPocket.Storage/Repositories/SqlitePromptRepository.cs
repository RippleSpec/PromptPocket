using System.Globalization;
using Microsoft.Data.Sqlite;
using PromptPocket.Core.Models;
using PromptPocket.Core.Services;

namespace PromptPocket.Storage.Repositories;

public sealed class SqlitePromptRepository : IPromptRepository
{
    private readonly string _databasePath;
    private readonly string _connectionString;

    public SqlitePromptRepository(string? dataDirectory = null)
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

        var resolvedDataDirectory = dataDirectory
            ?? Environment.GetEnvironmentVariable("PROMPTPOCKET_DATA_DIR")
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PromptPocket");

        Directory.CreateDirectory(resolvedDataDirectory);
        _databasePath = Path.Combine(resolvedDataDirectory, "prompts.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public string DatabasePath => _databasePath;

    public async Task<string> BackupAndImportAsync(
        IReadOnlyList<PromptEntry> prompts,
        CancellationToken cancellationToken = default)
    {
        if (prompts.Count == 0)
        {
            throw new ArgumentException("没有可导入的提示词。", nameof(prompts));
        }

        var backupDirectory = Path.Combine(Path.GetDirectoryName(_databasePath)!, "backups");
        Directory.CreateDirectory(backupDirectory);
        var backupPath = Path.Combine(backupDirectory,
            $"prompts-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.db");

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using (var backup = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backupPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString()))
        {
            await backup.OpenAsync(cancellationToken);
            connection.BackupDatabase(backup);
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = """
            INSERT INTO Prompts (Id, Title, Body, Tags, CreatedUtc, UpdatedUtc,
                                 IsDeleted, DeletedUtc, IsFavorite, LastUsedUtc, UseCount)
            VALUES ($id, $title, $body, $tags, $createdUtc, $updatedUtc,
                    0, NULL, 0, NULL, 0);
            """;
        command.Parameters.Add("$id", SqliteType.Text);
        command.Parameters.Add("$title", SqliteType.Text);
        command.Parameters.Add("$body", SqliteType.Text);
        command.Parameters.Add("$tags", SqliteType.Text);
        command.Parameters.Add("$createdUtc", SqliteType.Text);
        command.Parameters.Add("$updatedUtc", SqliteType.Text);
        foreach (var prompt in prompts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            command.Parameters["$id"].Value = prompt.Id.ToString("D");
            command.Parameters["$title"].Value = prompt.Title;
            command.Parameters["$body"].Value = prompt.Body;
            command.Parameters["$tags"].Value = prompt.Tags;
            command.Parameters["$createdUtc"].Value = prompt.CreatedUtc.ToString("O", CultureInfo.InvariantCulture);
            command.Parameters["$updatedUtc"].Value = prompt.UpdatedUtc.ToString("O", CultureInfo.InvariantCulture);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return backupPath;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Prompts (
                Id TEXT NOT NULL PRIMARY KEY,
                Title TEXT NOT NULL,
                Body TEXT NOT NULL,
                Tags TEXT NOT NULL DEFAULT '',
                CreatedUtc TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL,
                IsDeleted INTEGER NOT NULL DEFAULT 0,
                DeletedUtc TEXT NULL,
                IsFavorite INTEGER NOT NULL DEFAULT 0,
                LastUsedUtc TEXT NULL,
                UseCount INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_Prompts_IsDeleted_UpdatedUtc
                ON Prompts (IsDeleted, UpdatedUtc DESC);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);

        await EnsureColumnAsync(connection, "IsFavorite", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await EnsureColumnAsync(connection, "DeletedUtc", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "LastUsedUtc", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "UseCount", "INTEGER NOT NULL DEFAULT 0", cancellationToken);

        await using var backfill = connection.CreateCommand();
        backfill.CommandText = "UPDATE Prompts SET DeletedUtc = UpdatedUtc WHERE IsDeleted = 1 AND DeletedUtc IS NULL;";
        await backfill.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PromptEntry>> GetAllAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Title, Body, Tags, CreatedUtc, UpdatedUtc, IsDeleted, DeletedUtc, IsFavorite, LastUsedUtc, UseCount
            FROM Prompts
            WHERE $includeDeleted = 1 OR IsDeleted = 0
            ORDER BY IsDeleted ASC, UpdatedUtc DESC;
            """;
        command.Parameters.AddWithValue("$includeDeleted", includeDeleted ? 1 : 0);

        var prompts = new List<PromptEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            prompts.Add(new PromptEntry
            {
                Id = Guid.Parse(reader.GetString(0)),
                Title = reader.GetString(1),
                Body = reader.GetString(2),
                Tags = reader.GetString(3),
                CreatedUtc = DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
                UpdatedUtc = DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
                IsDeleted = reader.GetInt64(6) != 0,
                DeletedUtc = reader.IsDBNull(7)
                    ? null
                    : DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                IsFavorite = reader.GetInt64(8) != 0,
                LastUsedUtc = reader.IsDBNull(9)
                    ? null
                    : DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture),
                UseCount = reader.GetInt32(10)
            });
        }

        return prompts;
    }

    public async Task SaveAsync(PromptEntry prompt, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Prompts (Id, Title, Body, Tags, CreatedUtc, UpdatedUtc, IsDeleted, DeletedUtc, IsFavorite, LastUsedUtc, UseCount)
            VALUES ($id, $title, $body, $tags, $createdUtc, $updatedUtc, $isDeleted, $deletedUtc, $isFavorite, $lastUsedUtc, $useCount)
            ON CONFLICT(Id) DO UPDATE SET
                Title = excluded.Title,
                Body = excluded.Body,
                Tags = excluded.Tags,
                UpdatedUtc = excluded.UpdatedUtc,
                IsDeleted = excluded.IsDeleted,
                DeletedUtc = excluded.DeletedUtc,
                IsFavorite = excluded.IsFavorite,
                LastUsedUtc = excluded.LastUsedUtc,
                UseCount = excluded.UseCount;
            """;
        command.Parameters.AddWithValue("$id", prompt.Id.ToString("D"));
        command.Parameters.AddWithValue("$title", prompt.Title);
        command.Parameters.AddWithValue("$body", prompt.Body);
        command.Parameters.AddWithValue("$tags", prompt.Tags);
        command.Parameters.AddWithValue("$createdUtc", prompt.CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$updatedUtc", prompt.UpdatedUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$isDeleted", prompt.IsDeleted ? 1 : 0);
        command.Parameters.AddWithValue(
            "$deletedUtc",
            prompt.DeletedUtc is null
                ? DBNull.Value
                : prompt.DeletedUtc.Value.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$isFavorite", prompt.IsFavorite ? 1 : 0);
        command.Parameters.AddWithValue(
            "$lastUsedUtc",
            prompt.LastUsedUtc is null
                ? DBNull.Value
                : prompt.LastUsedUtc.Value.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$useCount", prompt.UseCount);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetDeletedAsync(Guid id, bool isDeleted, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Prompts
            SET IsDeleted = $isDeleted, DeletedUtc = $deletedUtc, UpdatedUtc = $updatedUtc
            WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$isDeleted", isDeleted ? 1 : 0);
        var changedUtc = DateTimeOffset.UtcNow;
        command.Parameters.AddWithValue(
            "$deletedUtc",
            isDeleted ? changedUtc.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        command.Parameters.AddWithValue("$updatedUtc", changedUtc.ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeletePermanentlyAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Prompts WHERE Id = $id AND IsDeleted = 1;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> DeleteExpiredAsync(
        DateTimeOffset deletedBeforeUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Prompts WHERE IsDeleted = 1 AND DeletedUtc < $cutoffUtc;";
        command.Parameters.AddWithValue("$cutoffUtc", deletedBeforeUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetFavoriteAsync(Guid id, bool isFavorite, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Prompts
            SET IsFavorite = $isFavorite
            WHERE Id = $id AND IsDeleted = 0;
            """;
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$isFavorite", isFavorite ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MarkUsedAsync(Guid id, DateTimeOffset usedUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Prompts
            SET LastUsedUtc = $lastUsedUtc, UseCount = UseCount + 1
            WHERE Id = $id AND IsDeleted = 0;
            """;
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$lastUsedUtc", usedUtc.ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static async Task EnsureColumnAsync(
        SqliteConnection connection,
        string columnName,
        string columnDefinition,
        CancellationToken cancellationToken)
    {
        var found = false;
        await using (var inspect = connection.CreateCommand())
        {
            inspect.CommandText = "PRAGMA table_info(Prompts);";
            await using var reader = await inspect.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }
        }

        if (found)
        {
            return;
        }

        await using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE Prompts ADD COLUMN {columnName} {columnDefinition};";
        await alter.ExecuteNonQueryAsync(cancellationToken);
    }
}
