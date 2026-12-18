using Dapper;
using Microsoft.Data.Sqlite;

namespace AntennaLive.Data;

public sealed class StudioDatabase(string path)
{
    private const string MigrationPrefix = "AntennaLive.Data.Migrations.";
    private static readonly string[] Scripts = typeof(StudioDatabase).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(MigrationPrefix, StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).ToArray();

    private readonly string connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = Path.GetFullPath(path),
        ForeignKeys = true,
        Pooling = false
    }.ToString();

    // Microsoft.Data.Sqlite executes even async commands synchronously.
    internal Task<T> RunAsync<T>(Func<SqliteConnection, T> operation, CancellationToken token) =>
        Task.Run(() =>
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            token.ThrowIfCancellationRequested();
            return operation(connection);
        }, token);

    public Task InitializeAsync(CancellationToken token) => RunAsync(connection =>
    {
        if (connection.ExecuteScalar<string>("PRAGMA journal_mode=WAL") != "wal")
            throw new InvalidOperationException("WAL mode unavailable.");

        using var transaction = connection.BeginTransaction();
        var version = connection.ExecuteScalar<int>("PRAGMA user_version", transaction: transaction);
        var assembly = typeof(StudioDatabase).Assembly;
        if (Scripts.Length == 0 || version < 0 || version > Scripts.Length)
            throw new InvalidOperationException("Unsupported database version.");

        for (var index = 0; index < Scripts.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var next = index + 1;
            if (!Scripts[index].StartsWith($"{MigrationPrefix}{next:D3}_", StringComparison.Ordinal))
                throw new InvalidOperationException("Invalid migration sequence.");
            if (next <= version)
                continue;

            using var reader = new StreamReader(assembly.GetManifestResourceStream(Scripts[index])!);
            connection.Execute(reader.ReadToEnd(), transaction: transaction);
            connection.Execute($"PRAGMA user_version={next}", transaction: transaction);
        }
        token.ThrowIfCancellationRequested();
        transaction.Commit();
        return true;
    }, token);

    public static Task ValidateBackupAsync(string path, CancellationToken token) => Task.Run(() =>
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();
        int version = connection.ExecuteScalar<int>("PRAGMA user_version");
        if (version < 1 || version > Scripts.Length
            || connection.ExecuteScalar<string>("PRAGMA integrity_check") != "ok"
            || connection.ExecuteScalar<int>("SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name IN ('setting', 'category')") != 2)
            throw new InvalidDataException("Invalid studio backup.");
        token.ThrowIfCancellationRequested();
    }, token);

    public Task BackupAsync(string destination, CancellationToken token) => RunAsync(connection =>
    {
        var target = Path.GetFullPath(destination);
        using (File.Open(target, FileMode.CreateNew, FileAccess.Write)) { }
        try
        {
            using var backup = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = target,
                Pooling = false
            }.ToString());
            backup.Open();
            connection.BackupDatabase(backup);
            return true;
        }
        catch
        {
            File.Delete(target);
            throw;
        }
    }, token);
}
