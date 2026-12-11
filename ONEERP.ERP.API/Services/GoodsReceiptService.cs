using System.Data;
using Dapper;
using ONEERP.ERP.API.DTOs;
using Microsoft.Data.SqlClient;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Models;
using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Services;

// ============================================================
// DTOs
// ============================================================

public class GoodsReceiptDto
{
    public long GoodsReceiptId { get; set; }
    public long CompanyId { get; set; }
    public string GRNNumber { get; set; } = string.Empty;
    public long? PurchaseOrderId { get; set; }
    public long SupplierId { get; set; }
    public long WarehouseId { get; set; }
    public long? BranchId { get; set; }
    public DateOnly ReceiptDate { get; set; }
    public string Status { get; set; } = "DRAFT";
    public DateTime? PostedAt { get; set; }
    public long? PostedBy { get; set; }
    public string? Remarks { get; set; }
    public byte[]? ConcurrencyVersion { get; set; }
    public List<GoodsReceiptItemDto> Items { get; set; } = new();
}

public class GoodsReceiptItemDto
{
    public long GoodsReceiptItemId { get; set; }
    public long? PurchaseOrderItemId { get; set; }
    public long ProductId { get; set; }
    public long UnitId { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal AcceptedQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public decimal UnitCost { get; set; }
}

public class CreateGoodsReceiptRequest
{
    public long? PurchaseOrderId { get; set; }
    public long SupplierId { get; set; }
    public long WarehouseId { get; set; }
    public long? BranchId { get; set; }
    public string ReceiptDate { get; set; } = string.Empty;
    public string? Remarks { get; set; }
    public List<CreateGoodsReceiptItemRequest> Items { get; set; } = new();
}

public class CreateGoodsReceiptItemRequest
{
    public long? PurchaseOrderItemId { get; set; }
    public long ProductId { get; set; }
    public long UnitId { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal AcceptedQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public decimal UnitCost { get; set; }
}

public class InvoiceMatchingDto
{
    public long PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public long? PurchaseOrderId { get; set; }
    public List<MatchingLineDto> Lines { get; set; } = new();
    public bool MatchOk { get; set; }
    public List<string> Mismatches { get; set; } = new();
}

public class MatchingLineDto
{
    public long PurchaseItemId { get; set; }
    public long ProductId { get; set; }
    public decimal BilledQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal OrderedQuantity { get; set; }
    public string MatchState { get; set; } = "OK";
}

// ============================================================
// Service + Repository
// ============================================================

public interface IGoodsReceiptService
{
    Task<PaginatedResult<GoodsReceiptDto>> GetPagedAsync(long companyId, int page, int size, string status);
    Task<GoodsReceiptDto> GetByIdAsync(long companyId, long id);
    Task<GoodsReceiptDto> CreateAsync(long companyId, long userId, CreateGoodsReceiptRequest r);
    Task<GoodsReceiptDto> UpdateAsync(long companyId, long id, long userId, CreateGoodsReceiptRequest r);
    Task<GoodsReceiptDto> PostAsync(long companyId, long id, long userId);
    Task<GoodsReceiptDto> CancelAsync(long companyId, long id, long userId, string? reason);
    Task<InvoiceMatchingDto> GetMatchingAsync(long companyId, long purchaseId);
}

public class GoodsReceiptService : IGoodsReceiptService
{
    private readonly IPurchaseSettingsService _settings;
    private readonly ISqlHelper _sql;
    private readonly TenantAccessor _accessor;
    private readonly IPlatformDbConnectionFactory _platformFactory;
    private readonly IAuditService _audit;
    private readonly ILogger<GoodsReceiptService> _logger;
    private readonly INotificationPublisher _notifications;

    public GoodsReceiptService(
        IPurchaseSettingsService settings, ISqlHelper sql, TenantAccessor accessor,
        IPlatformDbConnectionFactory platformFactory, IAuditService audit,
        ILogger<GoodsReceiptService> logger, INotificationPublisher notifications)
    {
        _settings = settings; _sql = sql; _accessor = accessor; _platformFactory = platformFactory;
        _audit = audit; _logger = logger; _notifications = notifications;
    }

    private IDbConnection Open() => _accessor.OpenTenantConnection();

