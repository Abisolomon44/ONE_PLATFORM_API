using System.Data;
using ONEERP.ERP.API.Models;

namespace ONEERP.ERP.API.Repositories;

public interface IStoreRepository
{
    Task<Store?> GetByIdAsync(int id);
    Task<Store?> GetByCodeAsync(int companyId, int? branchId, string storeCode);
    Task<bool> CodeInUseAsync(int companyId, int? branchId, string storeCode);
    Task<IEnumerable<Store>> GetPagedAsync(int companyId, int branchId, int pageNumber, int pageSize, string search);
    Task<int> CountAsync(int companyId, int branchId, string search);
    Task<IEnumerable<Store>> GetAllAsync(bool includeInactive);
    Task<IEnumerable<Store>> GetByBranchAsync(int branchId, bool includeInactive);
    Task<int> InsertAsync(Store store, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> UpdateAsync(Store store, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> SoftDeleteAsync(int id, int modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<string> GetNextStoreCodeAsync(int companyId, int? branchId);
}

public class StoreRepository : TenantRepositoryBase, IStoreRepository
{
    public StoreRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<Store?> GetByIdAsync(int id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Store>(connection,
            "SELECT * FROM dbo.Stores WHERE StoreId = @id AND IsDeleted = 0", new { id });
    }

    public async Task<Store?> GetByCodeAsync(int companyId, int? branchId, string storeCode)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Store>(connection,
            "SELECT * FROM dbo.Stores WHERE CompanyId = @companyId AND (@branchId IS NULL OR BranchId = @branchId) AND StoreCode = @storeCode AND IsDeleted = 0",
            new { companyId, branchId, storeCode });
    }

    public async Task<bool> CodeInUseAsync(int companyId, int? branchId, string storeCode)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<bool>(connection,
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Stores WHERE CompanyId = @companyId AND (@branchId IS NULL OR BranchId = @branchId) AND StoreCode = @storeCode) THEN 1 ELSE 0 END",
            new { companyId, branchId, storeCode });
    }

    public async Task<IEnumerable<Store>> GetPagedAsync(int companyId, int branchId, int pageNumber, int pageSize, string search)
    {
        using var connection = OpenTenant();
        var offset = (pageNumber - 1) * pageSize;
        return await Sql.QueryAsync<Store>(connection, @"
            SELECT * FROM dbo.Stores
            WHERE CompanyId = @companyId AND IsDeleted = 0
              AND (@branchId = 0 OR BranchId = @branchId)
              AND (@search = '' OR StoreName LIKE '%' + @search + '%' OR StoreCode LIKE '%' + @search + '%')
            ORDER BY StoreId DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY",
            new { companyId, branchId, search, offset, pageSize });
    }

    public async Task<int> CountAsync(int companyId, int branchId, string search)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<int>(connection, @"
            SELECT COUNT(1) FROM dbo.Stores
            WHERE CompanyId = @companyId AND IsDeleted = 0
              AND (@branchId = 0 OR BranchId = @branchId)
              AND (@search = '' OR StoreName LIKE '%' + @search + '%' OR StoreCode LIKE '%' + @search + '%')",
            new { companyId, branchId, search });
    }

