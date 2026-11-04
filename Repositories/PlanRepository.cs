using System.Data;
using System.Data.Common;
using System.Globalization;
using ONEERP.Platform.API.Models;

namespace ONEERP.Platform.API.Repositories;

public interface IPlanRepository
{
    Task<IEnumerable<Plan>> GetAllAsync(bool includeInactive = false);
    Task<IEnumerable<Plan>> GetPagedAsync(int pageNumber, int pageSize, string search);
    Task<int> CountAsync(string search);
    Task<int> CountActiveAsync();
    Task<Plan?> GetByIdAsync(int planId);
    Task<Plan?> GetByCodeAsync(string planCode);
    Task<string> GetNextCodeAsync();
    Task<bool> CountryCodeExistsAsync(string countryCode);
    Task<bool> CurrencyCodeExistsAsync(string currencyCode);
    Task<int> CountActiveAssignmentsAsync(int planId);
    Task<int> InsertAsync(Plan plan, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> UpdateAsync(Plan plan, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> SoftDeleteAsync(int planId, string? modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null);
}

public class PlanRepository : BaseRepository, IPlanRepository
{
    private const string LatestGeneratedNumberSql = @"
        SELECT ISNULL(MAX(TRY_CONVERT(int, SUBSTRING(PlanCode, 6, 45))), 0)
        FROM dbo.Plans
        WHERE PlanCode LIKE 'PLA--%';";

    private static string FormatCode(int number) => $"PLA--{number.ToString("D3", CultureInfo.InvariantCulture)}";

    public PlanRepository(IDbConnectionFactory factory, ISqlHelper sql) : base(factory, sql)
    {
    }

    public async Task<IEnumerable<Plan>> GetAllAsync(bool includeInactive = false)
    {
        using var connection = OpenPlatform();
        var sql = includeInactive
            ? "SELECT * FROM dbo.Plans WHERE IsDeleted = 0 ORDER BY PlanId DESC"
            : "SELECT * FROM dbo.Plans WHERE IsDeleted = 0 AND IsActive = 1 ORDER BY PlanId DESC";
        return await Sql.QueryAsync<Plan>(connection, sql);
    }

    public async Task<IEnumerable<Plan>> GetPagedAsync(int pageNumber, int pageSize, string search)
    {
        using var connection = OpenPlatform();
        var offset = (pageNumber - 1) * pageSize;
        const string sql = @"
            SELECT * FROM dbo.Plans
            WHERE IsDeleted = 0
              AND (@search = '' OR PlanName LIKE '%' + @search + '%' OR PlanCode LIKE '%' + @search + '%')
            ORDER BY PlanId DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY;";
        return await Sql.QueryAsync<Plan>(connection, sql, new { search, offset, pageSize });
    }

    public async Task<int> CountAsync(string search)
    {
        using var connection = OpenPlatform();
        const string sql = @"
            SELECT COUNT(1) FROM dbo.Plans
            WHERE IsDeleted = 0
              AND (@search = '' OR PlanName LIKE '%' + @search + '%' OR PlanCode LIKE '%' + @search + '%');";
        return await Sql.ExecuteScalarAsync<int>(connection, sql, new { search });
    }

    public async Task<int> CountActiveAsync()
    {
        using var connection = OpenPlatform();
        return await Sql.ExecuteScalarAsync<int>(connection, "SELECT COUNT(1) FROM dbo.Plans WHERE IsDeleted = 0 AND IsActive = 1");
    }

    public async Task<Plan?> GetByIdAsync(int planId)
    {
        using var connection = OpenPlatform();
        return await Sql.QuerySingleOrDefaultAsync<Plan>(
            connection, "SELECT * FROM dbo.Plans WHERE PlanId = @planId AND IsDeleted = 0", new { planId });
    }

    public async Task<Plan?> GetByCodeAsync(string planCode)
    {
        using var connection = OpenPlatform();
        return await Sql.QuerySingleOrDefaultAsync<Plan>(
            connection, "SELECT * FROM dbo.Plans WHERE PlanCode = @planCode AND IsDeleted = 0", new { planCode });
    }

    public async Task<string> GetNextCodeAsync()
    {
        using var connection = OpenPlatform();
        var latest = await Sql.ExecuteScalarAsync<int>(connection, LatestGeneratedNumberSql);
        return FormatCode(checked(latest + 1));
    }

    public async Task<bool> CountryCodeExistsAsync(string countryCode)
    {
        using var connection = OpenPlatform();
        return await Sql.ExecuteScalarAsync<int>(connection,
            "SELECT COUNT(1) FROM dbo.Countries WHERE UPPER(CountryCode) = UPPER(@countryCode) AND IsActive = 1",
            new { countryCode = countryCode.Trim() }) > 0;
    }

    public async Task<bool> CurrencyCodeExistsAsync(string currencyCode)
    {
        using var connection = OpenPlatform();
        return await Sql.ExecuteScalarAsync<int>(connection,
            "SELECT COUNT(1) FROM dbo.Currencies WHERE UPPER(CurrencyCode) = UPPER(@currencyCode) AND IsActive = 1",
            new { currencyCode = currencyCode.Trim() }) > 0;
    }

    public async Task<int> CountActiveAssignmentsAsync(int planId)
    {
        using var connection = OpenPlatform();
        const string sql = @"
            SELECT COUNT(1)
            FROM (
                SELECT TenantId FROM dbo.Tenants WHERE PlanId = @planId AND IsDeleted = 0 AND Status = 'Active'
                UNION
                SELECT TenantId FROM dbo.Subscriptions WHERE PlanId = @planId AND IsDeleted = 0 AND Status = 'Active'
            ) assignments;";
        return await Sql.ExecuteScalarAsync<int>(connection, sql, new { planId });
    }

    public async Task<int> InsertAsync(Plan plan, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? transaction?.Connection ?? OpenPlatform();
        var ownConnection = connection is null && transaction is null;
        var ownTransaction = transaction is null;
        IDbTransaction? tx = transaction;
        try
        {
            if (tx is null)
            {
                if (conn.State != ConnectionState.Open)
                {
                    if (conn is DbConnection dbConnection) await dbConnection.OpenAsync();
                    else conn.Open();
                }
                tx = conn.BeginTransaction();
            }

            const string lockSql = @"
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock
                    @Resource = N'ONEERP_PLAN_CODE',
                    @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction',
                    @LockTimeout = 10000;
                SELECT @result;";
            var lockResult = await Sql.ExecuteScalarAsync<int>(conn, lockSql, transaction: tx);
            if (lockResult < 0)
                throw new InvalidOperationException("Could not reserve the next plan code.");

            var latest = await Sql.ExecuteScalarAsync<int>(conn, LatestGeneratedNumberSql, transaction: tx);
            plan.PlanCode = FormatCode(checked(latest + 1));

            const string sql = @"
                INSERT INTO dbo.Plans (PlanCode, PlanName, [Description], CountryCode, CountryName, CurrencyCode, MonthlyPrice, AnnualPrice, MaxUsers, MaxCompanies, IsActive, CreatedBy, CreatedDate, ModifiedBy, ModifiedDate)
                VALUES (@PlanCode, @PlanName, @Description, @CountryCode, @CountryName, @CurrencyCode, @MonthlyPrice, @AnnualPrice, @MaxUsers, @MaxCompanies, @IsActive, @CreatedBy, SYSUTCDATETIME(), @ModifiedBy, SYSUTCDATETIME());
                SELECT CAST(SCOPE_IDENTITY() AS int);";
            var planId = await Sql.QuerySingleOrDefaultAsync<int>(conn, sql, plan, tx);
            if (ownTransaction) tx.Commit();
            return planId;
        }
        catch
        {
            if (ownTransaction) tx?.Rollback();
            throw;
        }
        finally
        {
            if (ownTransaction) tx?.Dispose();
            if (ownConnection) conn.Dispose();
        }
    }

    public async Task<bool> UpdateAsync(Plan plan, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenPlatform();
        var own = connection is null;
        try
        {
            const string sql = @"
                UPDATE dbo.Plans
                SET PlanCode = @PlanCode,
                    PlanName = @PlanName,
                    [Description] = @Description,
                    CountryCode = @CountryCode,
                    CountryName = @CountryName,
                    CurrencyCode = @CurrencyCode,
                    MonthlyPrice = @MonthlyPrice,
                    AnnualPrice = @AnnualPrice,
                    MaxUsers = @MaxUsers,
                    MaxCompanies = @MaxCompanies,
                    IsActive = @IsActive,
                    ModifiedBy = @ModifiedBy,
                    ModifiedDate = SYSUTCDATETIME()
                WHERE PlanId = @PlanId;";
            return await Sql.ExecuteAsync(conn, sql, plan, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> SoftDeleteAsync(int planId, string? modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenPlatform();
        var own = connection is null;
        try
        {
            const string sql = "UPDATE dbo.Plans SET IsDeleted = 1, ModifiedBy = @modifiedBy, ModifiedDate = SYSUTCDATETIME() WHERE PlanId = @planId;";
            return await Sql.ExecuteAsync(conn, sql, new { planId, modifiedBy }, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }
}
