using System.Data;
using Microsoft.Data.Sqlite;
using ApixPress.App.Data.Context;

namespace ApixPress.App.Tests;

public sealed class TestSqliteConnectionFactory : IDbConnectionFactory, IDisposable
{
    // 初始化会清理数据库同目录的同步快照，每个测试库必须独占目录。
    private readonly DirectoryInfo _dataDirectory = Directory.CreateTempSubdirectory("ApixPress-tests-");
    private readonly string _databasePath;
    private bool _disposed;

    public string DataDirectory => _dataDirectory.FullName;

    public TestSqliteConnectionFactory()
    {
        _databasePath = Path.Combine(DataDirectory, "ApixPress.db");
    }

    public IDbConnection CreateConnection()
    {
        return new SqliteConnection($"Data Source={_databasePath};Pooling=False;Foreign Keys=True");
    }

    public async Task InitializeAsync()
    {
        var migrationPath = Path.Combine(AppContext.BaseDirectory, "001_Initial.sql");
        var sql = await File.ReadAllTextAsync(migrationPath);

        await using var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False;Foreign Keys=True");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();

        // 测试库必须走与生产相同的迁移链，确保来源字段和索引与当前 schema 一致。
        new DatabaseInitializer(this).Initialize();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dataDirectory.Delete(recursive: true);
    }
}
