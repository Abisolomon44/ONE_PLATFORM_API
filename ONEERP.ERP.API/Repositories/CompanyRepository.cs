using System.Data;
using ONEERP.ERP.API.Models;

namespace ONEERP.ERP.API.Repositories;

public interface ICompanyRepository
{
    Task<Company?> GetByIdAsync(int companyId);
    Task<Company?> GetByCodeAsync(string companyCode);
    Task<bool> CodeInUseAsync(string companyCode);
    Task<string> GetNextCodeAsync(string prefix = "COMP");
    Task<IEnumerable<Company>> GetAllAsync();
    /// <summary>Scope-aware paged query — scope filter and search are applied in SQL before pagination.</summary>
    Task<(IEnumerable<Company> Items, int Total)> GetPagedScopedAsync(int pageNumber, int pageSize, string search, IReadOnlyCollection<int>? allowedCompanyIds);
    Task<IEnumerable<Company>> GetPagedAsync(int pageNumber, int pageSize, string search);
    Task<int> CountAsync(string search);
    Task<int> InsertAsync(Company company, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> UpdateAsync(Company company, IDbConnection? connection = null, IDbTransaction? transaction = null);
    /// <summary>
    /// Optimistic-concurrency update: succeeds only when ConcurrencyVersion matches the
    /// row the caller read. Returns false when the row has a newer token (another writer).
    ///</summary>
    Task<bool> UpdateWithVersionAsync(Company company, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<bool> SoftDeleteAsync(int companyId, int modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null);
    Task<IEnumerable<Company>> GetAccessibleAsync(int userId, IReadOnlyCollection<int>? allowedCompanyIds);
}

public class CompanyRepository : TenantRepositoryBase, ICompanyRepository
{
    public CompanyRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<Company?> GetByIdAsync(int companyId)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Company>(connection,
            "SELECT * FROM dbo.Companies WHERE Id = @companyId AND IsDeleted = 0", new { companyId });
    }

    public async Task<Company?> GetByCodeAsync(string companyCode)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Company>(connection,
            "SELECT * FROM dbo.Companies WHERE CompanyCode = @companyCode AND IsDeleted = 0", new { companyCode });
    }

