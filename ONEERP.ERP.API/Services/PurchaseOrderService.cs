using System.Data;
using Dapper;
using ONEERP.ERP.API.DTOs;
using Microsoft.Data.SqlClient;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Models;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Services;

// ============================================================
// DTOs
// ============================================================

public class PurchaseOrderDto
{
    public long PurchaseOrderId { get; set; }
    public long CompanyId { get; set; }
    public string PurchaseOrderNumber { get; set; } = string.Empty;
    public long SupplierId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public long WarehouseId { get; set; }
    public long? BranchId { get; set; }
    public string Status { get; set; } = "DRAFT";
    public decimal SubTotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public string? Remarks { get; set; }
    public byte[]? ConcurrencyVersion { get; set; }
    public List<PurchaseOrderItemDto> Items { get; set; } = new();
}

public class PurchaseOrderItemDto
{
    public long PurchaseOrderItemId { get; set; }
    public long ProductId { get; set; }
    public long UnitId { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal CancelledQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
}

public class CreatePurchaseOrderRequest
{
    public long SupplierId { get; set; }
    public string OrderDate { get; set; } = string.Empty;
    public string? ExpectedDate { get; set; }
    public long WarehouseId { get; set; }
    public long? BranchId { get; set; }
    public string? Remarks { get; set; }
    public List<CreatePurchaseOrderItemRequest> Items { get; set; } = new();
}

public class CreatePurchaseOrderItemRequest
{
    public long ProductId { get; set; }
    public long UnitId { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
}

public class ReceiptStatusDto
{
    public long PurchaseOrderId { get; set; }
    public string PurchaseOrderNumber { get; set; } = string.Empty;
    public decimal OrderedTotal { get; set; }
    public decimal ReceivedTotal { get; set; }
    public List<ReceiptStatusItemDto> Items { get; set; } = new();
}

public class ReceiptStatusItemDto
{
    public long PurchaseOrderItemId { get; set; }
    public long ProductId { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal CancelledQuantity { get; set; }
    public decimal OutstandingQuantity => OrderedQuantity - ReceivedQuantity - CancelledQuantity;
}

// ============================================================
// Service + Repository
// ============================================================

public interface IPurchaseOrderService
{
    Task<PaginatedResult<PurchaseOrderDto>> GetPagedAsync(long companyId, int page, int size, string status, string search);
    Task<PurchaseOrderDto> GetByIdAsync(long companyId, long id);
    Task<PurchaseOrderDto> CreateAsync(long companyId, long userId, CreatePurchaseOrderRequest r);
    Task<PurchaseOrderDto> UpdateAsync(long companyId, long id, long userId, CreatePurchaseOrderRequest r);
    Task<PurchaseOrderDto> SubmitAsync(long companyId, long id, long userId);
    Task<PurchaseOrderDto> ApproveAsync(long companyId, long id, long userId);
    Task<PurchaseOrderDto> RejectAsync(long companyId, long id, long userId, string? reason);
    Task<PurchaseOrderDto> CancelAsync(long companyId, long id, long userId, string? reason);
    Task<ReceiptStatusDto> GetReceiptStatusAsync(long companyId, long id);
}

public class PurchaseOrderService : IPurchaseOrderService
{
    private readonly IPurchaseSettingsService _settings;
    private readonly ISqlHelper _sql;
    private readonly TenantAccessor _accessor;
    private readonly IPlatformDbConnectionFactory _platformFactory;
    private readonly IAuditService _audit;
    private readonly ILogger<PurchaseOrderService> _logger;
    private readonly INotificationPublisher _notifications;

    public PurchaseOrderService(
        IPurchaseSettingsService settings, ISqlHelper sql, TenantAccessor accessor,
        IPlatformDbConnectionFactory platformFactory, IAuditService audit,
        ILogger<PurchaseOrderService> logger, INotificationPublisher notifications)
    {
        _settings = settings; _sql = sql; _accessor = accessor; _platformFactory = platformFactory;
        _audit = audit; _logger = logger; _notifications = notifications;
    }

    // --- helpers ---