    private async Task<GoodsReceiptDto?> ReadHeaderAsync(IDbConnection conn, long id, IDbTransaction? tx = null)
        => await _sql.QueryFirstOrDefaultAsync<GoodsReceiptDto>(conn,
            @"SELECT GoodsReceiptId, CompanyId, GRNNumber, PurchaseOrderId, SupplierId, WarehouseId,
                     BranchId, ReceiptDate, [Status], PostedAt, PostedBy, Remarks, RowVersion AS ConcurrencyVersion
              FROM dbo.GoodsReceipt WHERE GoodsReceiptId = @id", new { id }, tx);
    private async Task<List<GoodsReceiptItemDto>> ReadItemsAsync(IDbConnection conn, long id, IDbTransaction? tx = null)
        => (await _sql.QueryAsync<GoodsReceiptItemDto>(conn,
            @"SELECT GoodsReceiptItemId, PurchaseOrderItemId, ProductId, UnitId, ReceivedQuantity,
                     AcceptedQuantity, RejectedQuantity, UnitCost
              FROM dbo.GoodsReceiptItem WHERE GoodsReceiptId = @id", new { id }, tx)).ToList();
    private async Task<GoodsReceiptDto> ReadFullAsync(IDbConnection conn, long id, IDbTransaction? tx = null)
    {
        var h = await ReadHeaderAsync(conn, id, tx) ?? throw new NotFoundException($"GRN {id} was not found.");
        h.Items = await ReadItemsAsync(conn, id, tx);
        return h;
    }

    private async Task<string> NextNumberAsync(IDbConnection conn, IDbTransaction tx, long companyId)
    {
        await _sql.ExecuteAsync(conn,
            @"IF NOT EXISTS (SELECT 1 FROM dbo.DocumentSequence WHERE CompanyId = @c AND DocumentType = 'GRN')
                  INSERT INTO dbo.DocumentSequence (CompanyId, DocumentType, LastNumber) VALUES (@c, 'GRN', 0);",
            new { c = companyId }, tx);
        var n = await _sql.ExecuteScalarAsync<int>(conn,
            @"UPDATE dbo.DocumentSequence WITH (UPDLOCK, HOLDLOCK)
              SET LastNumber = LastNumber + 1 OUTPUT inserted.LastNumber
              WHERE CompanyId = @c AND DocumentType = 'GRN';", new { c = companyId }, tx);
        return $"GRN-{DateTime.UtcNow:yyyyMMdd}-{n:D4}";
    }

    public async Task<PaginatedResult<GoodsReceiptDto>> GetPagedAsync(long companyId, int page, int size, string status)
    {
        page = Math.Max(1, page); size = Math.Clamp(size, 1, 200);
        using var conn = Open();
        var where = "WHERE CompanyId = @companyId";
        if (!string.IsNullOrWhiteSpace(status)) where += " AND [Status] = @status";
        var total = await _sql.ExecuteScalarAsync<int>(conn,
            $"SELECT COUNT(*) FROM dbo.GoodsReceipt {where}", new { companyId, status });
        var items = (await _sql.QueryAsync<GoodsReceiptDto>(conn,
            $@"SELECT GoodsReceiptId, CompanyId, GRNNumber, PurchaseOrderId, SupplierId, WarehouseId,
                      BranchId, ReceiptDate, [Status], PostedAt, PostedBy, Remarks
               FROM dbo.GoodsReceipt {where}
               ORDER BY GoodsReceiptId DESC OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY",
            new { companyId, status, offset = (page - 1) * size, size })).ToList();
        return new PaginatedResult<GoodsReceiptDto> { Items = items, TotalCount = total, PageNumber = page, PageSize = size };
    }

    public async Task<GoodsReceiptDto> GetByIdAsync(long companyId, long id)
    {
        using var conn = Open();
        var dto = await ReadFullAsync(conn, id);
        if (dto.CompanyId != companyId) throw new DomainException("GRN does not belong to your company.", 403);
        return dto;
    }

    public async Task<GoodsReceiptDto> CreateAsync(long companyId, long userId, CreateGoodsReceiptRequest r)
    {
        var settings = await _settings.GetEffectiveAsync(companyId);

        if (r.Items == null || r.Items.Count == 0) throw new DomainException("Add at least one receipt line.", 400);
        foreach (var i in r.Items)
        {
            if (i.ProductId <= 0 || i.UnitId <= 0) throw new DomainException("Each line needs a product and unit.", 400);
            if (i.ReceivedQuantity < 0 || i.AcceptedQuantity < 0 || i.RejectedQuantity < 0)
                throw new DomainException("Receipt quantities cannot be negative.", 400);
            if (i.AcceptedQuantity + i.RejectedQuantity > i.ReceivedQuantity)
                throw new DomainException("Accepted + rejected cannot exceed received quantity.", 400);
        }

        var allowPartial = settings?.AllowPartialReceipt ?? true;
        var allowExcess = settings?.AllowExcessReceipt ?? false;
        var excessTolerancePct = settings?.ExcessReceiptTolerancePercent ?? 5.0m;
        var requirePO = settings?.RequirePurchaseOrder ?? false;
        var requireGRN = settings?.RequireGoodsReceipt ?? false;

        // Policy gates (server-side, not client)
        if (requirePO && r.PurchaseOrderId is null)
            throw new DomainException("This company requires a purchase order for every receipt. Provide PurchaseOrderId.", 409);
        if (settings?.PurchaseWorkflowMode == "BILLING" && r.PurchaseOrderId is not null)
            throw new DomainException("GRN against a PO is an ERP-mode workflow; this company uses Billing mode.", 409);

        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        long id;
        string number = string.Empty;
        try
        {
            await ValidateAgainstPoAsync(conn, tx, companyId, r, settings, excludeGrnId: null);

            number = await NextNumberAsync(conn, tx, companyId);
            id = await _sql.ExecuteScalarAsync<long>(conn,
                @"INSERT INTO dbo.GoodsReceipt
                      (CompanyId, GRNNumber, PurchaseOrderId, SupplierId, WarehouseId, BranchId, ReceiptDate, [Status], Remarks, CreatedBy)
                  OUTPUT inserted.GoodsReceiptId
                  VALUES (@c, @num, @po, @sup, @w, @b, @date, 'DRAFT', @rm, @u);",
                new { c = companyId, num = number, po = r.PurchaseOrderId, sup = r.SupplierId, w = r.WarehouseId, b = r.BranchId, date = DateOnly.Parse(r.ReceiptDate), rm = r.Remarks, u = userId }, tx);
            foreach (var line in r.Items)
            {
                await _sql.ExecuteAsync(conn,
                    @"INSERT INTO dbo.GoodsReceiptItem
                          (GoodsReceiptId, PurchaseOrderItemId, ProductId, UnitId, ReceivedQuantity, AcceptedQuantity, RejectedQuantity, UnitCost)
                      VALUES (@id, @poItem, @p, @u, @recv, @acc, @rej, @cost);",
                    new { id, poItem = line.PurchaseOrderItemId, p = line.ProductId, u = line.UnitId, recv = line.ReceivedQuantity, acc = line.AcceptedQuantity, rej = line.RejectedQuantity, cost = line.UnitCost }, tx);
            }
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }

        await _audit.WriteAsync("GoodsReceipt", id.ToString(), "CREATE", $"number={number}");

        // Raised after tx.Commit(): a failed receipt cannot announce itself.
        await _notifications.PublishAsync(NotificationFactory.GoodsReceiptCreated(
            companyId, r.BranchId, id, number, r.Items.Count));

        return await ReadFullAsync(conn, id);
    }

    public async Task<GoodsReceiptDto> UpdateAsync(long companyId, long id, long userId, CreateGoodsReceiptRequest r)
    {
        var settings = await _settings.GetEffectiveAsync(companyId);
        ValidateReceiptLines(r);
        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            var current = await _sql.QueryFirstOrDefaultAsync<GoodsReceiptDto>(conn,
                "SELECT GoodsReceiptId, CompanyId, [Status] FROM dbo.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE GoodsReceiptId=@id",
                new { id }, tx) ?? throw new NotFoundException($"GRN {id} was not found.");
            if (current.CompanyId != companyId) throw new DomainException("GRN does not belong to your company.", 403);
            if (current.Status != "DRAFT") throw new DomainException("Only a DRAFT goods receipt can be updated.", 409);
            await ValidateAgainstPoAsync(conn, tx, companyId, r, settings, id);
            var changed = await _sql.ExecuteAsync(conn,
                @"UPDATE dbo.GoodsReceipt SET PurchaseOrderId=@po, SupplierId=@sup, WarehouseId=@w, BranchId=@b,
                         ReceiptDate=@date, Remarks=@rm, UpdatedAt=SYSUTCDATETIME()
                  WHERE GoodsReceiptId=@id AND CompanyId=@c AND [Status]='DRAFT';",
                new { id, c = companyId, po = r.PurchaseOrderId, sup = r.SupplierId, w = r.WarehouseId, b = r.BranchId,
                    date = DateOnly.Parse(r.ReceiptDate), rm = r.Remarks }, tx);
            if (changed != 1) throw new DomainException("Goods receipt changed while it was being updated.", 409);
            await _sql.ExecuteAsync(conn, "DELETE FROM dbo.GoodsReceiptItem WHERE GoodsReceiptId=@id", new { id }, tx);
            foreach (var line in r.Items)
                await _sql.ExecuteAsync(conn,
                    @"INSERT INTO dbo.GoodsReceiptItem
                      (GoodsReceiptId, PurchaseOrderItemId, ProductId, UnitId, ReceivedQuantity, AcceptedQuantity, RejectedQuantity, UnitCost)
                      VALUES (@id, @poItem, @p, @u, @recv, @acc, @rej, @cost);",
                    new { id, poItem = line.PurchaseOrderItemId, p = line.ProductId, u = line.UnitId,
                        recv = line.ReceivedQuantity, acc = line.AcceptedQuantity, rej = line.RejectedQuantity, cost = line.UnitCost }, tx);
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }
        await _audit.WriteAsync("GoodsReceipt", id.ToString(), "UPDATE", $"by={userId}");
        return await ReadFullAsync(conn, id);
    }

    private static void ValidateReceiptLines(CreateGoodsReceiptRequest r)
    {
        if (r.Items == null || r.Items.Count == 0) throw new DomainException("Add at least one receipt line.", 400);
        foreach (var line in r.Items)
        {
            if (line.ProductId <= 0 || line.UnitId <= 0) throw new DomainException("Each line needs a product and unit.", 400);
            if (line.ReceivedQuantity < 0 || line.AcceptedQuantity < 0 || line.RejectedQuantity < 0)
                throw new DomainException("Receipt quantities cannot be negative.", 400);
            if (line.AcceptedQuantity + line.RejectedQuantity > line.ReceivedQuantity)
                throw new DomainException("Accepted + rejected cannot exceed received quantity.", 400);
        }
    }

    private async Task ValidateAgainstPoAsync(IDbConnection conn, IDbTransaction tx, long companyId,
        CreateGoodsReceiptRequest request, PurchaseSettingsDto? settings, long? excludeGrnId)
    {
        if (request.PurchaseOrderId is null)
        {
            if (request.Items.Any(i => i.PurchaseOrderItemId is not null))
                throw new DomainException("A purchase order line requires a purchase order.", 400);
            return;
        }

        var po = await _sql.QueryFirstOrDefaultAsync<dynamic>(conn,
            @"SELECT PurchaseOrderId, SupplierId FROM dbo.PurchaseOrder WITH (UPDLOCK, HOLDLOCK)
              WHERE PurchaseOrderId=@po AND CompanyId=@c", new { po = request.PurchaseOrderId, c = companyId }, tx);
        if (po is null) throw new DomainException("Purchase order was not found for this company.", 404);
        long supplierId = (long)po.SupplierId;
        if (supplierId != request.SupplierId) throw new DomainException("Supplier does not match the purchase order.", 409);

        foreach (var line in request.Items)
        {
            if (line.PurchaseOrderItemId is null) continue;
            var ordered = await _sql.QueryFirstOrDefaultAsync<dynamic>(conn,
                @"SELECT poi.ProductId, poi.OrderedQuantity, poi.CancelledQuantity,
                         ISNULL((SELECT SUM(gri.AcceptedQuantity) FROM dbo.GoodsReceiptItem gri
                                 JOIN dbo.GoodsReceipt gr ON gr.GoodsReceiptId=gri.GoodsReceiptId
                                 WHERE gri.PurchaseOrderItemId=poi.PurchaseOrderItemId AND gr.[Status]='POSTED'
                                   AND (@exclude IS NULL OR gr.GoodsReceiptId<>@exclude)),0) AS ReceivedQuantity
                  FROM dbo.PurchaseOrderItem poi WITH (UPDLOCK, HOLDLOCK)
                  WHERE poi.PurchaseOrderItemId=@line AND poi.PurchaseOrderId=@po",
                new { line = line.PurchaseOrderItemId, po = request.PurchaseOrderId, exclude = excludeGrnId }, tx);
            if (ordered is null) throw new DomainException("Purchase order line does not belong to the selected order.", 409);
            if ((long)ordered.ProductId != line.ProductId) throw new DomainException("Product does not match the purchase order line.", 409);
            decimal remaining = (decimal)ordered.OrderedQuantity - (decimal)ordered.CancelledQuantity - (decimal)ordered.ReceivedQuantity;
            if (line.ReceivedQuantity > remaining && !(settings?.AllowExcessReceipt ?? false))
                throw new DomainException("Receipt quantity exceeds the remaining purchase order quantity.", 409);
        }
    }

    public async Task<GoodsReceiptDto> PostAsync(long companyId, long id, long userId)
    {
        var settings = await _settings.GetEffectiveAsync(companyId);
        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            var header = await ReadHeaderAsync(conn, id, tx) ?? throw new NotFoundException($"GRN {id} was not found.");
            if (header.CompanyId != companyId) throw new DomainException("GRN does not belong to your company.", 403);
            if (header.Status != "DRAFT") throw new DomainException($"GRN is {header.Status} and cannot be posted.", 409);

            var items = await ReadItemsAsync(conn, id, tx);
            foreach (var item in items)
            {
                // only accepted qty enters saleable stock; rejected follows disposition workflow (not in scope for stock)
                var delta = item.AcceptedQuantity;
                if (delta > 0)
                    await UpsertStockAndLedgerAsync(conn, tx, companyId, header.BranchId ?? 0, header.WarehouseId, item.ProductId, item.UnitId,
                        delta, item.UnitCost, "GRN", id, header.ReceiptDate.ToDateTime(TimeOnly.MinValue), $"GRN {header.GRNNumber}", userId);
            }
            // Bump OrderedQuantity vs Received on the PO items for receipt-status computations.
            foreach (var item in items.Where(i => i.PurchaseOrderItemId is not null))
            {
                await _sql.ExecuteAsync(conn,
                    @"UPDATE dbo.PurchaseOrderItem SET ReceivedQuantity = ReceivedQuantity + @delta WHERE PurchaseOrderItemId = @poItem;",
                    new { delta = item.AcceptedQuantity, poItem = item.PurchaseOrderItemId!.Value }, tx);
            }
            if (header.PurchaseOrderId is not null)
            {
                // Optionally close the PO when all ordered minus received is fully received
                var outstanding = await _sql.ExecuteScalarAsync<int>(conn,
                    @"SELECT COUNT(*) FROM dbo.PurchaseOrderItem
                      WHERE PurchaseOrderId = @po AND ReceivedQuantity < (OrderedQuantity - CancelledQuantity);",
                    new { po = header.PurchaseOrderId.Value }, tx);
                if (outstanding == 0)
                {
                    await _sql.ExecuteAsync(conn,
                        @"UPDATE dbo.PurchaseOrder SET [Status]='CLOSED', UpdatedAt=SYSUTCDATETIME() WHERE PurchaseOrderId=@po",
                        new { po = header.PurchaseOrderId.Value }, tx);
                }
                else
                {
                    await _sql.ExecuteAsync(conn,
                        @"UPDATE dbo.PurchaseOrder SET UpdatedAt=SYSUTCDATETIME() WHERE PurchaseOrderId=@po",
                        new { po = header.PurchaseOrderId.Value }, tx);
                }
            }
            await _sql.ExecuteAsync(conn,
                @"UPDATE dbo.GoodsReceipt SET [Status]='POSTED', PostedAt=SYSUTCDATETIME(), PostedBy=@uid,
                         UpdatedAt = SYSUTCDATETIME()
                  WHERE GoodsReceiptId=@id AND [Status]='DRAFT';", new { id, uid = userId }, tx);
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }

        await _audit.WriteAsync("GoodsReceipt", id.ToString(), "POST", $"by={userId}");
        return await ReadFullAsync(conn, id);
    }

    public async Task<GoodsReceiptDto> CancelAsync(long companyId, long id, long userId, string? reason)
    {
        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            var header = await ReadHeaderAsync(conn, id, tx) ?? throw new NotFoundException($"GRN {id} was not found.");
            if (header.CompanyId != companyId) throw new DomainException("GRN does not belong to your company.", 403);
            if (header.Status != "DRAFT")
            {
                if (header.Status != "POSTED")
                    throw new DomainException("Only DRAFT or POSTED can be cancelled.", 409);
                // For POSTED: write compensating negative stock + ledger rows and revert PO receipt quantities.
                var items = await ReadItemsAsync(conn, id, tx);
                foreach (var item in items)
                {
                    var delta = -item.AcceptedQuantity;
                    if (delta != 0)
                        await UpsertStockAndLedgerAsync(conn, tx, companyId, header.BranchId ?? 0, header.WarehouseId, item.ProductId, item.UnitId,
                            delta, item.UnitCost, "GRN_CANCEL", id, header.ReceiptDate.ToDateTime(TimeOnly.MinValue), $"GRN cancel {header.GRNNumber}" + (reason is null ? "" : $": {reason}"), userId);
                    if (item.PurchaseOrderItemId is not null)
                    {
                        await _sql.ExecuteAsync(conn,
                            @"UPDATE dbo.PurchaseOrderItem SET ReceivedQuantity = ReceivedQuantity - @delta WHERE PurchaseOrderItemId = @poItem;",
                            new { delta = item.AcceptedQuantity, poItem = item.PurchaseOrderItemId!.Value }, tx);
                    }
                }
            }
            await _sql.ExecuteAsync(conn,
                @"UPDATE dbo.GoodsReceipt SET [Status]='CANCELLED', Remarks=COALESCE(NULLIF(@reason,''), Remarks)
                  WHERE GoodsReceiptId=@id;", new { id, reason }, tx);
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }
        await _audit.WriteAsync("GoodsReceipt", id.ToString(), "CANCEL", $"by={userId}; reason={reason}");
        return await ReadFullAsync(conn, id);
    }

    public async Task<InvoiceMatchingDto> GetMatchingAsync(long companyId, long purchaseId)
    {
        using var conn = Open();
        var po = await _sql.QueryFirstOrDefaultAsync<InvoiceMatchingDto>(conn,
            @"SELECT p.PurchaseId, p.PurchaseNumber, MIN(poi.PurchaseOrderId) AS PurchaseOrderId
              FROM dbo.Purchase p
              LEFT JOIN dbo.PurchaseItem pi ON pi.PurchaseId = p.PurchaseId
              LEFT JOIN dbo.PurchaseOrderItem poi ON poi.ProductId = pi.ProductID AND poi.PurchaseOrderId = p.PurchaseOrderId
              WHERE p.PurchaseId = @pid AND p.CompanyId = @c
              GROUP BY p.PurchaseId, p.PurchaseNumber", new { pid = purchaseId, c = companyId })
            ?? throw new NotFoundException($"Purchase {purchaseId} not found.");

        var lines = (await _sql.QueryAsync<MatchingLineDto>(conn,
            @"SELECT pi.PurchaseItemId, pi.ProductID AS ProductId,
                     pi.Quantity AS BilledQuantity,
                     ISNULL(received.AcceptedQuantity,0) AS ReceivedQuantity,
                     ISNULL(ordered.OrderedQuantity,0) AS OrderedQuantity
              FROM dbo.PurchaseItem pi
              LEFT JOIN (SELECT grii.ProductId, SUM(grii.AcceptedQuantity) AS AcceptedQuantity
                         FROM dbo.GoodsReceiptItem grii
                         INNER JOIN dbo.GoodsReceipt g ON g.GoodsReceiptId = grii.GoodsReceiptId
                         WHERE g.[Status] = 'POSTED' AND g.CompanyId = @c
                         GROUP BY grii.ProductId) received ON received.ProductId = pi.ProductID
              LEFT JOIN (SELECT poi.ProductId, SUM(poi.OrderedQuantity) AS OrderedQuantity
                         FROM dbo.PurchaseOrderItem poi INNER JOIN dbo.PurchaseOrder po2 ON po2.PurchaseOrderId = poi.PurchaseOrderId
                         WHERE po2.CompanyId=@c GROUP BY poi.ProductId) ordered ON ordered.ProductId = pi.ProductID
              WHERE pi.PurchaseId = @pid", new { pid = purchaseId, c = companyId })).ToList();

        var mismatches = new List<string>();
        foreach (var l in lines)
        {
            if (l.BilledQuantity > l.ReceivedQuantity)
            {
                l.MatchState = "BILLED>RECEIVED";
                mismatches.Add($"Line {l.PurchaseItemId}: billed {l.BilledQuantity} but only {l.ReceivedQuantity} received.");
            }
        }
        po.Lines = lines;
        po.MatchOk = mismatches.Count == 0;
        po.Mismatches = mismatches;
        return po;
    }

    // Local copy of the shared inventory writer shape (single-writer convergence pending;
    // this mirrors InventoryRepository.UpsertStockAndLedgerAsync logic for GRN references).
    private static async Task UpsertStockAndLedgerAsync(IDbConnection conn, IDbTransaction tx,
        long companyId, long branchId, long warehouseId, long productId, long unitId,
        decimal delta, decimal rate, string referenceType, long referenceId, DateTime date, string? remarks, long userId)
    {
        if (delta == 0) return;
        if (delta < 0)
        {
            var available = await _clone(conn).QuerySingleOrDefaultAsync<decimal?>(
                @"SELECT AvailableQuantity FROM dbo.Stock WHERE CompanyId=@c AND BranchId=@b AND WarehouseId=@w AND ProductId=@p AND UnitId=@u",
                new { c = companyId, b = branchId, w = warehouseId, p = productId, u = unitId }, tx);
            if ((available ?? 0) + delta < -0.000001m)
                throw new DomainException($"Insufficient stock for product {productId} (available: {available ?? 0}).");
        }
        var updated = await conn.ExecuteAsync(
            @"UPDATE dbo.Stock SET Quantity = Quantity + @delta, AvailableQuantity = AvailableQuantity + @delta, UpdatedAt = SYSUTCDATETIME()
              WHERE CompanyId=@c AND BranchId=@b AND WarehouseId=@w AND ProductId=@p AND UnitId=@u",
            new { delta, c = companyId, b = branchId, w = warehouseId, p = productId, u = unitId }, tx);
        if (updated == 0)
        {
            if (delta < 0) throw new DomainException($"Insufficient stock for product {productId}.");
            await conn.ExecuteAsync(
                @"INSERT INTO dbo.Stock (CompanyId, BranchId, WarehouseId, ProductId, UnitId, Quantity, ReservedQuantity, AvailableQuantity)
                  VALUES (@c, @b, @w, @p, @u, @delta, 0, @delta)",
                new { delta, c = companyId, b = branchId, w = warehouseId, p = productId, u = unitId }, tx);
        }
        await conn.ExecuteAsync(
            @"INSERT INTO dbo.StockTransaction
              (CompanyId, BranchId, WarehouseId, ProductId, UnitId, TransactionType, ReferenceType, ReferenceId,
               QuantityIn, QuantityOut, Rate, BalanceQuantity, TransactionDate, Remarks, CreatedByUserID)
              VALUES (@c, @b, @w, @p, @u, @tt, @rt, @rid, @qtyIn, @qtyOut, @rate,
               (SELECT ISNULL(Quantity,0) FROM dbo.Stock WHERE CompanyId=@c AND BranchId=@b AND WarehouseId=@w AND ProductId=@p AND UnitId=@u),
               @date, @remarks, @userId)",
            new
            {
                c = companyId, b = branchId, w = warehouseId, p = productId, u = unitId,
                tt = delta > 0 ? "IN" : "OUT", rt = referenceType, rid = referenceId,
                qtyIn = delta > 0 ? delta : 0m, qtyOut = delta < 0 ? -delta : 0m,
                rate, date, remarks, userId
            }, tx);
    }

    private static IDbConnection _clone(IDbConnection c) => c;
}
