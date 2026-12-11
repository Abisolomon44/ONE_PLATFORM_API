using System.Data;
using System.Runtime.CompilerServices;
using Dapper;

namespace ONEERP.ERP.API.Data;

/// <summary>
/// Maps SQL Server DATE/DATETIME columns to <see cref="DateOnly"/> (and back) for Dapper.
/// SQL Server always returns date values as <see cref="DateTime"/>, which Dapper cannot
/// unbox into <see cref="DateOnly"/> without this handler: without it, queries selecting
/// DateOnly-typed properties throw InvalidCastException.
/// </summary>
public sealed class DateOnlyTypeHandler : SqlMapper.TypeHandler<DateOnly>
{
    public override DateOnly Parse(object value) => value switch
    {
        null => default,
        DateOnly d => d,
        DateTime dt => DateOnly.FromDateTime(dt),
        _ => DateOnly.Parse(value.ToString()!),
    };

    public override void SetValue(IDbDataParameter parameter, DateOnly value)
    {
        parameter.DbType = DbType.Date;
        parameter.Value = value.ToDateTime(new TimeOnly(0, 0));
    }
}

internal static class DateOnlyTypeHandlerRegistration
{
    // Runs once when the assembly loads, so the handler is registered whether
    // the mapping is used from the running API or from the test host.
    [ModuleInitializer]
    internal static void Register() => SqlMapper.AddTypeHandler(new DateOnlyTypeHandler());
}
