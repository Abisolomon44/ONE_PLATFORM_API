using System.Data;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;
using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Repositories;

public interface IPurchaseRepository
{
    Task<(List<Purchase> Items, int TotalCount)> GetPagedAsync(long companyId, int pageNumber, int pageSize, string search);
    Task<Purchase?> GetByIdAsync(long id);
    Task<List<PurchaseItem>> GetItemsAsync(long purchaseId);
    Task<List<PaymentAllocationDto>> GetAllocationsAsync(long purchaseId);
    Task<List<StockTransaction>> GetStockTransactionsAsync(long purchaseId);
    Task<string> GetNextPurchaseNoAsync(long companyId);
    Task<long> InsertAsync(Purchase entity, PurchasePaymentInput? payment, System.Data.IDbConnection connection, System.Data.IDbTransaction transaction);
    Task<bool> UpdateAsync(Purchase entity);
    Task<bool> DeleteAsync(long id);
    Task<string?> GetStatusCodeAsync(long id);
    Task<int> CountPaymentsAsync(long id);
    Task<int> CountStockTransactionsAsync(long id);
    Task<int> CountReturnsAsync(long id);
    Task<bool> CancelAsync(long id, long userId, string reason);
    Task<SalesInvoicePrintDto?> GetPrintDataAsync(long purchaseId);
}

public class PurchasePaymentInput
{
    public decimal Amount { get; set; }
    public long? PaymentTypeID { get; set; }
    public long? PaymentMethodID { get; set; }
    public string? ReferenceNo { get; set; }
    public string? Remarks { get; set; }
}

