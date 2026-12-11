using System.Data;
using System.Text.RegularExpressions;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Services;

public interface INumberSeriesService
{
    Task<PaginatedResult<NumberSeriesResponseDto>> ListAsync(NumberSeriesListQueryDto query);
    Task<NumberSeriesResponseDto?> GetAsync(long id);
    Task<IReadOnlyList<NumberSeriesDocumentTypeDto>> DocumentTypesAsync();
    Task<NumberSeriesPreviewResponseDto> PreviewAsync(string type, long companyId, long? branchId, long? financialYearId, DateTime date);
    Task<NumberSeriesResponseDto> CreateAsync(NumberSeriesCreateRequestDto request);
    Task<NumberSeriesResponseDto> UpdateAsync(long id, NumberSeriesUpdateRequestDto request);
    Task<string> AllocateAsync(IDbConnection connection, IDbTransaction transaction, long companyId, string type, long? branchId, long? financialYearId, DateTime date);
}

public sealed class NumberSeriesService : INumberSeriesService
{
    private static readonly (string Type, string Name, string Prefix)[] Types =
    { ("SALES_INVOICE", "Sales Invoice", "SIN"), ("PURCHASE", "Purchase", "PUR"), ("SALES_RETURN", "Sales Return", "SRT"), ("PURCHASE_RETURN", "Purchase Return", "PRT"), ("PAYMENT", "Payment", "PAY"), ("STOCK_ADJUSTMENT", "Stock Adjustment", "ADJ"), ("STOCK_TRANSFER", "Stock Transfer", "TRF"), ("PURCHASE_ORDER", "Purchase Order", "PO"), ("GOODS_RECEIPT", "Goods Receipt", "GRN") };
    private readonly ISqlHelper _sql; private readonly TenantAccessor _accessor; private readonly IAuditService _audit; private readonly ICurrentUser _user;
    public NumberSeriesService(ISqlHelper sql, TenantAccessor accessor, IAuditService audit, ICurrentUser user) { _sql = sql; _accessor = accessor; _audit = audit; _user = user; }
    private static string Clean(string value, string name) { if (string.IsNullOrWhiteSpace(value) || value.Length > 20 || !Regex.IsMatch(value, "^[A-Za-z0-9./_-]*$")) throw new DomainException($"{name} contains invalid characters."); return value; }
    private static (string Name,string Prefix) Definition(string type) => Types.FirstOrDefault(x => x.Type.Equals(type, StringComparison.OrdinalIgnoreCase)) is var x && x != default ? (x.Name,x.Prefix) : throw new DomainException($"Unsupported document type '{type}'.");
    private static string Format(string prefix, string suffix, long n, int padding) => $"{prefix}{n.ToString($"D{padding}")}{suffix}";
    public Task<IReadOnlyList<NumberSeriesDocumentTypeDto>> DocumentTypesAsync() => Task.FromResult<IReadOnlyList<NumberSeriesDocumentTypeDto>>(Types.Select(x => new NumberSeriesDocumentTypeDto(x.Type,x.Name,x.Prefix,5,"YEAR")).ToList());
    public async Task<string> AllocateAsync(IDbConnection c, IDbTransaction tx, long companyId, string type, long? branchId, long? fy, DateTime date)
    {
        var def = Definition(type); var scope = branchId.HasValue ? "BRANCH" : "COMPANY"; var period = "ALL";
        var s = await _sql.QuerySingleOrDefaultAsync<dynamic>(c, "SELECT TOP 1 * FROM dbo.DocumentNumberSeries WHERE CompanyId=@companyId AND DocumentType=@type AND ScopeLevel=@scope AND ((BranchId=@branchId) OR (BranchId IS NULL AND @branchId IS NULL)) AND ((FinancialYearId=@fy) OR (FinancialYearId IS NULL AND @fy IS NULL)) AND IsActive=1", new { companyId, type, scope, branchId, fy }, tx) ?? await _sql.QuerySingleOrDefaultAsync<dynamic>(c, "SELECT TOP 1 * FROM dbo.DocumentNumberSeries WHERE CompanyId=@companyId AND DocumentType=@type AND ScopeLevel='COMPANY' AND BranchId IS NULL AND IsActive=1", new { companyId, type }, tx);
        if (s is null) throw new DomainException($"No active number series configured for {type}.");
        var n = await _sql.ExecuteScalarAsync<long>(c, "IF NOT EXISTS (SELECT 1 FROM dbo.DocumentSequence WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId=@companyId AND DocumentType=@type AND ((BranchId=@branchId) OR (BranchId IS NULL AND @branchId IS NULL)) AND ((FinancialYearId=@fy) OR (FinancialYearId IS NULL AND @fy IS NULL)) AND PeriodKey=@period) INSERT dbo.DocumentSequence(CompanyId,DocumentType,BranchId,FinancialYearId,PeriodKey,LastNumber) VALUES(@companyId,@type,@branchId,@fy,@period,0); UPDATE dbo.DocumentSequence WITH (UPDLOCK,HOLDLOCK) SET LastNumber=LastNumber+1 OUTPUT INSERTED.LastNumber WHERE CompanyId=@companyId AND DocumentType=@type AND ((BranchId=@branchId) OR (BranchId IS NULL AND @branchId IS NULL)) AND ((FinancialYearId=@fy) OR (FinancialYearId IS NULL AND @fy IS NULL)) AND PeriodKey=@period;", new { companyId, type, branchId, fy, period }, tx);
        return Format((string)s.Prefix, (string)s.Suffix, n == 1 ? (long)s.StartingNumber : n + (long)s.StartingNumber - 1, (int)s.Padding);
    }
    public async Task<PaginatedResult<NumberSeriesResponseDto>> ListAsync(NumberSeriesListQueryDto q) { using var c=_accessor.OpenTenantConnection(); var rows=await _sql.QueryAsync<NumberSeriesResponseDto>(c,"SELECT DocumentNumberSeriesId AS Id,CompanyId,DocumentType,ScopeLevel,BranchId,FinancialYearId,Prefix,Suffix,StartingNumber,Padding,ResetFrequency,IsActive,NULL AS CurrentCounter,NULL AS NextPreview,CAST(0 AS bit) AS IsLocked,CreatedAt,CreatedBy,ModifiedAt,ModifiedBy FROM dbo.DocumentNumberSeries WHERE (@company IS NULL OR CompanyId=@company) AND (@type IS NULL OR DocumentType=@type) ORDER BY DocumentNumberSeriesId DESC OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY",new {company=q.CompanyId,type=q.DocumentType,offset=(q.Page-1)*q.PageSize,size=q.PageSize}); var total=await _sql.QuerySingleOrDefaultAsync<int>(c,"SELECT COUNT(*) FROM dbo.DocumentNumberSeries WHERE (@company IS NULL OR CompanyId=@company) AND (@type IS NULL OR DocumentType=@type)",new {company=q.CompanyId,type=q.DocumentType}); return new PaginatedResult<NumberSeriesResponseDto>{Items=rows.ToList(),TotalCount=total,PageNumber=q.Page,PageSize=q.PageSize}; }
    public async Task<NumberSeriesResponseDto?> GetAsync(long id) { using var c=_accessor.OpenTenantConnection(); return await _sql.QuerySingleOrDefaultAsync<NumberSeriesResponseDto>(c,"SELECT DocumentNumberSeriesId AS Id,CompanyId,DocumentType,ScopeLevel,BranchId,FinancialYearId,Prefix,Suffix,StartingNumber,Padding,ResetFrequency,IsActive,NULL AS CurrentCounter,NULL AS NextPreview,CAST(0 AS bit) AS IsLocked,CreatedAt,CreatedBy,ModifiedAt,ModifiedBy FROM dbo.DocumentNumberSeries WHERE DocumentNumberSeriesId=@id",new{id}); }
    public async Task<NumberSeriesPreviewResponseDto> PreviewAsync(string type,long companyId,long? branchId,long? fy,DateTime date) { using var c=_accessor.OpenTenantConnection(); var row=await _sql.QuerySingleOrDefaultAsync<dynamic>(c,"SELECT TOP 1 Prefix,Suffix,StartingNumber,Padding FROM dbo.DocumentNumberSeries WHERE CompanyId=@companyId AND DocumentType=@type AND IsActive=1 ORDER BY ScopeLevel DESC",new{companyId,type}); if(row is null) throw new DomainException("No active number series configured."); return new(type,Format((string)row.Prefix,(string)row.Suffix,(long)row.StartingNumber,(int)row.Padding),true,companyId,branchId,fy); }
    public async Task<NumberSeriesResponseDto> CreateAsync(NumberSeriesCreateRequestDto r) { Definition(r.DocumentType); Clean(r.Prefix,"Prefix"); Clean(r.Suffix??"","Suffix"); if(r.Padding<1||r.Padding>12)throw new DomainException("Padding must be between 1 and 12."); using var c=_accessor.OpenTenantConnection(); var id=await _sql.ExecuteScalarAsync<long>(c,"INSERT dbo.DocumentNumberSeries(CompanyId,DocumentType,ScopeLevel,BranchId,FinancialYearId,Prefix,Suffix,StartingNumber,Padding,ResetFrequency,IsActive,CreatedBy) OUTPUT INSERTED.DocumentNumberSeriesId VALUES(@CompanyId,@DocumentType,@ScopeLevel,@BranchId,@FinancialYearId,@Prefix,@Suffix,@StartingNumber,@Padding,@ResetFrequency,@IsActive,@CreatedBy)",new{r.CompanyId,r.DocumentType,r.ScopeLevel,r.BranchId,r.FinancialYearId,r.Prefix,Suffix=r.Suffix??"",r.StartingNumber,r.Padding,r.ResetFrequency,r.IsActive,CreatedBy=_user.Username}); await _audit.WriteAsync("DocumentNumberSeries",id.ToString(),"Created",_user.Username); return (await GetAsync(id))!; }
    public async Task<NumberSeriesResponseDto> UpdateAsync(long id, NumberSeriesUpdateRequestDto r)
    {
        Clean(r.Prefix, "Prefix"); Clean(r.Suffix ?? "", "Suffix");
        if (r.Padding is < 1 or > 12) throw new DomainException("Padding must be between 1 and 12.");
        using var c = _accessor.OpenTenantConnection(); using var tx = c.BeginTransaction();
        var series = await _sql.QuerySingleOrDefaultAsync<dynamic>(c, "SELECT * FROM dbo.DocumentNumberSeries WITH (UPDLOCK,HOLDLOCK) WHERE DocumentNumberSeriesId=@id", new { id }, tx) ?? throw new DomainException("Number series was not found.");
        long v = await _sql.QuerySingleOrDefaultAsync<long>(c, "SELECT ISNULL(MAX(LastNumber),0) FROM dbo.DocumentSequence WHERE CompanyId=@company AND DocumentType=@type AND ((BranchId=@branch) OR (BranchId IS NULL AND @branch IS NULL)) AND ((FinancialYearId=@fy) OR (FinancialYearId IS NULL AND @fy IS NULL))", new { company = (long)series.CompanyId, type = (string)series.DocumentType, branch = (long?)series.BranchId, fy = (long?)series.FinancialYearId }, tx);
        var issued = v;
        if (issued > 0 && ((string)series.Prefix != r.Prefix || (string)series.Suffix != (r.Suffix ?? "") || (int)series.Padding != r.Padding)) throw new DomainException("This series has issued numbers; prefix, suffix and padding are locked.");
        await _sql.ExecuteAsync(c, "UPDATE dbo.DocumentNumberSeries SET Prefix=@prefix,Suffix=@suffix,Padding=@padding,ResetFrequency=@reset,IsActive=@active,ModifiedAt=SYSUTCDATETIME(),ModifiedBy=@by WHERE DocumentNumberSeriesId=@id", new { id, prefix=r.Prefix, suffix=r.Suffix ?? "", padding=r.Padding, reset=r.ResetFrequency, active=r.IsActive, by=_user.Username }, tx);
        tx.Commit(); await _audit.WriteAsync("DocumentNumberSeries", id.ToString(), "Updated", _user.Username); return (await GetAsync(id))!;
    }
}