    public async Task<bool> CodeInUseAsync(string companyCode)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<bool>(connection,
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Companies WHERE CompanyCode = @companyCode) THEN 1 ELSE 0 END", new { companyCode });
    }

    public async Task<string> GetNextCodeAsync(string prefix = "COMP")
    {
        using var connection = OpenTenant();
        var next = await Sql.ExecuteScalarAsync<int>(connection,
            "SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(CompanyCode, LEN(@prefix) + 2, 10) AS INT)), 0) + 1 " +
            "FROM dbo.Companies WHERE CompanyCode LIKE @prefix + '-%'",
            new { prefix });
        return $"{prefix}-{next:D3}";
    }

    public async Task<IEnumerable<Company>> GetAllAsync()
    {
        using var connection = OpenTenant();
        return await Sql.QueryAsync<Company>(connection, "SELECT * FROM dbo.Companies WHERE IsDeleted = 0 ORDER BY CompanyName");
    }

    public async Task<IEnumerable<Company>> GetPagedAsync(int pageNumber, int pageSize, string search)
    {
        using var connection = OpenTenant();
        var offset = (pageNumber - 1) * pageSize;
        return await Sql.QueryAsync<Company>(connection, @"
            SELECT * FROM dbo.Companies
            WHERE IsDeleted = 0
              AND (@search = '' OR CompanyName LIKE '%' + @search + '%' OR CompanyCode LIKE '%' + @search + '%' OR ShortName LIKE '%' + @search + '%' OR Abbreviation LIKE '%' + @search + '%')
            ORDER BY Id DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY",
            new { search, offset, pageSize });
    }

    public async Task<(IEnumerable<Company> Items, int Total)> GetPagedScopedAsync(int pageNumber, int pageSize, string search, IReadOnlyCollection<int>? allowedCompanyIds)
    {
        using var connection = OpenTenant();
        var offset = (pageNumber - 1) * pageSize;

        const string searchClause = @"(@search = '' OR CompanyName LIKE '%' + @search + '%' OR CompanyCode LIKE '%' + @search + '%' OR ShortName LIKE '%' + @search + '%' OR Abbreviation LIKE '%' + @search + '%')";

        string where;
        object parameters;
        if (allowedCompanyIds is null)
        {
            where = $"IsDeleted = 0 AND {searchClause}";
            parameters = new { search };
        }
        else
        {
            // Scoped: IN-list filter applied in the WHERE clause, before OFFSET/FETCH.
            var ids = allowedCompanyIds.Count == 0 ? new[] { -1 } : allowedCompanyIds.ToArray();
            where = $"IsDeleted = 0 AND Id IN @ids AND {searchClause}";
            parameters = new { ids, search };
        }

        var total = await Sql.ExecuteScalarAsync<int>(connection,
            $"SELECT COUNT(1) FROM dbo.Companies WHERE {where}", parameters);

        var items = await Sql.QueryAsync<Company>(connection,
            $"SELECT * FROM dbo.Companies WHERE {where} ORDER BY Id DESC OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY",
            new DynamicLikeCompat(parameters, offset, pageSize));

        return (items, total);
    }

    /// <summary>Merges the base query parameters with paging parameters into one Dapper param object.</summary>
    private sealed class DynamicLikeCompat
    {
        public string? Search { get; }
        public int[] Ids { get; }
        public int Offset { get; }
        public int PageSize { get; }

        public DynamicLikeCompat(object src, int offset, int pageSize)
        {
            Offset = offset;
            PageSize = pageSize;
            var t = src.GetType();
            Search = t.GetProperty("search")?.GetValue(src) as string;
            var raw = t.GetProperty("ids")?.GetValue(src) as int[];
            Ids = raw ?? Array.Empty<int>();
        }
    }

    public async Task<int> CountAsync(string search)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteScalarAsync<int>(connection, @"
            SELECT COUNT(1) FROM dbo.Companies
            WHERE IsDeleted = 0
              AND (@search = '' OR CompanyName LIKE '%' + @search + '%' OR CompanyCode LIKE '%' + @search + '%' OR ShortName LIKE '%' + @search + '%' OR Abbreviation LIKE '%' + @search + '%')",
            new { search });
    }

    public async Task<int> InsertAsync(Company company, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                INSERT INTO dbo.Companies (EntityId, CompanyCode, CompanyName, ShortName, Abbreviation, BusinessTypeId, IndustryTypeId, BusinessCategoryId, CountryId,
                    GSTRegistrationTypeId, GSTNumber, PANNumber, TANNumber, CINNumber, RegistrationNumber,
                    CurrencyId, LanguageId, TimeZoneId, IsActive, IsBlocked, IsSetupCompleted, IsDeleted, LastLoginDate,
                    CompanyGroupId, BusinessUnitId, Website, Email, Phone, Mobile, LogoUrl, LogoData, DefaultFinancialYearId,
                    MultiBranchEnabled, MultiWarehouseEnabled, MultiCurrencyEnabled, DateFormat, TimeFormat, NumberFormat, FirstDayOfWeek,
                    DefaultWarehouseId, Theme, PrimaryColor, SecondaryColor, Remarks,
                    CreatedBy, CreatedDate, ModifiedBy, ModifiedDate)
                VALUES (@EntityId, @CompanyCode, @CompanyName, @ShortName, @Abbreviation, @BusinessTypeId, @IndustryTypeId, @BusinessCategoryId, @CountryId,
                    @GSTRegistrationTypeId, @GSTNumber, @PANNumber, @TANNumber, @CINNumber, @RegistrationNumber,
                    @CurrencyId, @LanguageId, @TimeZoneId, @IsActive, @IsBlocked, @IsSetupCompleted, @IsDeleted, @LastLoginDate,
                    @CompanyGroupId, @BusinessUnitId, @Website, @Email, @Phone, @Mobile, @LogoUrl, @LogoData, @DefaultFinancialYearId,
                    @MultiBranchEnabled, @MultiWarehouseEnabled, @MultiCurrencyEnabled, @DateFormat, @TimeFormat, @NumberFormat, @FirstDayOfWeek,
                    @DefaultWarehouseId, @Theme, @PrimaryColor, @SecondaryColor, @Remarks,
                    @CreatedBy, SYSUTCDATETIME(), @ModifiedBy, SYSUTCDATETIME());
                SELECT CAST(SCOPE_IDENTITY() AS int);";
            return await Sql.QuerySingleOrDefaultAsync<int>(conn, sql, company, transaction);
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> UpdateAsync(Company company, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                UPDATE dbo.Companies
                SET CompanyCode = @CompanyCode,
                    CompanyName = @CompanyName,
                    ShortName = @ShortName,
                    Abbreviation = @Abbreviation,
                    BusinessTypeId = @BusinessTypeId,
                    IndustryTypeId = @IndustryTypeId,
                    BusinessCategoryId = @BusinessCategoryId,
                    CountryId = @CountryId,
                    GSTRegistrationTypeId = @GSTRegistrationTypeId,
                    GSTNumber = @GSTNumber,
                    PANNumber = @PANNumber,
                    TANNumber = @TANNumber,
                    CINNumber = @CINNumber,
                    RegistrationNumber = @RegistrationNumber,
                    CurrencyId = @CurrencyId,
                    LanguageId = @LanguageId,
                    TimeZoneId = @TimeZoneId,
                    IsActive = @IsActive,
                    IsBlocked = @IsBlocked,
                    IsSetupCompleted = @IsSetupCompleted,
                    CompanyGroupId = @CompanyGroupId,
                    BusinessUnitId = @BusinessUnitId,
                    Website = @Website,
                    Email = @Email,
                    Phone = @Phone,
                    Mobile = @Mobile,
                    LogoUrl = @LogoUrl,
                    LogoData = @LogoData,
                    DefaultFinancialYearId = @DefaultFinancialYearId,
                    MultiBranchEnabled = @MultiBranchEnabled,
                    MultiWarehouseEnabled = @MultiWarehouseEnabled,
                    MultiCurrencyEnabled = @MultiCurrencyEnabled,
                    DateFormat = @DateFormat,
                    TimeFormat = @TimeFormat,
                    NumberFormat = @NumberFormat,
                    FirstDayOfWeek = @FirstDayOfWeek,
                    DefaultWarehouseId = @DefaultWarehouseId,
                    Theme = @Theme,
                    PrimaryColor = @PrimaryColor,
                    SecondaryColor = @SecondaryColor,
                    Remarks = @Remarks,
                    ModifiedBy = @ModifiedBy,
                    ModifiedDate = SYSUTCDATETIME()
                WHERE Id = @Id;";
            return await Sql.ExecuteAsync(conn, sql, company, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> UpdateWithVersionAsync(Company company, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = @"
                UPDATE dbo.Companies
                SET CompanyName = @CompanyName, ShortName = @ShortName, Abbreviation = @Abbreviation,
                    BusinessTypeId = @BusinessTypeId, IndustryTypeId = @IndustryTypeId, BusinessCategoryId = @BusinessCategoryId, CountryId = @CountryId,
                    GSTRegistrationTypeId = @GSTRegistrationTypeId, GSTNumber = @GSTNumber,
                    PANNumber = @PANNumber, TANNumber = @TANNumber, CINNumber = @CINNumber,
                    RegistrationNumber = @RegistrationNumber, CurrencyId = @CurrencyId,
                    LanguageId = @LanguageId, TimeZoneId = @TimeZoneId, IsActive = @IsActive, IsBlocked = @IsBlocked, IsSetupCompleted = COALESCE(@IsSetupCompleted, IsSetupCompleted),
                    CompanyGroupId = @CompanyGroupId, BusinessUnitId = @BusinessUnitId,
                    Website = @Website, Email = @Email, Phone = @Phone, Mobile = @Mobile, LogoUrl = @LogoUrl, LogoData = @LogoData,
                    DefaultFinancialYearId = @DefaultFinancialYearId,
                    MultiBranchEnabled = @MultiBranchEnabled, MultiWarehouseEnabled = @MultiWarehouseEnabled,
                    MultiCurrencyEnabled = @MultiCurrencyEnabled,
                    DateFormat = @DateFormat, TimeFormat = @TimeFormat, NumberFormat = @NumberFormat, FirstDayOfWeek = @FirstDayOfWeek,
                    DefaultWarehouseId = @DefaultWarehouseId,
                    Theme = @Theme, PrimaryColor = @PrimaryColor, SecondaryColor = @SecondaryColor, Remarks = @Remarks,
                    ModifiedBy = @ModifiedBy, ModifiedDate = SYSUTCDATETIME()
                OUTPUT inserted.ConcurrencyVersion
                WHERE Id = @Id AND ConcurrencyVersion = @ConcurrencyVersion;";
            // Output row present => matched; absent => stale token.
            var updated = await Sql.QueryFirstOrDefaultAsync<byte[]>(conn, sql, company, transaction);
            return updated is not null;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    public async Task<bool> SoftDeleteAsync(int companyId, int modifiedBy, IDbConnection? connection = null, IDbTransaction? transaction = null)
    {
        var conn = connection ?? OpenTenant();
        var own = connection is null;
        try
        {
            const string sql = "UPDATE dbo.Companies SET IsDeleted = 1, IsActive = 0, ModifiedBy = @modifiedBy, ModifiedDate = SYSUTCDATETIME() WHERE Id = @companyId;";
            return await Sql.ExecuteAsync(conn, sql, new { companyId, modifiedBy }, transaction) > 0;
        }
        finally
        {
            if (own) conn.Dispose();
        }
    }

    /// <summary>Companies accessible to the user: scope-filtered in SQL. Callers pass the resolved scope; the repository never widens it.</summary>
    public async Task<IEnumerable<Company>> GetAccessibleAsync(int userId, IReadOnlyCollection<int>? allowedCompanyIds)
    {
        using var connection = OpenTenant();
        if (allowedCompanyIds is null)
        {
            // Super admin (or unrestricted scope) — all active companies.
            return await Sql.QueryAsync<Company>(connection,
                "SELECT * FROM dbo.Companies WHERE IsDeleted = 0 AND IsActive = 1 ORDER BY CompanyName");
        }

        var ids = allowedCompanyIds.Count == 0 ? new[] { -1 } : allowedCompanyIds;
        return await Sql.QueryAsync<Company>(connection,
            "SELECT * FROM dbo.Companies WHERE IsDeleted = 0 AND IsActive = 1 AND Id IN @ids ORDER BY CompanyName",
            new { ids });
    }
}
