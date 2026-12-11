using System.Data;
using ONEERP.ERP.API.Data;
using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Services;

/// <summary>Shared guard for soft deletes: a record cannot be removed while an active child row references it.</summary>
public interface IReferenceIntegrityGuard
{
    Task EnsureNotReferencedAsync(string tableName, string keyColumn, object keyValue, string displayName);
}

public sealed class ReferenceIntegrityGuard(ISqlHelper sql, TenantAccessor accessor) : IReferenceIntegrityGuard
{
    private sealed class ForeignKeyReference
    {
        public string ChildSchema { get; set; } = "dbo";
        public string ChildTable { get; set; } = string.Empty;
        public string ChildColumn { get; set; } = string.Empty;
    }

    public async Task EnsureNotReferencedAsync(string tableName, string keyColumn, object keyValue, string displayName)
    {
        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(keyColumn))
            throw new ArgumentException("A table and key column are required.");

        using var connection = accessor.OpenTenantConnection();
        var references = await sql.QueryAsync<ForeignKeyReference>(connection, @"
            SELECT OBJECT_SCHEMA_NAME(fkc.parent_object_id) AS ChildSchema,
                   OBJECT_NAME(fkc.parent_object_id) AS ChildTable,
                   pc.name AS ChildColumn
            FROM sys.foreign_key_columns fkc
            INNER JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
            INNER JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
            WHERE OBJECT_SCHEMA_NAME(fkc.referenced_object_id) = 'dbo'
              AND OBJECT_NAME(fkc.referenced_object_id) = @tableName
              AND rc.name = @keyColumn;", new { tableName, keyColumn });

        foreach (var reference in references)
        {
            var childTable = $"[{reference.ChildSchema.Replace("]", "]]", StringComparison.Ordinal)}].[{reference.ChildTable.Replace("]", "]]", StringComparison.Ordinal)}]";
            var childColumn = $"[{reference.ChildColumn.Replace("]", "]]", StringComparison.Ordinal)}]";
            var hasIsDeleted = await sql.ExecuteScalarAsync<int>(connection, @"
                SELECT COUNT(1) FROM sys.columns
                WHERE object_id = OBJECT_ID(@qualifiedTable) AND name = 'IsDeleted';", new { qualifiedTable = $"{reference.ChildSchema}.{reference.ChildTable}" }) > 0;
            var activeClause = hasIsDeleted ? " AND IsDeleted = 0" : string.Empty;
            var count = await sql.ExecuteScalarAsync<int>(connection,
                $"SELECT COUNT(1) FROM {childTable} WHERE {childColumn} = @keyValue{activeClause};", new { keyValue });
            if (count > 0)
                throw new DomainException($"Cannot delete {displayName}; it is used by {count} active record(s) in {reference.ChildTable}.", 409);
        }
    }
}
