using System.Data;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Repositories;

public interface IPaymentTypeRepository
{
    Task<IEnumerable<PaymentType>> GetAllAsync(bool includeInactive = false);
    Task<PaymentType?> GetByIdAsync(long id);
    Task<PaymentType?> GetByCodeAsync(string code);
    Task<long> InsertAsync(PaymentType entity);
    Task<bool> UpdateAsync(PaymentType entity);
    Task<bool> DeleteAsync(long id);
}

public class PaymentTypeRepository : TenantRepositoryBase, IPaymentTypeRepository
{
    public PaymentTypeRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<IEnumerable<PaymentType>> GetAllAsync(bool includeInactive = false)
    {
        using var connection = OpenTenant();
        var sql = includeInactive
            ? "SELECT * FROM dbo.PaymentType ORDER BY DisplayOrder, Name"
            : "SELECT * FROM dbo.PaymentType WHERE IsActive = 1 ORDER BY DisplayOrder, Name";
        return await Sql.QueryAsync<PaymentType>(connection, sql);
    }

    public async Task<PaymentType?> GetByIdAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<PaymentType>(connection,
            "SELECT * FROM dbo.PaymentType WHERE PaymentTypeId = @id", new { id });
    }

    public async Task<PaymentType?> GetByCodeAsync(string code)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<PaymentType>(connection,
            "SELECT * FROM dbo.PaymentType WHERE Code = @code", new { code });
    }

    public async Task<long> InsertAsync(PaymentType entity)
    {
        using var connection = OpenTenant();
        const string sql = @"
            INSERT INTO dbo.PaymentType (Code, Name, DisplayOrder, IsActive)
            VALUES (@Code, @Name, @DisplayOrder, @IsActive);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);";
        return await Sql.QuerySingleOrDefaultAsync<long>(connection, sql, entity);
    }

    public async Task<bool> UpdateAsync(PaymentType entity)
    {
        using var connection = OpenTenant();
        const string sql = @"
            UPDATE dbo.PaymentType SET
                Code = @Code,
                Name = @Name,
                DisplayOrder = @DisplayOrder,
                IsActive = @IsActive
            WHERE PaymentTypeId = @PaymentTypeId;";
        return await Sql.ExecuteAsync(connection, sql, entity) > 0;
    }

    public async Task<bool> DeleteAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteAsync(connection, "UPDATE dbo.PaymentType SET IsActive = 0 WHERE PaymentTypeId = @id", new { id }) > 0;
    }
}

public interface IPaymentMethodRepository
{
    Task<IEnumerable<PaymentMethod>> GetAllAsync(bool includeInactive = false);
    Task<PaymentMethod?> GetByIdAsync(long id);
    Task<PaymentMethod?> GetByCodeAsync(string code);
    Task<long> InsertAsync(PaymentMethod entity);
    Task<bool> UpdateAsync(PaymentMethod entity);
    Task<bool> DeleteAsync(long id);
}

public class PaymentMethodRepository : TenantRepositoryBase, IPaymentMethodRepository
{
    public PaymentMethodRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<IEnumerable<PaymentMethod>> GetAllAsync(bool includeInactive = false)
    {
        using var connection = OpenTenant();
        var sql = includeInactive
            ? "SELECT * FROM dbo.PaymentMethod ORDER BY DisplayOrder, Name"
            : "SELECT * FROM dbo.PaymentMethod WHERE IsActive = 1 ORDER BY DisplayOrder, Name";
        return await Sql.QueryAsync<PaymentMethod>(connection, sql);
    }

