using System.Data.Common;

namespace ApixPress.App.Data.Ado;

/// <summary>
/// 显式命名参数收集器:取代 Dapper 的匿名对象反射绑定,NativeAOT 下可用。
/// 用法:<c>new SqlParams().Add("@ProjectId", projectId).Add("@Id", id)</c>。
/// </summary>
public sealed class SqlParams
{
    private readonly List<(string Name, object? Value)> _items = [];

    /// <summary>追加一个命名参数;值支持 string/bool/int/long/DateTime 及其可空形式,null 落库为 NULL。</summary>
    public SqlParams Add(string name, object? value)
    {
        _items.Add((name, value));
        return this;
    }

    internal void Apply(DbCommand command)
    {
        foreach (var (name, value) in _items)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name.TrimStart('@');
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
    }
}