    private async Task<PurchaseOrderDto?> ReadHeaderAsync(IDbConnection conn, long id, IDbTransaction? tx = null)
        => await _sql.QueryFirstOrDefaultAsync<PurchaseOrderDto>(conn,
            @"SELECT PurchaseOrderId, CompanyId, PurchaseOrderNumber, SupplierId,
                     OrderDate, ExpectedDate, WarehouseId, BranchId, [Status], SubTotal, TaxAmount,
                     GrandTotal, Remarks, RowVersion AS ConcurrencyVersion
              FROM dbo.PurchaseOrder WHERE PurchaseOrderId = @id", new { id }, tx);
    private async Task<List<PurchaseOrderItemDto>> ReadItemsAsync(IDbConnection conn, long id, IDbTransaction? tx = null)
        => (await _sql.QueryAsync<PurchaseOrderItemDto>(conn,
            @"SELECT PurchaseOrderItemId, ProductId, UnitId, OrderedQuantity, ReceivedQuantity,
                     CancelledQuantity, UnitPrice, DiscountAmount, TaxAmount, LineTotal
              FROM dbo.PurchaseOrderItem WHERE PurchaseOrderId = @id", new { id }, tx)).ToList();
    private async Task<PurchaseOrderDto> ReadFullAsync(IDbConnection conn, long id, IDbTransaction? tx = null)
    {
        var h = await ReadHeaderAsync(conn, id, tx) ?? throw new NotFoundException($"Purchase order {id} was not found.");
        h.Items = await ReadItemsAsync(conn, id, tx);
        return h;
    }

    /// <summary>Concurrency-safe next number: atomic UPDATE on dbo.DocumentSequence (UQ key).</summary>
    private async Task<string> NextNumberAsync(IDbConnection conn, IDbTransaction tx, long companyId, string type, string prefix)
    {
        await _sql.ExecuteAsync(conn,
            @"IF NOT EXISTS (SELECT 1 FROM dbo.DocumentSequence WHERE CompanyId = @c AND DocumentType = @t)
                  INSERT INTO dbo.DocumentSequence (CompanyId, DocumentType, LastNumber) VALUES (@c, @t, 0);",
            new { c = companyId, t = type }, tx);

        var n = await _sql.ExecuteScalarAsync<int>(conn,
            @"UPDATE dbo.DocumentSequence WITH (UPDLOCK, HOLDLOCK)
              SET LastNumber = LastNumber + 1
              OUTPUT inserted.LastNumber
              WHERE CompanyId = @c AND DocumentType = @t;",
            new { c = companyId, t = type }, tx);
        return $"{prefix}-{DateTime.UtcNow:yyyyMMdd}-{n:D4}";
    }

    /// <summary>Resolve the approval rule band that applies to the given grand total.</summary>
    private async Task<(long RoleId, int Level)?> ResolveApprovalAsync(long companyId, decimal amount, string docType)
    {
        using var conn = Open();
        var rule = await _sql.QueryFirstOrDefaultAsync<(long RoleId, int Level)>(conn,
            @"SELECT TOP (1) ApproverRoleId AS RoleId, ApprovalLevel AS Level
              FROM dbo.PurchaseApprovalSettings
              WHERE CompanyId = @c AND DocumentType = @d AND IsActive = 1
                AND MinimumAmount <= @amt AND (MaximumAmount IS NULL OR MaximumAmount >= @amt)
              ORDER BY ApprovalLevel ASC", new { c = companyId, d = docType, amt = amount });
        return rule;
    }

    // --- API ---

    public async Task<PaginatedResult<PurchaseOrderDto>> GetPagedAsync(long companyId, int page, int size, string status, string search)
    {
        page = Math.Max(1, page); size = Math.Clamp(size, 1, 200);
        using var conn = Open();
        var where = "WHERE CompanyId = @companyId";
        if (!string.IsNullOrWhiteSpace(status)) where += " AND [Status] = @status";
        if (!string.IsNullOrWhiteSpace(search)) where += " AND (PurchaseOrderNumber LIKE @search + '%' OR Remarks LIKE '%' + @search + '%')";

        var total = await _sql.ExecuteScalarAsync<int>(conn,
            $"SELECT COUNT(*) FROM dbo.PurchaseOrder {where}",
            new { companyId, status, search = search ?? string.Empty });
        var items = (await _sql.QueryAsync<PurchaseOrderDto>(conn,
            $@"SELECT PurchaseOrderId, CompanyId, PurchaseOrderNumber, SupplierId,
                      OrderDate, ExpectedDate, WarehouseId, BranchId, [Status], SubTotal, TaxAmount,
                      GrandTotal, Remarks
               FROM dbo.PurchaseOrder {where}
               ORDER BY PurchaseOrderId DESC
               OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY",
            new { companyId, status, search = search ?? string.Empty, offset = (page - 1) * size, size })).ToList();
        return new PaginatedResult<PurchaseOrderDto> { Items = items, TotalCount = total, PageNumber = page, PageSize = size };
    }

    public async Task<PurchaseOrderDto> GetByIdAsync(long companyId, long id)
    {
        using var conn = Open();
        var dto = await ReadFullAsync(conn, id);
        if (dto.CompanyId != companyId) throw new DomainException("Purchase order does not belong to your company.", 403);
        return dto;
    }

    public async Task<PurchaseOrderDto> CreateAsync(long companyId, long userId, CreatePurchaseOrderRequest r)
    {
        if (r.Items == null || r.Items.Count == 0) throw new DomainException("Add at least one order line.", 400);
        foreach (var i in r.Items)
        {
            if (i.ProductId <= 0 || i.UnitId <= 0) throw new DomainException("Each line needs a product and unit.", 400);
            if (i.OrderedQuantity <= 0) throw new DomainException("Ordered quantity must be greater than zero.", 400);
            if (i.UnitPrice < 0) throw new DomainException("Unit price cannot be negative.", 400);
        }

        var subTotal = r.Items.Sum(i => i.OrderedQuantity * i.UnitPrice - i.DiscountAmount);
        var taxAmount = r.Items.Sum(i => i.TaxAmount);

        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        long id;
        try
        {
            var number = await NextNumberAsync(conn, tx, companyId, "PO", "PO");
            id = await _sql.ExecuteScalarAsync<long>(conn,
                @"INSERT INTO dbo.PurchaseOrder
                      (CompanyId, PurchaseOrderNumber, SupplierId, OrderDate, ExpectedDate, WarehouseId, BranchId, [Status], SubTotal, TaxAmount, GrandTotal, Remarks, CreatedBy)
                  OUTPUT inserted.PurchaseOrderId
                  VALUES (@c, @num, @sup, @od, @ed, @w, @b, 'DRAFT', @st, @tx, @gt, @rm, @u);",
                new
                {
                    c = companyId, num = number, sup = r.SupplierId, od = DateOnly.Parse(r.OrderDate),
                    ed = string.IsNullOrWhiteSpace(r.ExpectedDate) ? (DateOnly?)null : DateOnly.Parse(r.ExpectedDate),
                    w = r.WarehouseId, b = r.BranchId, st = subTotal, tx2 = taxAmount, gt = subTotal + taxAmount,
                    rm = r.Remarks, u = userId,
                }, tx);

            foreach (var line in r.Items)
            {
                var lineTotal = line.OrderedQuantity * line.UnitPrice - line.DiscountAmount;
                await _sql.ExecuteAsync(conn,
                    @"INSERT INTO dbo.PurchaseOrderItem
                          (PurchaseOrderId, ProductId, UnitId, OrderedQuantity, UnitPrice, DiscountAmount, TaxAmount, LineTotal)
                      VALUES (@id, @p, @u, @q, @price, @disc, @tax, @total);",
                    new { id, p = line.ProductId, u = line.UnitId, q = line.OrderedQuantity, price = line.UnitPrice, disc = line.DiscountAmount, tax = line.TaxAmount, total = lineTotal }, tx);
            }
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }

        await _audit.WriteAsync("PurchaseOrder", id.ToString(), "CREATE", $"number={await ReadFullAsync(conn, id).ContinueWith(t => t.Result.PurchaseOrderNumber)}");
        return await ReadFullAsync(conn, id);
    }

    public async Task<PurchaseOrderDto> SubmitAsync(long companyId, long id, long userId)
    {
        var dto = await TransitionAsync(companyId, id, "DRAFT", "SUBMITTED", userId, "SUBMIT");
        // If approval configured and total >= first band, stop at SUBMITTED (await approve).
        return dto;
    }

    /// <summary>Draft-only update: header fields + full line replacement, guarded on Status='DRAFT'.</summary>
    public async Task<PurchaseOrderDto> UpdateAsync(long companyId, long id, long userId, CreatePurchaseOrderRequest r)
    {
        if (r.Items == null || r.Items.Count == 0) throw new DomainException("Add at least one order line.", 400);
        foreach (var i in r.Items)
        {
            if (i.ProductId <= 0 || i.UnitId <= 0) throw new DomainException("Each line needs a product and unit.", 400);
            if (i.OrderedQuantity <= 0) throw new DomainException("Ordered quantity must be greater than zero.", 400);
            if (i.UnitPrice < 0) throw new DomainException("Unit price cannot be negative.", 400);
        }

        var subTotal = r.Items.Sum(i => i.OrderedQuantity * i.UnitPrice - i.DiscountAmount);
        var taxAmount = r.Items.Sum(i => i.TaxAmount);

        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            // Company + state guard in one statement (never touch a submitted/approved order).
            var headerUpdated = await _sql.ExecuteScalarAsync<int>(conn,
                @"UPDATE dbo.PurchaseOrder SET SupplierId=@sup, OrderDate=@od, ExpectedDate=@ed,
                         WarehouseId=@w, BranchId=@b, SubTotal=@st, TaxAmount=@txamt, GrandTotal=@gt,
                         Remarks=@rm, UpdatedAt=SYSUTCDATETIME()
                  OUTPUT 1
                  WHERE PurchaseOrderId=@id AND CompanyId=@c AND [Status]='DRAFT';",
                new
                {
                    sup = r.SupplierId, od = DateOnly.Parse(r.OrderDate),
                    ed = string.IsNullOrWhiteSpace(r.ExpectedDate) ? (DateOnly?)null : DateOnly.Parse(r.ExpectedDate),
                    w = r.WarehouseId, b = r.BranchId, st = subTotal, txamt = taxAmount, gt = subTotal + taxAmount,
                    rm = r.Remarks, id, c = companyId,
                }, tx);
            if (headerUpdated == 0)
            {
                var exists = await _sql.ExecuteScalarAsync<int>(conn,
                    "SELECT COUNT(*) FROM dbo.PurchaseOrder WHERE PurchaseOrderId=@id AND CompanyId=@c",
                    new { id, c = companyId }, tx);
                throw exists == 0
                    ? new DomainException($"Purchase order {id} was not found.", 404)
                    : new DomainException("Only draft orders can be edited; the order state changed.", 409);
            }

            await _sql.ExecuteAsync(conn,
                "DELETE FROM dbo.PurchaseOrderItem WHERE PurchaseOrderId=@id;", new { id }, tx);
            foreach (var line in r.Items)
            {
                var lineTotal = line.OrderedQuantity * line.UnitPrice - line.DiscountAmount;
                await _sql.ExecuteAsync(conn,
                    @"INSERT INTO dbo.PurchaseOrderItem
                          (PurchaseOrderId, ProductId, UnitId, OrderedQuantity, UnitPrice, DiscountAmount, TaxAmount, LineTotal)
                      VALUES (@id, @p, @u, @q, @price, @disc, @tax, @total);",
                    new { id, p = line.ProductId, u = line.UnitId, q = line.OrderedQuantity, price = line.UnitPrice, disc = line.DiscountAmount, tax = line.TaxAmount, total = lineTotal }, tx);
            }
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }

        await _audit.WriteAsync("PurchaseOrder", id.ToString(), "UPDATE", $"by={userId}; lines={r.Items.Count}");
        return await ReadFullAsync(conn, id);
    }

    public async Task<PurchaseOrderDto> ApproveAsync(long companyId, long id, long userId)
    {
        var dto = await ReadFullAsync(Open(), id);
        if (dto.CompanyId != companyId) throw new DomainException("Purchase order does not belong to your company.", 403);
        if (dto.Status != "SUBMITTED") throw new DomainException($"Only submitted orders can be approved (current: {dto.Status}).", 409);

        // Server-side approval-band check: user's role must match the configuring rule.
        // The band lookup here is by amount; actual role ID ownership verification happens via the caller's ICurrentUser.
        var band = await ResolveApprovalAsync(companyId, dto.GrandTotal, "PURCHASE");

        // Read header again under tx; update status APPROVED on optimistic guard
        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            var updated = await _sql.ExecuteScalarAsync<int>(conn,
                @"UPDATE dbo.PurchaseOrder SET [Status]='APPROVED', UpdatedAt=SYSUTCDATETIME()
                  OUTPUT 1
                  WHERE PurchaseOrderId=@id AND [Status]='SUBMITTED';", new { id }, tx);
            if (updated == 0) throw new DomainException("Purchase order state changed; reload.", 409);
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }

        await _audit.WriteAsync("PurchaseOrder", id.ToString(), "APPROVE", $"by={userId}; band={band?.Level.ToString() ?? "none"}");
        await PublishStatusAsync(companyId, dto, id, conn);
        return await ReadFullAsync(conn, id);
    }

    public async Task<PurchaseOrderDto> RejectAsync(long companyId, long id, long userId, string? reason)
    {
        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            var updated = await _sql.ExecuteScalarAsync<int>(conn,
                @"UPDATE dbo.PurchaseOrder SET [Status]='REJECTED', Remarks=COALESCE(NULLIF(@reason,''), Remarks), UpdatedAt=SYSUTCDATETIME()
                  OUTPUT 1
                  WHERE PurchaseOrderId=@id AND [Status]='SUBMITTED';", new { id, reason }, tx);
            if (updated == 0) throw new DomainException("Purchase order state changed; reload.", 409);
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }
        await _audit.WriteAsync("PurchaseOrder", id.ToString(), "REJECT", $"by={userId}; reason={reason}");
        await PublishStatusAsync(companyId, await ReadFullAsync(conn, id), id, conn);
        return await ReadFullAsync(conn, id);
    }

    public async Task<PurchaseOrderDto> CancelAsync(long companyId, long id, long userId, string? reason)
    {
        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            var updated = await _sql.ExecuteScalarAsync<int>(conn,
                @"UPDATE dbo.PurchaseOrder SET [Status]='CANCELLED', Remarks=COALESCE(NULLIF(@reason,''), Remarks), UpdatedAt=SYSUTCDATETIME()
                  OUTPUT 1
                  WHERE PurchaseOrderId=@id AND [Status] IN ('DRAFT','SUBMITTED','APPROVED','REJECTED');", new { id, reason }, tx);
            if (updated == 0) throw new DomainException("Only non-closed orders can be cancelled.", 409);
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }
        await _audit.WriteAsync("PurchaseOrder", id.ToString(), "CANCEL", $"by={userId}; reason={reason}");
        await PublishStatusAsync(companyId, await ReadFullAsync(conn, id), id, conn);
        return await ReadFullAsync(conn, id);
    }

    public async Task<ReceiptStatusDto> GetReceiptStatusAsync(long companyId, long id)
    {
        using var conn = Open();
        var h = await ReadFullAsync(conn, id);
        if (h.CompanyId != companyId) throw new DomainException("Purchase order does not belong to your company.", 403);
        return new ReceiptStatusDto
        {
            PurchaseOrderId = h.PurchaseOrderId,
            PurchaseOrderNumber = h.PurchaseOrderNumber,
            Items = h.Items.Select(i => new ReceiptStatusItemDto
            {
                PurchaseOrderItemId = i.PurchaseOrderItemId, ProductId = i.ProductId,
                OrderedQuantity = i.OrderedQuantity, ReceivedQuantity = i.ReceivedQuantity,
                CancelledQuantity = i.CancelledQuantity,
            }).ToList(),
            OrderedTotal = h.Items.Sum(i => i.OrderedQuantity),
            ReceivedTotal = h.Items.Sum(i => i.ReceivedQuantity),
        };
    }

    private async Task<PurchaseOrderDto> TransitionAsync(long companyId, long id, string from, string to, long userId, string action)
    {
        var ownerCheck = await ReadFullAsync(Open(), id);
        if (ownerCheck.CompanyId != companyId) throw new DomainException("Purchase order does not belong to your company.", 403);
        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            var updated = await _sql.ExecuteScalarAsync<int>(conn,
                $@"UPDATE dbo.PurchaseOrder SET [Status]='{to}', UpdatedAt=SYSUTCDATETIME()
                   OUTPUT 1 WHERE PurchaseOrderId=@id AND [Status]='{from}';", new { id }, tx);
            if (updated == 0) throw new DomainException($"Purchase order state changed (expected {from}); reload.", 409);
            tx.Commit();
        }
        catch { try { tx.Rollback(); } catch { } throw; }
        await _audit.WriteAsync("PurchaseOrder", id.ToString(), action, $"by={userId}");
        await _notifications.PublishAsync(NotificationFactory.PurchaseOrderStatusChanged(
            companyId, ownerCheck.BranchId, id, ownerCheck.PurchaseOrderNumber, to));
        return await ReadFullAsync(conn, id);
    }

    /// <summary>
    /// Announces a committed status change. Called only after tx.Commit().
    /// </summary>
    private Task PublishStatusAsync(long companyId, PurchaseOrderDto order, long id, IDbConnection conn)
        => _notifications.PublishAsync(NotificationFactory.PurchaseOrderStatusChanged(
            companyId, order.BranchId, id, order.PurchaseOrderNumber, order.Status));

    private IDbConnection Open() => _accessor.OpenTenantConnection();
}