public async Task<IEnumerable<Store>> GetAllAsync(bool includeInactive)
    {
        using var connection = OpenTenant();
        var sql = @"
            SELECT * FROM dbo.Stores
            WHERE IsDeleted = 0"
                  + (includeInactive ? "" : " AND IsActive = 1")
                  + @" ORDER BY StoreName;";
        return await Sql.QueryAsync<Store>(connection, sql);
    }

    public async Task<IEnumerable<Store>> GetByBranchAsync(int branchId, bool includeInactive)
    {
        using var connection = OpenTenant();
        var sql = @"
            SELECT * FROM dbo.Stores
            WHERE BranchId = @branchId AND IsDeleted = 0"
                  + (includeInactive ? "" : " AND IsActive = 1")
                  + @" ORDER BY StoreName;";
        return await Sql.QueryAsync<Store>(connection, sql, new { branchId });
    }

    public async Task<int> InsertAsync(Store store, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                INSERT INTO dbo.Stores (CompanyId, BranchId, StoreCode, StoreName, StoreType, Address, Phone, Email, IsActive, IsDeleted, CreatedBy, CreatedAt, UpdatedBy, UpdatedAt, EntityId)
                VALUES (@CompanyId, @BranchId, @StoreCode, @StoreName, @StoreType, @Address, @Phone, @Email, @IsActive, @IsDeleted, @CreatedBy, SYSUTCDATETIME(), @UpdatedBy, SYSUTCDATETIME(), @EntityId);
                SELECT CAST(SCOPE_IDENTITY() AS int);";
            return await Sql.QuerySingleOrDefaultAsync<int>(conn, sql, store, transaction);
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> UpdateAsync(Store store, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                UPDATE dbo.Stores
                SET BranchId = @BranchId, StoreCode = @StoreCode, StoreName = @StoreName, StoreType = @StoreType,
                    Address = @Address, Phone = @Phone, Email = @Email, IsActive = @IsActive, EntityId = @EntityId,
                    UpdatedBy = @UpdatedBy, UpdatedAt = SYSUTCDATETIME()
                WHERE StoreId = @StoreId;";
            return await Sql.ExecuteAsync(conn, sql, store, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> SoftDeleteAsync(int id, int modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = "UPDATE dbo.Stores SET IsDeleted = 1, IsActive = 0, UpdatedBy = @modifiedBy, UpdatedAt = SYSUTCDATETIME() WHERE StoreId = @id;";
            return await Sql.ExecuteAsync(conn, sql, new { id, modifiedBy }, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<string> GetNextStoreCodeAsync(int companyId, int? branchId)
    {
        using var connection = OpenTenant();
        var next = await Sql.QuerySingleOrDefaultAsync<int?>(connection,
            @"SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(StoreCode, 5, 10) AS INT)), 0) + 1
              FROM dbo.Stores
              WHERE CompanyId = @companyId AND (@branchId IS NULL OR BranchId = @branchId) AND IsDeleted = 0 AND StoreCode LIKE 'STR-%'",
            new { companyId, branchId });
return $"STR-{next:D3}";
    }
}

public interface ICounterRepository
{
    Task<Counter?> GetByIdAsync(int id);
    Task<Counter?> GetByCodeAsync(int storeId, string counterCode);
    Task<bool> CodeInUseAsync(int storeId, string counterCode);
    Task<IEnumerable<Counter>> GetByStoreAsync(int storeId, bool includeInactive);
    Task<IEnumerable<Counter>> GetPagedAsync(int storeId, int pageNumber, int pageSize, string search);
    Task<int> CountAsync(int storeId, string search);
    Task<IEnumerable<Counter>> GetAllAsync(bool includeInactive);
    Task<int> InsertAsync(Counter counter, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> UpdateAsync(Counter counter, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> SoftDeleteAsync(int id, int modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<string> GetNextCounterCodeAsync(int storeId);
}

public class CounterRepository : TenantRepositoryBase, ICounterRepository
{
    public CounterRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<Counter?> GetByIdAsync(int id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Counter>(connection,
            "SELECT * FROM dbo.Counters WHERE CounterId = @id AND IsDeleted = 0", new { id });
    }

    public async Task<Counter?> GetByCodeAsync(int storeId, string counterCode)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Counter>(connection,
            "SELECT * FROM dbo.Counters WHERE StoreId = @storeId AND CounterCode = @counterCode AND IsDeleted = 0",
            new { storeId, counterCode });
    }

    public async Task<bool> CodeInUseAsync(int storeId, string counterCode)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<bool>(connection,
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Counters WHERE StoreId = @storeId AND CounterCode = @counterCode) THEN 1 ELSE 0 END",
            new { storeId, counterCode });
    }

    public async Task<IEnumerable<Counter>> GetByStoreAsync(int storeId, bool includeInactive)
    {
        using var connection = OpenTenant();
        var sql = @"
            SELECT * FROM dbo.Counters
            WHERE StoreId = @storeId AND IsDeleted = 0"
                  + (includeInactive ? "" : " AND IsActive = 1")
                  + @" ORDER BY CounterName;";
        return await Sql.QueryAsync<Counter>(connection, sql, new { storeId });
    }

    public async Task<IEnumerable<Counter>> GetPagedAsync(int storeId, int pageNumber, int pageSize, string search)
    {
        using var connection = OpenTenant();
        var offset = (pageNumber - 1) * pageSize;
        return await Sql.QueryAsync<Counter>(connection, @"
            SELECT * FROM dbo.Counters
            WHERE IsDeleted = 0
              AND (@storeId = 0 OR StoreId = @storeId)
              AND (@search = '' OR CounterName LIKE '%' + @search + '%' OR CounterCode LIKE '%' + @search + '%')
            ORDER BY CounterId DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY",
            new { storeId, search, offset, pageSize });
    }

    public async Task<int> CountAsync(int storeId, string search)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<int>(connection, @"
            SELECT COUNT(1) FROM dbo.Counters
            WHERE IsDeleted = 0
              AND (@storeId = 0 OR StoreId = @storeId)
              AND (@search = '' OR CounterName LIKE '%' + @search + '%' OR CounterCode LIKE '%' + @search + '%')",
            new { storeId, search });
    }

    public async Task<IEnumerable<Counter>> GetAllAsync(bool includeInactive)
    {
        using var connection = OpenTenant();
        var sql = @"
            SELECT * FROM dbo.Counters
            WHERE IsDeleted = 0"
                  + (includeInactive ? "" : " AND IsActive = 1")
                  + @" ORDER BY CounterName;";
        return await Sql.QueryAsync<Counter>(connection, sql);
    }

    public async Task<int> InsertAsync(Counter counter, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                INSERT INTO dbo.Counters (StoreId, CounterCode, CounterName, IsActive, IsDeleted, CreatedBy, CreatedAt, UpdatedBy, UpdatedAt)
                VALUES (@StoreId, @CounterCode, @CounterName, @IsActive, @IsDeleted, @CreatedBy, SYSUTCDATETIME(), @UpdatedBy, SYSUTCDATETIME());
                SELECT CAST(SCOPE_IDENTITY() AS int);";
            return await Sql.QuerySingleOrDefaultAsync<int>(conn, sql, counter, transaction);
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> UpdateAsync(Counter counter, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                UPDATE dbo.Counters
                SET CounterCode = @CounterCode, CounterName = @CounterName, IsActive = @IsActive,
                    UpdatedBy = @UpdatedBy, UpdatedAt = SYSUTCDATETIME()
                WHERE CounterId = @CounterId;";
            return await Sql.ExecuteAsync(conn, sql, counter, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> SoftDeleteAsync(int id, int modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = "UPDATE dbo.Counters SET IsDeleted = 1, IsActive = 0, UpdatedBy = @modifiedBy, UpdatedAt = SYSUTCDATETIME() WHERE CounterId = @id;";
            return await Sql.ExecuteAsync(conn, sql, new { id, modifiedBy }, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<string> GetNextCounterCodeAsync(int storeId)
    {
        using var connection = OpenTenant();
        var next = await Sql.QuerySingleOrDefaultAsync<int?>(connection,
            @"SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(CounterCode, 5, 10) AS INT)), 0) + 1
              FROM dbo.Counters
              WHERE StoreId = @storeId AND IsDeleted = 0 AND CounterCode LIKE 'CNT-%'",
            new { storeId });
        return $"CNT-{next:D3}";
    }
}

public interface IPOSSessionRepository
    {
        Task<POSSession?> GetByIdAsync(long id);
        Task<POSSession?> GetByNumberAsync(string sessionNumber);
        Task<IEnumerable<POSSession>> GetPagedAsync(int companyId, int branchId, int storeId, int status, int pageNumber, int pageSize, string search);
        Task<int> CountAsync(int companyId, int branchId, int storeId, int status, string search);
        Task<long> InsertAsync(POSSession session, IDbConnection? connection = null, IDbTransaction? transaction = null);
        Task<bool> UpdateAsync(POSSession session, byte[]? expectedVersion, IDbConnection? connection = null, IDbTransaction? transaction = null);
        Task<bool> SoftDeleteAsync(long id, int updatedBy, IDbConnection? connection = null, IDbTransaction? transaction = null);
        Task<IEnumerable<POSSession>> GetActiveByCounterAsync(int counterId);
        Task<string> GetNextSessionNumberAsync(DateTime onDate);
        Task<decimal> GetExpectedClosingCashAsync(long sessionId);
    }

public class POSSessionRepository : TenantRepositoryBase, IPOSSessionRepository
{
    public POSSessionRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<POSSession?> GetByIdAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<POSSession>(connection,
            "SELECT * FROM dbo.POSSessions WHERE POSSessionId = @id", new { id });
    }

    public async Task<POSSession?> GetByNumberAsync(string sessionNumber)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<POSSession>(connection,
            "SELECT * FROM dbo.POSSessions WHERE SessionNumber = @sessionNumber", new { sessionNumber });
    }

    public async Task<IEnumerable<POSSession>> GetPagedAsync(int companyId, int branchId, int storeId, int status, int pageNumber, int pageSize, string search)
    {
        using var connection = OpenTenant();
        var offset = (pageNumber - 1) * pageSize;
        return await Sql.QueryAsync<POSSession>(connection, @"
            SELECT * FROM dbo.POSSessions
            WHERE CompanyId = @companyId
              AND (@branchId = 0 OR BranchId = @branchId)
              AND (@storeId = 0 OR StoreId = @storeId)
              AND (@status = 0 OR Status = @status)
              AND (@search = '' OR SessionNumber LIKE '%' + @search + '%' OR StoreName LIKE '%' + @search + '%' OR OperatorNameSnapshot LIKE '%' + @search + '%')
            ORDER BY POSSessionId DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY",
            new { companyId, branchId, storeId, status, search, offset, pageSize });
    }

    public async Task<int> CountAsync(int companyId, int branchId, int storeId, int status, string search)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<int>(connection, @"
            SELECT COUNT(1) FROM dbo.POSSessions
            WHERE CompanyId = @companyId
              AND (@branchId = 0 OR BranchId = @branchId)
              AND (@storeId = 0 OR StoreId = @storeId)
              AND (@status = 0 OR Status = @status)
              AND (@search = '' OR SessionNumber LIKE '%' + @search + '%' OR StoreName LIKE '%' + @search + '%' OR OperatorNameSnapshot LIKE '%' + @search + '%')",
            new { companyId, branchId, storeId, status, search });
    }

    public async Task<long> InsertAsync(POSSession session, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                INSERT INTO dbo.POSSessions (CompanyId, CompanyName, BranchId, BranchName, StoreId, StoreName, CounterId, CounterName, CounterAssignmentId, OperatorId, OperatorNameSnapshot, SessionNumber, OpeningCash, ExpectedClosingCash, ActualClosingCash, CashDifference, OpenedAt, OpenedBy, ClosedAt, ClosedBy, ClosingRemarks, Status, CreatedBy, CreatedAt, UpdatedBy, UpdatedAt)
                VALUES (@CompanyId, @CompanyName, @BranchId, @BranchName, @StoreId, @StoreName, @CounterId, @CounterName, @CounterAssignmentId, @OperatorId, @OperatorNameSnapshot, @SessionNumber, @OpeningCash, @ExpectedClosingCash, @ActualClosingCash, @CashDifference, @OpenedAt, @OpenedBy, @ClosedAt, @ClosedBy, @ClosingRemarks, @Status, @CreatedBy, SYSUTCDATETIME(), @UpdatedBy, SYSUTCDATETIME());
                SELECT CAST(SCOPE_IDENTITY() AS bigint);";
            return await Sql.QuerySingleOrDefaultAsync<long>(conn, sql, session, transaction);
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> UpdateAsync(POSSession session, byte[]? expectedVersion, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            // Optimistic concurrency: when the caller supplies a Version token the
            // row must still carry it, otherwise another user already saved.
            const string sql = @"
                UPDATE dbo.POSSessions
                SET ExpectedClosingCash = @ExpectedClosingCash, ActualClosingCash = @ActualClosingCash,
                    CashDifference = @CashDifference, ClosedAt = @ClosedAt, ClosedBy = @ClosedBy,
                    ClosingRemarks = @ClosingRemarks, Status = @Status,
                    UpdatedBy = @UpdatedBy, UpdatedAt = SYSUTCDATETIME()
                WHERE POSSessionId = @POSSessionId
                  AND (@expectedVersion IS NULL OR Version = @expectedVersion);";
            return await Sql.ExecuteAsync(conn, sql,
                new { session.POSSessionId, session.ExpectedClosingCash, session.ActualClosingCash,
                      session.CashDifference, session.ClosedAt, session.ClosedBy, session.ClosingRemarks,
                      session.Status, session.UpdatedBy, expectedVersion },
                transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> SoftDeleteAsync(long id, int updatedBy, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = "UPDATE dbo.POSSessions SET Status = 3, UpdatedBy = @updatedBy, UpdatedAt = SYSUTCDATETIME() WHERE POSSessionId = @id;";
            return await Sql.ExecuteAsync(conn, sql, new { id, updatedBy }, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<IEnumerable<POSSession>> GetActiveByCounterAsync(int counterId)
    {
        using var connection = OpenTenant();
        return await Sql.QueryAsync<POSSession>(connection,
            "SELECT * FROM dbo.POSSessions WHERE CounterId = @counterId AND Status = 1 ORDER BY OpenedAt DESC",
            new { counterId });
    }

    /// <summary>
    /// Session numbers are sequential per tenant per day: POS-20260927-001.
    /// POSSessions.SessionNumber has a tenant-wide unique index, so allocation
    /// must consider every company in the tenant. Parse the complete numeric
    /// suffix so both existing three-digit values and values above 999 count.
    /// </summary>
    public async Task<string> GetNextSessionNumberAsync(DateTime onDate)
    {
        using var connection = OpenTenant();
        var prefix = $"POS-{onDate:yyyyMMdd}-";
        var next = await Sql.ExecuteScalarAsync<int>(connection, @"
            SELECT ISNULL(MAX(TRY_CONVERT(INT, SUBSTRING(SessionNumber, LEN(@prefix) + 1, 20))), 0) + 1
            FROM dbo.POSSessions
            WHERE SessionNumber LIKE @prefix + '%'
              AND TRY_CONVERT(INT, SUBSTRING(SessionNumber, LEN(@prefix) + 1, 20)) IS NOT NULL",
            new { prefix });
        return $"{prefix}{next:D3}";
    }

    /// <summary>
    /// Expected closing cash = opening float + cash movements taken during the
    /// session. Sales invoices carry POSSessionId, so this is an exact link -
    /// no date-window guessing. Cash movements are the cash payments allocated
    /// to those invoices, net of cash refunds. Sales totals are never duplicated
    /// into the session; they are read from the existing invoice/payment tables.
    /// </summary>
    public async Task<decimal> GetExpectedClosingCashAsync(long sessionId)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<decimal>(connection, @"
            SELECT ISNULL(s.OpeningCash, 0)
                 + ISNULL((
                     SELECT SUM(
                         CASE WHEN pt.Code = 'PAYTYPE-004' THEN -p.Amount ELSE p.Amount END)
                     FROM dbo.Payment p
                     INNER JOIN dbo.PaymentMethod pm ON pm.PaymentMethodId = p.PaymentMethodID
                     LEFT JOIN dbo.PaymentType pt ON pt.PaymentTypeId = p.PaymentTypeID
                     INNER JOIN dbo.SalesInvoice si ON si.SalesInvoiceId = p.ReferenceId
                     WHERE si.POSSessionId = @sessionId
                       AND p.ReferenceType = 'SALES'
                       AND pm.IsCash = 1
                   ), 0)
            FROM dbo.POSSessions s
            WHERE s.POSSessionId = @sessionId",
            new { sessionId });
    }
}