    public async Task<PaymentMethod?> GetByIdAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<PaymentMethod>(connection,
            "SELECT * FROM dbo.PaymentMethod WHERE PaymentMethodId = @id", new { id });
    }

    public async Task<PaymentMethod?> GetByCodeAsync(string code)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<PaymentMethod>(connection,
            "SELECT * FROM dbo.PaymentMethod WHERE Code = @code", new { code });
    }

    public async Task<long> InsertAsync(PaymentMethod entity)
    {
        using var connection = OpenTenant();
        const string sql = @"
            INSERT INTO dbo.PaymentMethod (Code, Name, PaymentCategory, IsCash, IsCredit, RequiresReferenceNo, DisplayOrder, IsActive)
            VALUES (@Code, @Name, @PaymentCategory, @IsCash, @IsCredit, @RequiresReferenceNo, @DisplayOrder, @IsActive);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);";
        return await Sql.QuerySingleOrDefaultAsync<long>(connection, sql, entity);
    }

    public async Task<bool> UpdateAsync(PaymentMethod entity)
    {
        using var connection = OpenTenant();
        const string sql = @"
            UPDATE dbo.PaymentMethod SET
                Code = @Code,
                Name = @Name,
                PaymentCategory = @PaymentCategory,
                IsCash = @IsCash,
                IsCredit = @IsCredit,
                RequiresReferenceNo = @RequiresReferenceNo,
                DisplayOrder = @DisplayOrder,
                IsActive = @IsActive
            WHERE PaymentMethodId = @PaymentMethodId;";
        return await Sql.ExecuteAsync(connection, sql, entity) > 0;
    }

    public async Task<bool> DeleteAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteAsync(connection, "UPDATE dbo.PaymentMethod SET IsActive = 0 WHERE PaymentMethodId = @id", new { id }) > 0;
    }
}

public interface IPaymentMethodDetailRepository
{
    Task<IEnumerable<PaymentMethodDetail>> GetByPaymentMethodIdAsync(long paymentMethodId, bool includeInactive = false);
    Task<PaymentMethodDetail?> GetByIdAsync(long id);
    Task<PaymentMethodDetail?> GetByCodeAsync(long paymentMethodId, string code);
    Task<long> InsertAsync(PaymentMethodDetail entity);
    Task<bool> UpdateAsync(PaymentMethodDetail entity);
    Task<bool> ClearDefaultAsync(long paymentMethodId, long? excludeId);
    Task<bool> DeleteAsync(long id);
}

public class PaymentMethodDetailRepository : TenantRepositoryBase, IPaymentMethodDetailRepository
{
    public PaymentMethodDetailRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<IEnumerable<PaymentMethodDetail>> GetByPaymentMethodIdAsync(long paymentMethodId, bool includeInactive = false)
    {
        using var connection = OpenTenant();
        var sql = includeInactive
            ? "SELECT * FROM dbo.PaymentMethodDetails WHERE PaymentMethodId = @paymentMethodId ORDER BY DisplayOrder, Name"
            : "SELECT * FROM dbo.PaymentMethodDetails WHERE PaymentMethodId = @paymentMethodId AND IsActive = 1 ORDER BY DisplayOrder, Name";
        return await Sql.QueryAsync<PaymentMethodDetail>(connection, sql, new { paymentMethodId });
    }

    public async Task<PaymentMethodDetail?> GetByIdAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<PaymentMethodDetail>(connection,
            "SELECT * FROM dbo.PaymentMethodDetails WHERE PaymentMethodDetailId = @id", new { id });
    }

    public async Task<PaymentMethodDetail?> GetByCodeAsync(long paymentMethodId, string code)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<PaymentMethodDetail>(connection,
            "SELECT * FROM dbo.PaymentMethodDetails WHERE PaymentMethodId = @paymentMethodId AND Code = @code",
            new { paymentMethodId, code });
    }

    public async Task<long> InsertAsync(PaymentMethodDetail entity)
    {
        using var connection = OpenTenant();
        const string sql = @"
            INSERT INTO dbo.PaymentMethodDetails
            (
                PaymentMethodId, Code, Name, DisplayName,
                UPIId, BankName, AccountNumber, IFSCCode, TerminalName,
                CashCounterName, ReferenceValue,
                IsDefault, DisplayOrder, IsActive,
                CreatedByUserId, CreatedAt
            )
            VALUES
            (
                @PaymentMethodId, @Code, @Name, @DisplayName,
                @UPIId, @BankName, @AccountNumber, @IFSCCode, @TerminalName,
                @CashCounterName, @ReferenceValue,
                @IsDefault, @DisplayOrder, @IsActive,
                @CreatedByUserId, SYSUTCDATETIME()
            );
            SELECT CAST(SCOPE_IDENTITY() AS bigint);";
        return await Sql.QuerySingleOrDefaultAsync<long>(connection, sql, entity);
    }

    public async Task<bool> UpdateAsync(PaymentMethodDetail entity)
    {
        using var connection = OpenTenant();
        const string sql = @"
            UPDATE dbo.PaymentMethodDetails SET
                Code = @Code,
                Name = @Name,
                DisplayName = @DisplayName,
                UPIId = @UPIId,
                BankName = @BankName,
                AccountNumber = @AccountNumber,
                IFSCCode = @IFSCCode,
                TerminalName = @TerminalName,
                CashCounterName = @CashCounterName,
                ReferenceValue = @ReferenceValue,
                IsDefault = @IsDefault,
                DisplayOrder = @DisplayOrder,
                IsActive = @IsActive,
                UpdatedByUserId = @UpdatedByUserId,
                UpdatedAt = SYSUTCDATETIME()
            WHERE PaymentMethodDetailId = @PaymentMethodDetailId;";
        return await Sql.ExecuteAsync(connection, sql, entity) > 0;
    }

    public async Task<bool> ClearDefaultAsync(long paymentMethodId, long? excludeId)
    {
        using var connection = OpenTenant();
        var sql = excludeId.HasValue
            ? "UPDATE dbo.PaymentMethodDetails SET IsDefault = 0 WHERE PaymentMethodId = @paymentMethodId AND PaymentMethodDetailId <> @excludeId"
            : "UPDATE dbo.PaymentMethodDetails SET IsDefault = 0 WHERE PaymentMethodId = @paymentMethodId";
        await Sql.ExecuteAsync(connection, sql, new { paymentMethodId, excludeId });
        return true;
    }

    public async Task<bool> DeleteAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.ExecuteAsync(connection, "UPDATE dbo.PaymentMethodDetails SET IsActive = 0 WHERE PaymentMethodDetailId = @id", new { id }) > 0;
    }
}

