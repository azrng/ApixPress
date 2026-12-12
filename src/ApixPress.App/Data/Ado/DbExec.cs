using System.Data;
using System.Data.Common;

namespace ApixPress.App.Data.Ado;

/// <summary>
/// 无反射 ADO 执行助手:手写 SQL + 显式行映射函数,取代 Dapper（其行映射依赖 Reflection.Emit,NativeAOT 禁用）。
/// 语义对齐原 Dapper 用法:每方法自开连接(调用方 using 连接)、参数为 <see cref="SqlParams"/>、事务可选。
/// </summary>
public static class DbExec
{
    /// <summary>执行非查询语句,返回受影响行数。</summary>
    public static async Task<int> ExecuteAsync(
        this IDbConnection connection,
        string sql,
        SqlParams? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        await using var command = await CreateCommandAsync(connection, sql, parameters, transaction, cancellationToken);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>同步执行非查询语句(迁移期建库/迁移脚本用)。</summary>
    public static void Execute(this IDbConnection connection, string sql)
    {
        using var command = CreateCommand(connection, sql, null, null);
        command.ExecuteNonQuery();
    }

    /// <summary>同一语句绑定多组参数逐行执行，计划只准备一次，返回累计受影响行数。</summary>
    public static async Task<int> ExecuteBatchAsync(
        this IDbConnection connection,
        string sql,
        IReadOnlyList<SqlParams> rows,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        if (rows.Count == 0)
        {
            return 0;
        }

        await using var command = await CreateCommandAsync(connection, sql, null, transaction, cancellationToken);
        command.Prepare();
        var affected = 0;
        foreach (var row in rows)
        {
            command.Parameters.Clear();
            row.Apply(command);
            affected += await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return affected;
    }

    /// <summary>查询全部行,逐行经 <paramref name="mapper"/> 映射。</summary>
    public static async Task<List<T>> QueryAsync<T>(
        this IDbConnection connection,
        string sql,
        Func<DbDataReader, T> mapper,
        SqlParams? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        await using var command = await CreateCommandAsync(connection, sql, parameters, transaction, cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var list = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(mapper(reader));
        }

        return list;
    }

    /// <summary>同步查询全部行(迁移期建库脚本用)。</summary>
    public static List<T> Query<T>(this IDbConnection connection, string sql, Func<DbDataReader, T> mapper)
    {
        using var command = CreateCommand(connection, sql, null, null);
        using var reader = command.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            list.Add(mapper(reader));
        }

        return list;
    }

    /// <summary>取首行映射,无行返回 null;超过一行抛错(对齐 Dapper QuerySingleOrDefault)。</summary>
    public static async Task<T?> QuerySingleOrDefaultAsync<T>(
        this IDbConnection connection,
        string sql,
        Func<DbDataReader, T> mapper,
        SqlParams? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where T : class
    {
        await using var command = await CreateCommandAsync(connection, sql, parameters, transaction, cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var result = mapper(reader);
        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("查询返回了多于一行的数据,但仅期望单行结果。");
        }

        return result;
    }

    /// <summary>取首行映射,无行返回 null,多余行忽略。</summary>
    public static async Task<T?> QueryFirstOrDefaultAsync<T>(
        this IDbConnection connection,
        string sql,
        Func<DbDataReader, T> mapper,
        SqlParams? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where T : class
    {
        await using var command = await CreateCommandAsync(connection, sql, parameters, transaction, cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? mapper(reader) : null;
    }

    /// <summary>执行标量查询;无值返回 default。支持 long/int/string 及可空形式。</summary>
    public static async Task<T?> ExecuteScalarAsync<T>(
        this IDbConnection connection,
        string sql,
        SqlParams? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        await using var command = await CreateCommandAsync(connection, sql, parameters, transaction, cancellationToken);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return ConvertScalar<T>(value);
    }

    /// <summary>同步标量查询(迁移期建库脚本用)。</summary>
    public static T? SelectScalar<T>(this IDbConnection connection, string sql)
        => SelectScalar<T>(connection, sql, null);

    /// <summary>同步标量查询,带命名参数(迁移期建库脚本用)。</summary>
    public static T? SelectScalar<T>(this IDbConnection connection, string sql, SqlParams? parameters)
    {
        using var command = CreateCommand(connection, sql, parameters, null);
        return ConvertScalar<T>(command.ExecuteScalar());
    }

    /// <summary>同步执行非查询语句,带命名参数(迁移期建库脚本用)。</summary>
    public static void Execute(this IDbConnection connection, string sql, SqlParams parameters)
    {
        using var command = CreateCommand(connection, sql, parameters, null);
        command.ExecuteNonQuery();
    }

    /// <summary>同步执行非查询语句,带事务(迁移期建库脚本用)。</summary>
    public static void Execute(this IDbConnection connection, string sql, SqlParams? parameters, IDbTransaction transaction)
    {
        using var command = CreateCommand(connection, sql, parameters, transaction);
        command.ExecuteNonQuery();
    }

    private static T? ConvertScalar<T>(object? value)
    {
        if (value is null or DBNull)
        {
            return default;
        }

        if (value is T typed)
        {
            return typed;
        }

        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return (T?)Convert.ChangeType(value, target);
    }

    private static async Task<DbCommand> CreateCommandAsync(
        IDbConnection connection,
        string sql,
        SqlParams? parameters,
        IDbTransaction? transaction,
        CancellationToken cancellationToken)
    {
        if (connection is not DbConnection dbConnection)
        {
            throw new NotSupportedException($"仅支持 {nameof(DbConnection)} 连接,当前为 {connection.GetType().Name}。");
        }

        await dbConnection.OpenAsync(cancellationToken);
        return CreateCommand(dbConnection, sql, parameters, transaction);
    }

    private static DbCommand CreateCommand(IDbConnection connection, string sql, SqlParams? parameters, IDbTransaction? transaction)
    {
        if (connection is not DbConnection dbConnection)
        {
            throw new NotSupportedException($"仅支持 {nameof(DbConnection)} 连接,当前为 {connection.GetType().Name}。");
        }

        dbConnection.Open();
        var command = dbConnection.CreateCommand();
        command.CommandText = sql;
        if (transaction is not null)
        {
            command.Transaction = (DbTransaction)transaction;
        }

        parameters?.Apply(command);
        return command;
    }
}