public class PurchaseRepository : TenantRepositoryBase, IPurchaseRepository
{
    public PurchaseRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<(List<Purchase> Items, int TotalCount)> GetPagedAsync(long companyId, int pageNumber, int pageSize, string search)
    {
        using var connection = OpenTenant();
        var sp = string.IsNullOrWhiteSpace(search) ? "%" : $"%{search}%";
        var offset = (pageNumber - 1) * pageSize;
        var total = await Sql.QuerySingleOrDefaultAsync<int>(connection,
            "SELECT COUNT(*) FROM dbo.Purchase WHERE CompanyId = @companyId AND (PurchaseNumber LIKE @sp OR SupplierInvoiceNumber LIKE @sp OR Remarks LIKE @sp)",
            new { companyId, sp });
        var items = await Sql.QueryAsync<Purchase>(connection,
            @"SELECT * FROM (
                SELECT *, ROW_NUMBER() OVER (ORDER BY PurchaseId DESC) AS _rn
                FROM dbo.Purchase
                WHERE CompanyId = @companyId AND (PurchaseNumber LIKE @sp OR SupplierInvoiceNumber LIKE @sp OR Remarks LIKE @sp)
              ) t
              WHERE t._rn > @offset AND t._rn <= @offset + @pageSize",
            new { companyId, sp, offset, pageSize });
        return (items.ToList(), total);
    }

    public async Task<Purchase?> GetByIdAsync(long id)
    {
        using var connection = OpenTenant();
        var header = await Sql.QuerySingleOrDefaultAsync<Purchase>(connection,
            "SELECT * FROM dbo.Purchase WHERE PurchaseId = @id", new { id });
        if (header == null) return null;
        header.Items = (await GetItemsAsync(id)).ToList();
        return header;
    }

    public async Task<SalesInvoicePrintDto?> GetPrintDataAsync(long purchaseId)
    {
        using var connection = OpenTenant();
        var data = (await Sql.QueryAsync<SalesInvoicePrintDto>(connection, @"
            SELECT TOP 1 p.PurchaseId AS SalesInvoiceId, p.PurchaseNumber AS SalesInvoiceNo,
                   p.PurchaseDate AS InvoiceDate, p.CompanyId,
                   c.CompanyName, c.GSTNumber AS CompanyGstin,
                   ISNULL(a1.AddressLine1, '') AS CompanyAddress, c.Phone AS CompanyPhone,
                   c.Email AS CompanyEmail, c.LogoUrl AS CompanyLogoUrl,
                   p.SupplierId AS CustomerId, p.SupplierNameSnapshot AS CustomerName,
                   bp.TaxRegistrationNo AS CustomerGstin, ISNULL(a2.AddressLine1, '') AS CustomerAddress,
                   bp.MobileNo AS CustomerPhone, p.BranchId, br.BranchName, p.WarehouseId, w.WarehouseName,
                   p.TotalGrossAmount, p.TotalDiscountAmount, p.TotalTaxableAmount,
                   CAST(0 AS DECIMAL(18,2)) AS TotalCGSTAmount, CAST(0 AS DECIMAL(18,2)) AS TotalSGSTAmount,
                   CAST(0 AS DECIMAL(18,2)) AS TotalIGSTAmount, p.TotalCessAmount AS TotalCESSAmount,
                   p.TotalTaxAmount, p.TotalRoundOff, p.GrandTotal, p.PaidAmount, p.BalanceAmount,
                   pm.[Name] AS PaymentMode, p.Remarks, 'Purchase Invoice' AS InvoiceTypeName
            FROM dbo.Purchase p
            LEFT JOIN dbo.Companies c ON c.Id = p.CompanyId
            LEFT JOIN dbo.BusinessPartners bp ON bp.Id = p.SupplierId
            LEFT JOIN dbo.Branches br ON br.Id = p.BranchId
            LEFT JOIN dbo.Warehouses w ON w.Id = p.WarehouseId
            LEFT JOIN dbo.PaymentMethod pm ON pm.PaymentMethodId = p.PaymentMethodID
            LEFT JOIN dbo.EntityAddress ea1 ON ea1.EntityId = c.EntityId AND ea1.IsPrimary = 1 AND ea1.IsActive = 1
            LEFT JOIN dbo.Address a1 ON a1.AddressId = ea1.AddressId
            LEFT JOIN dbo.EntityAddress ea2 ON ea2.EntityId = bp.EntityId AND ea2.IsPrimary = 1 AND ea2.IsActive = 1
            LEFT JOIN dbo.Address a2 ON a2.AddressId = ea2.AddressId
            WHERE p.PurchaseId = @purchaseId", new { purchaseId })).FirstOrDefault();
        if (data is null) return null;
        data.Items = (await Sql.QueryAsync<SalesInvoicePrintItemDto>(connection, @"
            SELECT pi.PurchaseItemId AS SalesInvoiceItemId,
                   ROW_NUMBER() OVER (ORDER BY pi.PurchaseItemId) AS SlNo,
                   pi.ProductCodeSnapshot AS ProductCode, pi.ProductNameSnapshot AS ProductName,
                   pi.HSNCodeSnapshot AS HsnCode, pi.UnitNameSnapshot AS UnitName,
                   pi.Quantity, pi.PurchaseRate AS Rate, pi.DiscountAmount, pi.TaxableValue AS TaxableAmount,
                   pi.GSTRate AS TaxPercent, pi.GSTAmount AS TaxAmount, pi.LineTotal
            FROM dbo.PurchaseItem pi WHERE pi.PurchaseId = @purchaseId ORDER BY pi.PurchaseItemId", new { purchaseId })).ToList();
        return data;
    }

    public async Task<List<PurchaseItem>> GetItemsAsync(long purchaseId)
    {
        using var connection = OpenTenant();
        var items = await Sql.QueryAsync<PurchaseItem>(connection,
            "SELECT * FROM dbo.PurchaseItem WHERE PurchaseId = @purchaseId ORDER BY PurchaseItemId", new { purchaseId });
        return items.ToList();
    }

    public async Task<List<PaymentAllocationDto>> GetAllocationsAsync(long purchaseId)
    {
        using var connection = OpenTenant();
        var rows = await Sql.QueryAsync<PaymentAllocationDto>(connection,
            @"SELECT pa.* FROM dbo.PaymentAllocation pa
              INNER JOIN dbo.Payment p ON p.PaymentId = pa.PaymentId
              WHERE pa.ReferenceType = 'PURCHASE' AND pa.ReferenceId = @purchaseId",
            new { purchaseId });
        return rows.ToList();
    }

    public async Task<List<StockTransaction>> GetStockTransactionsAsync(long purchaseId)
    {
        using var connection = OpenTenant();
        var rows = await Sql.QueryAsync<StockTransaction>(connection,
            "SELECT * FROM dbo.StockTransaction WHERE ReferenceType = 'PURCHASE' AND ReferenceId = @purchaseId ORDER BY StockTransactionId",
            new { purchaseId });
        return rows.ToList();
    }

    public async Task<string> GetNextPurchaseNoAsync(long companyId)
    {
        using var connection = OpenTenant();
        // Fallback while migration 008 is still pending: keep the legacy pattern working.
        var hasSeq = await Sql.QuerySingleOrDefaultAsync<int>(connection,
            "SELECT CASE WHEN OBJECT_ID(N'dbo.DocumentSequence', N'U') IS NULL THEN 1 ELSE 0 END");
        if (hasSeq == 1)
        {
            var count = await Sql.QuerySingleOrDefaultAsync<int>(connection,
                "SELECT COUNT(*) FROM dbo.Purchase WHERE CompanyId = @companyId", new { companyId });
            return $"PUR-{DateTime.UtcNow:yyyy}-{(count + 1):D5}";
        }

        // Concurrency-safe numbering: UPDLOCK/HOLDLOCK increment on DocumentSequence
        // (replaces the old COUNT+1 pattern which could hand out duplicates under load).
        await Sql.ExecuteAsync(connection,
            @"IF NOT EXISTS (SELECT 1 FROM dbo.DocumentSequence WHERE CompanyId = @c AND DocumentType = 'PURCHASE')
                  INSERT INTO dbo.DocumentSequence (CompanyId, DocumentType, LastNumber) VALUES (@c, 'PURCHASE', 0);",
            new { c = companyId });
        var n = await Sql.ExecuteScalarAsync<int>(connection,
            @"UPDATE dbo.DocumentSequence WITH (UPDLOCK, HOLDLOCK)
              SET LastNumber = LastNumber + 1
              OUTPUT inserted.LastNumber
              WHERE CompanyId = @c AND DocumentType = 'PURCHASE';",
            new { c = companyId });
        return $"PUR-{DateTime.UtcNow:yyyy}-{n:D5}";
    }

    public async Task<long> InsertAsync(Purchase entity, PurchasePaymentInput? payment, System.Data.IDbConnection connection, System.Data.IDbTransaction tx)
    {
        try
        {
            const string sqlH = @"
                INSERT INTO dbo.Purchase
                (
                    CompanyId, BranchId, WarehouseId, SupplierId, PurchaseNumber, PurchaseDate,
                    SupplierInvoiceNumber, SupplierInvoiceDate, SupplierPONumber, ReferenceNumber,
                    CurrencyId, PurchaseTypeId, AccountingYearId, TaxId, PriceListId, IsGSTInclusive,
                    TotalGrossAmount, TotalDiscountAmount, TotalTaxableAmount, TotalTaxAmount,
                    TotalCessAmount, TotalRoundOff, GrandTotal, PaidAmount, BalanceAmount,
                    PaymentTypeID, PaymentMethodID, StatusID, Remarks, IsActive, CreatedByUserID, CreatedAt
                )
                VALUES
                (
                    @CompanyId, @BranchId, @WarehouseId, @SupplierId, @PurchaseNumber, @PurchaseDate,
                    @SupplierInvoiceNumber, @SupplierInvoiceDate, @SupplierPONumber, @ReferenceNumber,
                    @CurrencyId, @PurchaseTypeId, @AccountingYearId, @TaxId, @PriceListId, @IsGSTInclusive,
                    @TotalGrossAmount, @TotalDiscountAmount, @TotalTaxableAmount, @TotalTaxAmount,
                    @TotalCessAmount, @TotalRoundOff, @GrandTotal, @PaidAmount, @BalanceAmount,
                    @PaymentTypeID, @PaymentMethodID, @StatusID, @Remarks,
                    1, @CreatedByUserID, SYSUTCDATETIME()
                );
                SELECT CAST(SCOPE_IDENTITY() AS bigint);";
            var id = await Sql.QuerySingleOrDefaultAsync<long>(connection, sqlH, entity, tx);
            entity.PurchaseId = id;

            foreach (var item in entity.Items)
            {
                item.PurchaseId = id;
                const string sqlI = @"
                    INSERT INTO dbo.PurchaseItem
                    (
                        PurchaseId, ProductId, ProductCodeSnapshot, ProductNameSnapshot, BrandID, CategoryID,
                        SubCategoryID, UnitID, UnitNameSnapshot, HSNID, HSNCodeSnapshot, BarcodeSnapshot,
                        Quantity, FreeQuantity, PurchaseRate, MRP, RetailPrice, WholesalePrice, SaleRate,
                        DiscountPercentage, DiscountAmount, IsGSTInclusive, TaxableValue, GSTRate, GSTAmount,
                        CGSTRate, CGSTAmount, SGSTRate, SGSTAmount, IGSTRate, IGSTAmount, CESSRate, CESSAmount,
                        LineTotal, ManufacturingDate, ExpiryDate, Remarks,
                        TaxId, CessId, OrderedQuantity, ReceivedQuantity, ReturnedQuantity, RemainingQuantity,
                        PurchaseOrderId, PurchaseOrderItemId, GRNId, BatchNumber, SerialNumber
                    )
                    VALUES
                    (
                        @PurchaseId, @ProductId, @ProductCodeSnapshot, @ProductNameSnapshot, @BrandID, @CategoryID,
                        @SubCategoryID, @UnitID, @UnitNameSnapshot, @HSNID, @HSNCodeSnapshot, @BarcodeSnapshot,
                        @Quantity, @FreeQuantity, @PurchaseRate, @MRP, @RetailPrice, @WholesalePrice, @SaleRate,
                        @DiscountPercentage, @DiscountAmount, @IsGSTInclusive, @TaxableValue, @GSTRate, @GSTAmount,
                        @CGSTRate, @CGSTAmount, @SGSTRate, @SGSTAmount, @IGSTRate, @IGSTAmount, @CESSRate, @CESSAmount,
                        @LineTotal, @ManufacturingDate, @ExpiryDate, @Remarks,
                        @TaxId, @CessId, @OrderedQuantity, @ReceivedQuantity, @ReturnedQuantity, @RemainingQuantity,
                        @PurchaseOrderId, @PurchaseOrderItemId, @GRNId, @BatchNumber, @SerialNumber
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);";
                item.PurchaseItemId = await Sql.QuerySingleOrDefaultAsync<long>(connection, sqlI, item, tx);

                await UpdateStockAsync(connection, tx, entity, item);
            }

            if (payment != null && payment.Amount > 0)
            {
                const string sqlP = @"
                    INSERT INTO dbo.Payment
                    (
                        CompanyId, PaymentNo, PaymentDate, PaymentTypeID, PaymentMethodID, ReferenceType,
                        ReferenceId, BusinessPartnerId, Amount, ReferenceNo, Remarks, StatusID, CreatedByUserID
                    )
                    VALUES
                    (
                        @CompanyId, @PaymentNo, @PaymentDate, @PaymentTypeID, @PaymentMethodID, 'PURCHASE',
                        @ReferenceId, @BusinessPartnerId, @Amount, @ReferenceNo, @Remarks, @StatusID, @CreatedByUserID
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);";
                var pay = new
                {
                    CompanyId = entity.CompanyId,
                    PaymentNo = $"PAY-{DateTime.UtcNow:yyyyMMdd}-{id}",
                    PaymentDate = entity.PurchaseDate,
                    PaymentTypeID = payment.PaymentTypeID ?? entity.PaymentTypeID,
                    PaymentMethodID = payment.PaymentMethodID ?? entity.PaymentMethodID,
                    ReferenceId = id,
                    BusinessPartnerId = entity.SupplierId,
                    Amount = payment.Amount,
                    ReferenceNo = payment.ReferenceNo,
                    Remarks = payment.Remarks,
                    StatusID = 4L,
                    CreatedByUserID = entity.CreatedByUserID
                };
                var paymentId = await Sql.QuerySingleOrDefaultAsync<long>(connection, sqlP, pay, tx);

                const string sqlA = @"
                    INSERT INTO dbo.PaymentAllocation (PaymentId, ReferenceType, ReferenceId, AllocatedAmount, CreatedAt)
                    VALUES (@PaymentId, 'PURCHASE', @ReferenceId, @AllocatedAmount, SYSUTCDATETIME());";
                await Sql.ExecuteAsync(connection, sqlA, new { PaymentId = paymentId, ReferenceId = id, AllocatedAmount = payment.Amount }, tx);

                await Sql.ExecuteAsync(connection,
                    "UPDATE dbo.Purchase SET PaidAmount = @paid, BalanceAmount = @bal WHERE PurchaseId = @id",
                    new { paid = payment.Amount, bal = entity.GrandTotal - payment.Amount, id }, tx);
            }

            return id;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    private async Task UpdateStockAsync(System.Data.IDbConnection connection, System.Data.IDbTransaction tx, Purchase entity, PurchaseItem item)
    {
        const string merge = @"
            MERGE dbo.Stock AS target
            USING (SELECT @CompanyId AS CompanyId, @BranchId AS BranchId, @WarehouseId AS WarehouseId, @ProductId AS ProductId, @UnitId AS UnitId) AS src
            ON target.CompanyId = src.CompanyId AND target.BranchId = src.BranchId AND target.WarehouseId = src.WarehouseId AND target.ProductId = src.ProductId AND target.UnitId = src.UnitId
            WHEN MATCHED THEN
                UPDATE SET
                    Quantity = target.Quantity + @Qty,
                    AvailableQuantity = target.AvailableQuantity + @Qty,
                    LastPurchaseRate = @Rate,
                    AverageCost = (target.Quantity * target.AverageCost + @Qty * @Rate) / NULLIF(target.Quantity + @Qty, 0),
                    UpdatedAt = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN
                INSERT (CompanyId, BranchId, WarehouseId, ProductId, UnitId, Quantity, ReservedQuantity, AvailableQuantity, AverageCost, LastPurchaseRate, UpdatedAt)
                VALUES (@CompanyId, @BranchId, @WarehouseId, @ProductId, @UnitId, @Qty, 0, @Qty, @Rate, @Rate, SYSUTCDATETIME());";
        await Sql.ExecuteAsync(connection, merge, new
        {
            entity.CompanyId,
            entity.BranchId,
            entity.WarehouseId,
            item.ProductId,
            item.UnitID,
            Qty = item.Quantity,
            Rate = item.PurchaseRate
        }, tx);

        const string stockTx = @"
            INSERT INTO dbo.StockTransaction
            (
                CompanyId, BranchId, WarehouseId, ProductId, UnitId, TransactionType, ReferenceType,
                ReferenceId, QuantityIn, QuantityOut, Rate, BalanceQuantity, TransactionDate, Remarks, CreatedByUserID,
                SourceLineId, PostingPurpose, PostingGeneration, PostingLeg
            )
            VALUES
            (
                @CompanyId, @BranchId, @WarehouseId, @ProductId, @UnitId, 'IN', 'PURCHASE',
                @ReferenceId, @QuantityIn, 0, @Rate,
                (SELECT ISNULL(Quantity,0) FROM dbo.Stock WHERE CompanyId=@CompanyId AND BranchId=@BranchId AND WarehouseId=@WarehouseId AND ProductId=@ProductId AND UnitId=@UnitId),
                @TransactionDate, @Remarks, @CreatedByUserID, @SourceLineId, 'POSTED', 1, 1
            );";
        await Sql.ExecuteAsync(connection, stockTx, new
        {
            entity.CompanyId,
            entity.BranchId,
            entity.WarehouseId,
            item.ProductId,
            item.UnitID,
            ReferenceId = entity.PurchaseId,
            SourceLineId = item.PurchaseItemId,
            QuantityIn = item.Quantity,
            Rate = item.PurchaseRate,
            TransactionDate = entity.PurchaseDate,
            Remarks = $"Purchase {entity.PurchaseNumber}",
            entity.CreatedByUserID
        }, tx);
    }

    public async Task<string?> GetStatusCodeAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<string?>(connection,
            @"SELECT s.Code FROM dbo.Purchase p LEFT JOIN dbo.[Status] s ON s.StatusId = p.StatusID WHERE p.PurchaseId = @id",
            new { id });
    }

    public async Task<int> CountPaymentsAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<int>(connection,
            "SELECT COUNT(*) FROM dbo.PaymentAllocation WHERE ReferenceType = 'PURCHASE' AND ReferenceId = @id",
            new { id });
    }

    public async Task<int> CountStockTransactionsAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<int>(connection,
            "SELECT COUNT(*) FROM dbo.StockTransaction WHERE ReferenceType = 'PURCHASE' AND ReferenceId = @id",
            new { id });
    }

    public async Task<int> CountReturnsAsync(long id)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<int>(connection,
            "SELECT COUNT(*) FROM dbo.PurchaseReturn WHERE PurchaseId = @id",
            new { id });
    }

    public async Task<bool> CancelAsync(long id, long userId, string reason)
    {
        using var connection = OpenTenant();
        using var tx = connection.BeginTransaction();
        try
        {
            var header = await Sql.QuerySingleOrDefaultAsync<Purchase>(connection,
                "SELECT * FROM dbo.Purchase WITH (UPDLOCK, HOLDLOCK) WHERE PurchaseId = @id", new { id }, tx);
            if (header == null) return false;
            var currentStatus = await Sql.QuerySingleOrDefaultAsync<string>(connection,
                @"SELECT s.Code FROM dbo.Purchase p LEFT JOIN dbo.[Status] s ON s.StatusId=p.StatusID WHERE p.PurchaseId=@id", new { id }, tx);
            if (string.Equals(currentStatus, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                throw new DomainException("Purchase is already cancelled.");
            var paymentCount = await Sql.QuerySingleOrDefaultAsync<int>(connection,
                "SELECT COUNT(*) FROM dbo.PaymentAllocation WHERE ReferenceType='PURCHASE' AND ReferenceId=@id", new { id }, tx);
            if (paymentCount > 0)
                throw new DomainException("Reverse or reconcile allocated payments before cancelling this purchase.");
            var movements = (await Sql.QueryAsync<StockTransaction>(connection,
                @"SELECT st.* FROM dbo.StockTransaction st WITH (UPDLOCK, HOLDLOCK)
                  WHERE st.ReferenceType='PURCHASE' AND st.ReferenceId=@id AND st.TransactionType='IN'
                    AND NOT EXISTS (SELECT 1 FROM dbo.StockTransaction rev WHERE rev.ReversalOfStockTransactionId=st.StockTransactionId)
                  ORDER BY st.StockTransactionId", new { id }, tx)).ToList();
            if (movements.Count == 0)
                throw new DomainException("Purchase has no unreversed stock posting to cancel.");

            var cancelledId = await Sql.QuerySingleOrDefaultAsync<long>(connection,
                "SELECT ISNULL(StatusId, 0) FROM dbo.[Status] WHERE Code = 'CANCELLED'", null, tx);

            var changed = await Sql.ExecuteAsync(connection,
                @"UPDATE dbo.Purchase SET StatusID = @sid, CancelledByUserID = @uid,
                  CancelledAt = SYSUTCDATETIME(), CancellationReason = @reason,
                  UpdatedByUserID = @uid, UpdatedAt = SYSUTCDATETIME()
                  WHERE PurchaseId = @id AND StatusID = @currentStatusId",
                new { sid = cancelledId, uid = userId, reason, id, currentStatusId = header.StatusID }, tx);
            if (changed != 1) throw new DomainException("Purchase is no longer in a cancellable state.");

            // Reverse stock posted by this purchase.
            foreach (var movement in movements)
            {
                var delta = movement.QuantityOut - movement.QuantityIn;
                await Sql.ExecuteAsync(connection,
                    @"UPDATE dbo.Stock SET Quantity = Quantity + @delta, AvailableQuantity = AvailableQuantity + @delta,
                      UpdatedAt = SYSUTCDATETIME()
                      WHERE CompanyId=@CompanyId AND BranchId=@BranchId AND WarehouseId=@WarehouseId
                        AND ProductId=@ProductId AND UnitId=@UnitId",
                    new
                    {
                        movement.CompanyId, movement.BranchId, movement.WarehouseId,
                        movement.ProductId, movement.UnitId, delta
                    }, tx);

                await Sql.ExecuteAsync(connection,
                    @"INSERT INTO dbo.StockTransaction
                      (CompanyId, BranchId, WarehouseId, ProductId, UnitId, TransactionType, ReferenceType,
                       ReferenceId, QuantityIn, QuantityOut, Rate, BalanceQuantity, TransactionDate, Remarks, CreatedByUserID,
                       SourceLineId, PostingPurpose, PostingGeneration, PostingLeg, ReversalOfStockTransactionId)
                      VALUES (@CompanyId, @BranchId, @WarehouseId, @ProductId, @UnitId, 'OUT', 'PURCHASE_CANCEL',
                       @ReferenceId, @QuantityIn, @QuantityOut, @Rate,
                       (SELECT ISNULL(AvailableQuantity,0) FROM dbo.Stock WHERE CompanyId=@CompanyId AND BranchId=@BranchId
                         AND WarehouseId=@WarehouseId AND ProductId=@ProductId AND UnitId=@UnitId),
                       SYSUTCDATETIME(), @Remarks, @CreatedByUserID, @SourceLineId, @PostingPurpose, @PostingGeneration, @PostingLeg, @OriginalId)",
                    new
                    {
                        movement.CompanyId, movement.BranchId, movement.WarehouseId,
                        movement.ProductId, UnitId = movement.UnitId,
                        ReferenceId = id,
                        QuantityIn = movement.QuantityOut,
                        QuantityOut = movement.QuantityIn,
                        movement.Rate,
                        Remarks = $"Purchase cancel {header.PurchaseNumber}",
                        CreatedByUserID = userId,
                        movement.SourceLineId,
                        PostingPurpose = movement.SourceLineId is null ? null : "REVERSAL",
                        PostingGeneration = movement.SourceLineId is null ? (int?)null : movement.PostingGeneration ?? 1,
                        PostingLeg = movement.SourceLineId is null ? (int?)null : movement.PostingLeg ?? 1,
                        OriginalId = movement.StockTransactionId
                    }, tx);
            }

            tx.Commit();
            return true;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task<bool> UpdateAsync(Purchase entity)
    {
        using var connection = OpenTenant();
        using var tx = connection.BeginTransaction();
        try
        {
            var oldItems = (await Sql.QueryAsync<PurchaseItem>(connection,
                "SELECT * FROM dbo.PurchaseItem WHERE PurchaseId = @PurchaseId", new { entity.PurchaseId }, tx)).ToList();
            var header = await Sql.QuerySingleOrDefaultAsync<Purchase>(connection,
                "SELECT * FROM dbo.Purchase WHERE PurchaseId = @PurchaseId", new { entity.PurchaseId }, tx);
            if (header == null) return false;

            const string sqlH = @"
                UPDATE dbo.Purchase SET
                    BranchId = @BranchId, WarehouseId = @WarehouseId, SupplierId = @SupplierId,
                    PurchaseNumber = @PurchaseNumber, PurchaseDate = @PurchaseDate,
                    SupplierInvoiceNumber = @SupplierInvoiceNumber, SupplierInvoiceDate = @SupplierInvoiceDate,
                    SupplierPONumber = @SupplierPONumber, ReferenceNumber = @ReferenceNumber,
                    CurrencyId = @CurrencyId, PurchaseTypeId = @PurchaseTypeId,
                    AccountingYearId = @AccountingYearId, TaxId = @TaxId, PriceListId = @PriceListId, IsGSTInclusive = @IsGSTInclusive,
                    TotalGrossAmount = @TotalGrossAmount, TotalDiscountAmount = @TotalDiscountAmount,
                    TotalTaxableAmount = @TotalTaxableAmount, TotalTaxAmount = @TotalTaxAmount,
                    TotalCessAmount = @TotalCessAmount, TotalRoundOff = @TotalRoundOff,
                    GrandTotal = @GrandTotal, PaidAmount = @PaidAmount, BalanceAmount = @BalanceAmount,
                    PaymentTypeID = @PaymentTypeID, PaymentMethodID = @PaymentMethodID, StatusID = @StatusID,
                    Remarks = @Remarks, UpdatedByUserID = @UpdatedByUserID, UpdatedAt = SYSUTCDATETIME()
                WHERE PurchaseId = @PurchaseId;";
            await Sql.ExecuteAsync(connection, sqlH, entity, tx);

            // Reverse previously posted stock, then re-post new quantities (delta-safe).
            foreach (var old in oldItems)
            {
                await Sql.ExecuteAsync(connection,
                    @"UPDATE dbo.Stock SET Quantity = Quantity - @qty, AvailableQuantity = AvailableQuantity - @qty,
                      UpdatedAt = SYSUTCDATETIME()
                      WHERE CompanyId=@CompanyId AND BranchId=@BranchId AND WarehouseId=@WarehouseId
                        AND ProductId=@ProductId AND UnitId=@UnitId",
                    new { header.CompanyId, header.BranchId, header.WarehouseId, old.ProductId, old.UnitID, qty = old.Quantity }, tx);
            }
            await Sql.ExecuteAsync(connection,
                "DELETE FROM dbo.StockTransaction WHERE ReferenceType = 'PURCHASE' AND ReferenceId = @PurchaseId",
                new { entity.PurchaseId }, tx);

            await Sql.ExecuteAsync(connection, "DELETE FROM dbo.PurchaseItem WHERE PurchaseId = @PurchaseId", new { entity.PurchaseId }, tx);

            foreach (var item in entity.Items)
            {
                item.PurchaseId = entity.PurchaseId;
                const string sqlI = @"
                    INSERT INTO dbo.PurchaseItem
                    (
                        PurchaseId, ProductId, ProductCodeSnapshot, ProductNameSnapshot, BrandID, CategoryID,
                        SubCategoryID, UnitID, UnitNameSnapshot, HSNID, HSNCodeSnapshot, BarcodeSnapshot,
                        Quantity, FreeQuantity, PurchaseRate, MRP, RetailPrice, WholesalePrice, SaleRate,
                        DiscountPercentage, DiscountAmount, IsGSTInclusive, TaxableValue, GSTRate, GSTAmount,
                        CGSTRate, CGSTAmount, SGSTRate, SGSTAmount, IGSTRate, IGSTAmount, CESSRate, CESSAmount,
                        LineTotal, ManufacturingDate, ExpiryDate, Remarks,
                        TaxId, CessId, OrderedQuantity, ReceivedQuantity, ReturnedQuantity, RemainingQuantity,
                        PurchaseOrderId, PurchaseOrderItemId, GRNId, BatchNumber, SerialNumber
                    )
                    VALUES
                    (
                        @PurchaseId, @ProductId, @ProductCodeSnapshot, @ProductNameSnapshot, @BrandID, @CategoryID,
                        @SubCategoryID, @UnitID, @UnitNameSnapshot, @HSNID, @HSNCodeSnapshot, @BarcodeSnapshot,
                        @Quantity, @FreeQuantity, @PurchaseRate, @MRP, @RetailPrice, @WholesalePrice, @SaleRate,
                        @DiscountPercentage, @DiscountAmount, @IsGSTInclusive, @TaxableValue, @GSTRate, @GSTAmount,
                        @CGSTRate, @CGSTAmount, @SGSTRate, @SGSTAmount, @IGSTRate, @IGSTAmount, @CESSRate, @CESSAmount,
                        @LineTotal, @ManufacturingDate, @ExpiryDate, @Remarks,
                        @TaxId, @CessId, @OrderedQuantity, @ReceivedQuantity, @ReturnedQuantity, @RemainingQuantity,
                        @PurchaseOrderId, @PurchaseOrderItemId, @GRNId, @BatchNumber, @SerialNumber
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);";
                await Sql.QuerySingleOrDefaultAsync<long>(connection, sqlI, item, tx);
                await UpdateStockAsync(connection, tx, entity, item);
            }

            tx.Commit();
            return true;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task<bool> DeleteAsync(long id)
    {
        using var connection = OpenTenant();
        using var tx = connection.BeginTransaction();
        try
        {
            var header = await Sql.QuerySingleOrDefaultAsync<Purchase>(connection,
                "SELECT * FROM dbo.Purchase WHERE PurchaseId = @id", new { id }, tx);
            if (header == null) return false;
            var items = (await Sql.QueryAsync<PurchaseItem>(connection,
                "SELECT * FROM dbo.PurchaseItem WHERE PurchaseId = @id", new { id }, tx)).ToList();

            // Reverse posted stock before hard delete.
            foreach (var item in items)
            {
                await Sql.ExecuteAsync(connection,
                    @"UPDATE dbo.Stock SET Quantity = Quantity - @qty, AvailableQuantity = AvailableQuantity - @qty,
                      UpdatedAt = SYSUTCDATETIME()
                      WHERE CompanyId=@CompanyId AND BranchId=@BranchId AND WarehouseId=@WarehouseId
                        AND ProductId=@ProductId AND UnitId=@UnitId",
                    new { header.CompanyId, header.BranchId, header.WarehouseId, item.ProductId, item.UnitID, qty = item.Quantity }, tx);
            }
            await Sql.ExecuteAsync(connection,
                "DELETE FROM dbo.StockTransaction WHERE ReferenceType = 'PURCHASE' AND ReferenceId = @id", new { id }, tx);
            await Sql.ExecuteAsync(connection, "DELETE FROM dbo.PurchaseItem WHERE PurchaseId = @id", new { id }, tx);
            var ok = await Sql.ExecuteAsync(connection, "DELETE FROM dbo.Purchase WHERE PurchaseId = @id", new { id }, tx) > 0;
            tx.Commit();
            return ok;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }
}