public interface IPaymentRepository
{
    Task<(List<Payment> Items, int TotalCount)> GetPagedAsync(long companyId, int pageNumber, int pageSize, string search, DateTime? dateFrom = null, DateTime? dateTo = null, string? statusCode = null);
    Task<Payment?> GetByIdAsync(long companyId, long id);
    Task<string> GetNextPaymentNoAsync(long companyId);
    Task<IReadOnlyList<PaymentDocumentLookupDto>> GetDocumentLookupsAsync(long companyId, string? documentType, string? search, int page, int size);
    Task<long> InsertAsync(Payment entity);
    Task<bool> UpdateAsync(Payment entity);
    Task<bool> DeleteAsync(long companyId, long id);
}

public class PaymentRepository : TenantRepositoryBase, IPaymentRepository
{
    private sealed class LockedDocumentState
    {
        public decimal GrandTotal { get; set; }
        public long BranchId { get; set; }
        public long? FinancialYearId { get; set; }
    }
    private readonly INumberSeriesService _numberSeries;

    public PaymentRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory, INumberSeriesService numberSeries)
        : base(sql, accessor, platformFactory)
    {
        _numberSeries = numberSeries;
    }

    public async Task<(List<Payment> Items, int TotalCount)> GetPagedAsync(long companyId, int pageNumber, int pageSize, string search, DateTime? dateFrom = null, DateTime? dateTo = null, string? statusCode = null)
    {
        using var connection = OpenTenant();
        var sp = string.IsNullOrWhiteSpace(search) ? "%" : $"%{search}%";
        var offset = (pageNumber - 1) * pageSize;
        var total = await Sql.QuerySingleOrDefaultAsync<int>(connection,
            "SELECT COUNT(*) FROM dbo.Payment p LEFT JOIN dbo.[Status] st ON st.StatusId=p.StatusID WHERE p.CompanyId = @companyId AND (p.PaymentNo LIKE @sp OR p.ReferenceNo LIKE @sp OR p.ReferenceType LIKE @sp OR p.Remarks LIKE @sp) AND (@dateFrom IS NULL OR p.PaymentDate >= @dateFrom) AND (@dateTo IS NULL OR p.PaymentDate < DATEADD(day,1,@dateTo)) AND (@statusCode IS NULL OR st.Code=@statusCode)",
            new { companyId, sp, dateFrom, dateTo, statusCode });
        var items = await Sql.QueryAsync<Payment>(connection,
            @"SELECT * FROM (
                SELECT p.*, st.Code AS StatusCode, st.Name AS StatusName, ROW_NUMBER() OVER (ORDER BY p.PaymentId DESC) AS _rn
                FROM dbo.Payment p LEFT JOIN dbo.[Status] st ON st.StatusId=p.StatusID
                WHERE p.CompanyId = @companyId AND (p.PaymentNo LIKE @sp OR p.ReferenceNo LIKE @sp OR p.ReferenceType LIKE @sp OR p.Remarks LIKE @sp) AND (@dateFrom IS NULL OR p.PaymentDate >= @dateFrom) AND (@dateTo IS NULL OR p.PaymentDate < DATEADD(day,1,@dateTo)) AND (@statusCode IS NULL OR st.Code=@statusCode)
              ) t
              WHERE t._rn > @offset AND t._rn <= @offset + @pageSize",
            new { companyId, sp, offset, pageSize, dateFrom, dateTo, statusCode });
        return (items.ToList(), total);
    }

    public async Task<Payment?> GetByIdAsync(long companyId, long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Payment>(connection,
            "SELECT p.*, st.Code AS StatusCode, st.Name AS StatusName FROM dbo.Payment p LEFT JOIN dbo.[Status] st ON st.StatusId=p.StatusID WHERE p.CompanyId = @companyId AND p.PaymentId = @id", new { companyId, id });
    }

    public async Task<string> GetNextPaymentNoAsync(long companyId)
    {
        using var connection = OpenTenant();
        var count = await Sql.QuerySingleOrDefaultAsync<int>(connection,
            "SELECT COUNT(*) FROM dbo.Payment WHERE CompanyId = @companyId", new { companyId });
        return $"PAY-{DateTime.UtcNow:yyyy}-{(count + 1):D5}";
    }

    public async Task<IReadOnlyList<PaymentDocumentLookupDto>> GetDocumentLookupsAsync(long companyId, string? documentType, string? search, int page, int size)
    {
        using var connection = OpenTenant();
        var type = string.IsNullOrWhiteSpace(documentType) ? null : documentType.Trim().ToUpperInvariant();
        if (type is not null && type is not ("SALES" or "PURCHASE")) throw new DomainException("Document type must be SALES or PURCHASE.", 400);
        var term = string.IsNullOrWhiteSpace(search) ? "%" : $"%{search.Trim()}%";
        var offset = Math.Max(0, page - 1) * Math.Clamp(size, 1, 100);
        var take = Math.Clamp(size, 1, 100);
        const string sql = @"
WITH Docs AS (
    SELECT 'SALES' DocumentType, i.SalesInvoiceId DocumentId, i.SalesInvoiceNo ReferenceNumber,
           i.CustomerId PartyId, i.CustomerNameSnapshot PartyName, i.InvoiceDate DocumentDate,
           i.GrandTotal InvoiceTotal, i.InvoiceStatus StatusCode
    FROM dbo.SalesInvoice i
    WHERE i.CompanyId=@companyId AND i.IsActive=1 AND i.InvoiceStatus='POSTED'
      AND (@type IS NULL OR @type='SALES')
      AND (i.SalesInvoiceNo LIKE @term OR i.CustomerNameSnapshot LIKE @term)
    UNION ALL
    SELECT 'PURCHASE', p.PurchaseId, p.PurchaseNumber,
           p.SupplierId, p.SupplierNameSnapshot, p.PurchaseDate,
           p.GrandTotal, st.Code
    FROM dbo.Purchase p INNER JOIN dbo.[Status] st ON st.StatusId=p.StatusID
    WHERE p.CompanyId=@companyId AND p.IsActive=1 AND st.Code='POSTED'
      AND (@type IS NULL OR @type='PURCHASE')
      AND (p.PurchaseNumber LIKE @term OR p.SupplierNameSnapshot LIKE @term)
), Balances AS (
    SELECT d.*, ISNULL(x.PaidAmount,0) PaidAmount
    FROM Docs d
    OUTER APPLY (
      SELECT SUM(pa.AllocatedAmount) PaidAmount
      FROM dbo.PaymentAllocation pa INNER JOIN dbo.Payment pay ON pay.PaymentId=pa.PaymentId
      INNER JOIN dbo.[Status] pst ON pst.StatusId=pay.StatusID
      WHERE pa.ReferenceType=d.DocumentType AND pa.ReferenceId=d.DocumentId
        AND pay.CompanyId=@companyId AND pst.Code='POSTED'
    ) x
)
SELECT DocumentType, DocumentId, ReferenceNumber, PartyId, PartyName, DocumentDate,
       InvoiceTotal, PaidAmount, InvoiceTotal-PaidAmount OutstandingAmount, StatusCode
FROM Balances
WHERE InvoiceTotal-PaidAmount > 0
ORDER BY DocumentDate DESC, DocumentId DESC
OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;";
        var rows = await Sql.QueryAsync<PaymentDocumentLookupDto>(connection, sql, new { companyId, type, term, offset, take });
        return rows.ToList();
    }

    public async Task<long> InsertAsync(Payment entity)
    {
        using var connection = OpenTenant();
        using var tx = connection.BeginTransaction();
        var document = await LockDocumentAsync(connection, tx, entity.CompanyId, entity.ReferenceType, entity.ReferenceId);
        if (document is null) throw new DomainException("The referenced document was not found or is not owned by this company.");
        await EnsureActiveMastersAsync(connection, tx, entity.PaymentTypeID, entity.PaymentMethodID);
        var allocated = await CurrentAllocatedAsync(connection, tx, entity.CompanyId, entity.ReferenceType, entity.ReferenceId);
        if (document.GrandTotal - allocated < 0 || entity.Amount > document.GrandTotal - allocated)
            throw new DomainException("Payment amount exceeds the outstanding balance.", 400);
        entity.StatusID = await StatusIdAsync(connection, tx, "POSTED");
        entity.PaymentNo = await _numberSeries.AllocateAsync(connection, tx, entity.CompanyId, "PAYMENT", document.BranchId, document.FinancialYearId, entity.PaymentDate);
        const string sql = @"
            INSERT INTO dbo.Payment
            (
                CompanyId, PaymentNo, PaymentDate, PaymentTypeID, PaymentMethodID, ReferenceType, ReferenceId,
                BusinessPartnerId, Amount, ReferenceNo, Remarks, StatusID, CreatedByUserID
            )
            VALUES
            (
                @CompanyId, @PaymentNo, @PaymentDate, @PaymentTypeID, @PaymentMethodID, @ReferenceType, @ReferenceId,
                @BusinessPartnerId, @Amount, @ReferenceNo, @Remarks, @StatusID, @CreatedByUserID
            );
            SELECT CAST(SCOPE_IDENTITY() AS bigint);";
        var id = await Sql.QuerySingleOrDefaultAsync<long>(connection, sql, entity, tx);
        await Sql.ExecuteAsync(connection,
            @"INSERT INTO dbo.PaymentAllocation (PaymentId, ReferenceType, ReferenceId, AllocatedAmount)
              VALUES (@PaymentId, @ReferenceType, @ReferenceId, @Amount)",
            new { PaymentId = id, entity.ReferenceType, entity.ReferenceId, entity.Amount }, tx);
        await ReconcileAsync(connection, tx, entity.CompanyId, entity.ReferenceType, entity.ReferenceId);
        tx.Commit();
        return id;
    }

    public async Task<bool> UpdateAsync(Payment entity)
    {
        using var connection = OpenTenant();
        using var tx = connection.BeginTransaction();
        var old = await Sql.QuerySingleOrDefaultAsync<dynamic>(connection, "SELECT TOP 1 ReferenceType,ReferenceId,Amount,StatusID FROM dbo.Payment WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId=@CompanyId AND PaymentId=@PaymentId", entity, tx)
            ?? throw new DomainException("Payment was not found.");
        if ((long)old.StatusID != await StatusIdAsync(connection, tx, "POSTED"))
            throw new DomainException("Only posted payments can be edited through this endpoint.", 409);
        if (entity.StatusID != (long)old.StatusID)
            throw new DomainException("Payment status cannot be changed through the ordinary update endpoint.", 409);
        var refs = new[] { (Type: (string)old.ReferenceType, Id: (long)old.ReferenceId), (Type: entity.ReferenceType, Id: entity.ReferenceId) }
            .Distinct().OrderBy(x => x.Type).ThenBy(x => x.Id).ToArray();
        foreach (var reference in refs) _ = await LockDocumentAsync(connection, tx, entity.CompanyId, reference.Type, reference.Id)
            ?? throw new DomainException("The referenced document was not found or is not owned by this company.");
        await EnsureActiveMastersAsync(connection, tx, entity.PaymentTypeID, entity.PaymentMethodID);
        var allocated = await CurrentAllocatedAsync(connection, tx, entity.CompanyId, entity.ReferenceType, entity.ReferenceId, entity.PaymentId);
        var target = await LockDocumentAsync(connection, tx, entity.CompanyId, entity.ReferenceType, entity.ReferenceId)
            ?? throw new DomainException("The referenced document was not found or is not owned by this company.");
        if (target.GrandTotal - allocated < 0 || entity.Amount > target.GrandTotal - allocated)
            throw new DomainException("Payment amount exceeds the outstanding balance.", 400);
        const string sql = @"
            UPDATE dbo.Payment SET
                PaymentNo = PaymentNo,
                PaymentDate = @PaymentDate,
                PaymentTypeID = @PaymentTypeID,
                PaymentMethodID = @PaymentMethodID,
                ReferenceType = @ReferenceType,
                ReferenceId = @ReferenceId,
                BusinessPartnerId = @BusinessPartnerId,
                Amount = @Amount,
                ReferenceNo = @ReferenceNo,
                Remarks = @Remarks,
                StatusID = @StatusID,
                UpdatedByUserID = @UpdatedByUserID,
                UpdatedAt = SYSUTCDATETIME()
            WHERE CompanyId = @CompanyId AND PaymentId = @PaymentId;";
        var updated = await Sql.ExecuteAsync(connection, sql, entity, tx);
        if (updated > 0)
        {
            await Sql.ExecuteAsync(connection,
                @"IF EXISTS (SELECT 1 FROM dbo.PaymentAllocation WHERE PaymentId = @PaymentId)
                    UPDATE dbo.PaymentAllocation SET ReferenceType = @ReferenceType, ReferenceId = @ReferenceId, AllocatedAmount = @Amount WHERE PaymentId = @PaymentId;
                  ELSE
                    INSERT INTO dbo.PaymentAllocation (PaymentId, ReferenceType, ReferenceId, AllocatedAmount) VALUES (@PaymentId, @ReferenceType, @ReferenceId, @Amount);",
                entity, tx);
            await ReconcileAsync(connection, tx, entity.CompanyId, (string)old.ReferenceType, (long)old.ReferenceId);
            await ReconcileAsync(connection, tx, entity.CompanyId, entity.ReferenceType, entity.ReferenceId);
        }
        tx.Commit();
        return updated > 0;
    }

    public async Task<bool> DeleteAsync(long companyId, long id)
    {
        using var connection = OpenTenant();
        using var tx = connection.BeginTransaction();
        var payment = await Sql.QuerySingleOrDefaultAsync<dynamic>(connection, "SELECT TOP 1 * FROM dbo.Payment WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId=@companyId AND PaymentId=@id", new { companyId, id }, tx)
            ?? throw new DomainException("Payment was not found.");
        var draftStatus = await StatusIdAsync(connection, tx, "DRAFT");
        if (draftStatus == 0 || (long)payment.StatusID != draftStatus) throw new DomainException("Only draft payments can be deleted.", 409);
        _ = await LockDocumentAsync(connection, tx, companyId, (string)payment.ReferenceType, (long)payment.ReferenceId)
            ?? throw new DomainException("The referenced document was not found or is not owned by this company.");
        await Sql.ExecuteAsync(connection,
            @"DELETE pa FROM dbo.PaymentAllocation pa INNER JOIN dbo.Payment p ON p.PaymentId = pa.PaymentId
              WHERE p.CompanyId = @companyId AND p.PaymentId = @id", new { companyId, id }, tx);
        var deleted = await Sql.ExecuteAsync(connection, "DELETE FROM dbo.Payment WHERE CompanyId = @companyId AND PaymentId = @id", new { companyId, id }, tx);
        await ReconcileAsync(connection, tx, companyId, (string)payment.ReferenceType, (long)payment.ReferenceId);
        tx.Commit();
        return deleted > 0;
    }

    private async Task<LockedDocumentState?> LockDocumentAsync(IDbConnection c, IDbTransaction tx, long companyId, string type, long id)
    {
        if (type.Equals("SALES", StringComparison.OrdinalIgnoreCase))
            return await Sql.QuerySingleOrDefaultAsync<LockedDocumentState>(c, "SELECT GrandTotal AS GrandTotal, BranchId AS BranchId, FinancialYearId AS FinancialYearId FROM dbo.SalesInvoice WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId=@companyId AND SalesInvoiceId=@id AND IsActive=1 AND InvoiceStatus='POSTED'", new { companyId, id }, tx);
        if (type.Equals("PURCHASE", StringComparison.OrdinalIgnoreCase))
            return await Sql.QuerySingleOrDefaultAsync<LockedDocumentState>(c, "SELECT p.GrandTotal AS GrandTotal, p.BranchId AS BranchId, p.AccountingYearId AS FinancialYearId FROM dbo.Purchase p WITH (UPDLOCK,HOLDLOCK) INNER JOIN dbo.[Status] st ON st.StatusId=p.StatusID WHERE p.CompanyId=@companyId AND p.PurchaseId=@id AND p.IsActive=1 AND st.Code='POSTED'", new { companyId, id }, tx);
        throw new DomainException("Only SALES and PURCHASE payment references are supported.", 400);
    }

    private Task<long> StatusIdAsync(IDbConnection c, IDbTransaction tx, string code)
        => Sql.QuerySingleOrDefaultAsync<long>(c, "SELECT ISNULL(StatusId,0) FROM dbo.[Status] WHERE Code=@code AND IsActive=1", new { code }, tx);

    private async Task<decimal> CurrentAllocatedAsync(IDbConnection c, IDbTransaction tx, long companyId, string type, long id, long? excludingPaymentId = null)
    {
        var posted = await StatusIdAsync(c, tx, "POSTED");
        return await Sql.QuerySingleOrDefaultAsync<decimal>(c, "SELECT ISNULL(SUM(pa.AllocatedAmount),0) FROM dbo.PaymentAllocation pa INNER JOIN dbo.Payment p ON p.PaymentId=pa.PaymentId WHERE pa.ReferenceType=@type AND pa.ReferenceId=@id AND p.CompanyId=@companyId AND (@exclude IS NULL OR pa.PaymentId<>@exclude) AND p.StatusID=@posted", new { companyId, type, id, exclude = excludingPaymentId, posted }, tx);
    }

    private async Task EnsureActiveMastersAsync(IDbConnection c, IDbTransaction tx, long paymentTypeId, long paymentMethodId)
    {
        var valid = await Sql.QuerySingleOrDefaultAsync<int>(c,
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.PaymentType WHERE PaymentTypeId=@paymentTypeId AND IsActive=1) AND EXISTS (SELECT 1 FROM dbo.PaymentMethod WHERE PaymentMethodId=@paymentMethodId AND IsActive=1) THEN 1 ELSE 0 END",
            new { paymentTypeId, paymentMethodId }, tx);
        if (valid != 1) throw new DomainException("Payment type and payment method must be active.", 400);
    }

    private async Task ReconcileAsync(IDbConnection c, IDbTransaction tx, long companyId, string type, long id)
    {
        var posted = await StatusIdAsync(c, tx, "POSTED");
        var sql = type.Equals("SALES", StringComparison.OrdinalIgnoreCase)
            ? "UPDATE i SET PaidAmount=x.Paid,BalanceAmount=i.GrandTotal-x.Paid FROM dbo.SalesInvoice i CROSS APPLY (SELECT ISNULL(SUM(pa.AllocatedAmount),0) Paid FROM dbo.PaymentAllocation pa INNER JOIN dbo.Payment p ON p.PaymentId=pa.PaymentId WHERE pa.ReferenceType='SALES' AND pa.ReferenceId=i.SalesInvoiceId AND p.CompanyId=@companyId AND p.StatusID=@posted) x WHERE i.CompanyId=@companyId AND i.SalesInvoiceId=@id AND i.GrandTotal-x.Paid>=0"
            : "UPDATE i SET PaidAmount=x.Paid,BalanceAmount=i.GrandTotal-x.Paid FROM dbo.Purchase i CROSS APPLY (SELECT ISNULL(SUM(pa.AllocatedAmount),0) Paid FROM dbo.PaymentAllocation pa INNER JOIN dbo.Payment p ON p.PaymentId=pa.PaymentId WHERE pa.ReferenceType='PURCHASE' AND pa.ReferenceId=i.PurchaseId AND p.CompanyId=@companyId AND p.StatusID=@posted) x WHERE i.CompanyId=@companyId AND i.PurchaseId=@id AND i.GrandTotal-x.Paid>=0";
        var updated = await Sql.ExecuteAsync(c, sql, new { companyId, id, posted }, tx);
        if (updated == 0) throw new DomainException("Payment allocations leave the document over-allocated.", 409);
    }
}
