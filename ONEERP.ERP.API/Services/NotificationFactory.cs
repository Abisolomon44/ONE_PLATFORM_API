using System.Globalization;
using ONEERP.ERP.API.Models;

namespace ONEERP.ERP.API.Services;

/// <summary>
/// A notification about to be persisted. Built only by trusted server-side
/// code: the actor, company and recipients are never taken from a request body.
/// </summary>
public class NotificationRequest
{
    public long CompanyId { get; set; }
    public long? BranchId { get; set; }
    public string NotificationType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Severity { get; set; } = NotificationSeverities.Info;
    public string SourceModule { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }

    /// <summary>
    /// Natural key of the business event. A repeat publish with the same key
    /// for the same company is a no-op, which makes retries safe.
    /// </summary>
    public string? DedupeKey { get; set; }

    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>
    /// Optional explicit recipient list. When null the eligible company users
    /// (holders of notifications.view) are resolved from the database.
    /// </summary>
    public IReadOnlyCollection<int>? RecipientUserIds { get; set; }
}

/// <summary>
/// Which delivery channels are actually configured in this deployment.
///
/// Only in-app delivery exists: no SMTP/API mail provider and no SMS gateway
/// is configured anywhere in this repository, so the email/SMS preference
/// columns are persisted but never act on. Change these flags only when a
/// provider is genuinely wired up.
/// </summary>
public static class NotificationChannels
{
    public const bool InAppConfigured = true;
    public const bool EmailConfigured = false;
    public const bool SmsConfigured = false;
}

/// <summary>Type metadata: display label, owning module and default severity.</summary>
public record NotificationTypeInfo(
    string Type,
    string Label,
    string SourceModule,
    string DefaultSeverity);

public static class NotificationCatalogue
{
    public static readonly IReadOnlyList<NotificationTypeInfo> All = new List<NotificationTypeInfo>
    {
        new(NotificationTypes.SalesInvoiceCreated, "Sales invoice created", NotificationModules.Sales, NotificationSeverities.Info),
        new(NotificationTypes.SalesPaymentReceived, "Payment received", NotificationModules.Sales, NotificationSeverities.Success),
        new(NotificationTypes.SalesReturnCompleted, "Sales return completed", NotificationModules.Sales, NotificationSeverities.Info),

        new(NotificationTypes.PurchaseCreated, "Purchase created", NotificationModules.Purchase, NotificationSeverities.Info),
        new(NotificationTypes.PurchaseOrderStatusChanged, "Purchase order status changed", NotificationModules.Purchase, NotificationSeverities.Info),
        new(NotificationTypes.PurchaseReturnCompleted, "Purchase return completed", NotificationModules.Purchase, NotificationSeverities.Info),
        new(NotificationTypes.GoodsReceiptCreated, "Goods receipt created", NotificationModules.Purchase, NotificationSeverities.Info),

        new(NotificationTypes.LowStock, "Low stock", NotificationModules.Inventory, NotificationSeverities.Warning),
        new(NotificationTypes.OutOfStock, "Out of stock", NotificationModules.Inventory, NotificationSeverities.Critical),
        new(NotificationTypes.StockAdjustmentPosted, "Stock adjustment posted", NotificationModules.Inventory, NotificationSeverities.Info),
        new(NotificationTypes.StockTransferStatusChanged, "Stock transfer status changed", NotificationModules.Inventory, NotificationSeverities.Info),
        new(NotificationTypes.StockCountPosted, "Stock count posted", NotificationModules.Inventory, NotificationSeverities.Info),
        new(NotificationTypes.OpeningStockPosted, "Opening stock posted", NotificationModules.Inventory, NotificationSeverities.Info),

        new(NotificationTypes.PasswordChanged, "Password changed", NotificationModules.Security, NotificationSeverities.Warning),
        new(NotificationTypes.BackgroundOperationFailed, "Background operation failed", NotificationModules.System, NotificationSeverities.Critical),
        new(NotificationTypes.PlatformAnnouncement, "Platform announcement", NotificationModules.System, NotificationSeverities.Info)
    };

    public static NotificationTypeInfo? Find(string? type)
        => All.FirstOrDefault(t => string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase));

    public static string LabelFor(string? type) => Find(type)?.Label ?? "Notification";

    public static string ModuleFor(string? type)
        => Find(type)?.SourceModule ?? NotificationModules.System;

    public static string SeverityFor(string? type)
        => Find(type)?.DefaultSeverity ?? NotificationSeverities.Info;
}

/// <summary>
/// Builds the notification payload for each integrated business event.
///
/// Kept as pure static functions so the titles, severities and — most
/// importantly — the dedupe keys are unit-testable without a database.
/// </summary>
public static class NotificationFactory
{
    private static string Money(decimal value)
        => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string HourBucket(DateTime utc) => utc.ToString("yyyyMMddHH", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- sales

    public static NotificationRequest SalesInvoiceCreated(
        long companyId, long? branchId, long invoiceId, string invoiceNo,
        decimal grandTotal, int lineCount, string? customerName)
    {
        var customer = string.IsNullOrWhiteSpace(customerName) ? "the customer" : customerName!.Trim();
        return new NotificationRequest
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.SalesInvoiceCreated,
            Title = $"Invoice {invoiceNo} posted",
            Message = $"Sales invoice {invoiceNo} for {customer} was posted with a total of {Money(grandTotal)} ({lineCount} line(s)).",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Sales,
            EntityType = "SalesInvoice",
            EntityId = invoiceId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"sales.invoice.created:{invoiceId}"
        };
    }

    public static NotificationRequest SalesPaymentReceived(
        long companyId, long? branchId, long invoiceId, string invoiceNo,
        decimal paidAmount, decimal balanceAmount, string? customerName)
    {
        var customer = string.IsNullOrWhiteSpace(customerName) ? "the customer" : customerName!.Trim();
        return new NotificationRequest
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.SalesPaymentReceived,
            Title = $"Payment received for {invoiceNo}",
            Message = $"{Money(paidAmount)} was received from {customer} against invoice {invoiceNo}. Balance: {Money(balanceAmount)}.",
            Severity = NotificationSeverities.Success,
            SourceModule = NotificationModules.Sales,
            EntityType = "SalesInvoice",
            EntityId = invoiceId.ToString(CultureInfo.InvariantCulture),
            // One notification per resulting payment position, so a retried
            // request cannot double-notify but a genuine new payment can.
            DedupeKey = $"sales.payment.received:{invoiceId}:{Money(paidAmount)}"
        };
    }

    public static NotificationRequest SalesReturnCompleted(
        long companyId, long? branchId, long returnId, string returnNo, decimal total)
        => new()
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.SalesReturnCompleted,
            Title = $"Sales return {returnNo} completed",
            Message = $"Sales return {returnNo} was completed for {Money(total)}.",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Sales,
            EntityType = "SalesReturn",
            EntityId = returnId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"sales.return.completed:{returnId}"
        };

    // ------------------------------------------------------------- purchase

    public static NotificationRequest PurchaseCreated(
        long companyId, long? branchId, long purchaseId, string purchaseNumber,
        decimal grandTotal, string? supplierName)
    {
        var supplier = string.IsNullOrWhiteSpace(supplierName) ? "the supplier" : supplierName!.Trim();
        return new NotificationRequest
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.PurchaseCreated,
            Title = $"Purchase {purchaseNumber} recorded",
            Message = $"Purchase {purchaseNumber} from {supplier} was recorded with a total of {Money(grandTotal)}.",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Purchase,
            EntityType = "Purchase",
            EntityId = purchaseId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"purchase.created:{purchaseId}"
        };
    }

    public static NotificationRequest PurchaseOrderStatusChanged(
        long companyId, long? branchId, long orderId, string orderNumber, string status)
        => new()
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.PurchaseOrderStatusChanged,
            Title = $"Order {orderNumber} is {status}",
            Message = $"Purchase order {orderNumber} moved to status {status}.",
            // Negative outcomes are surfaced as warnings so they stand out in an
            // inbox full of informational postings.
            Severity = string.Equals(status, "APPROVED", StringComparison.OrdinalIgnoreCase)
                ? NotificationSeverities.Success
                : string.Equals(status, "REJECTED", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase)
                    ? NotificationSeverities.Warning
                    : NotificationSeverities.Info,
            SourceModule = NotificationModules.Purchase,
            EntityType = "PurchaseOrder",
            EntityId = orderId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"purchase.order.status:{orderId}:{status.ToUpperInvariant()}"
        };

    public static NotificationRequest GoodsReceiptCreated(
        long companyId, long? branchId, long receiptId, string receiptNumber, int lineCount)
        => new()
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.GoodsReceiptCreated,
            Title = $"Goods receipt {receiptNumber} created",
            Message = $"Goods receipt {receiptNumber} was created with {lineCount} line(s).",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Purchase,
            EntityType = "GoodsReceipt",
            EntityId = receiptId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"purchase.grn.created:{receiptId}"
        };

    public static NotificationRequest PurchaseReturnCompleted(
        long companyId, long? branchId, long returnId, string returnNo, decimal total)
        => new()
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.PurchaseReturnCompleted,
            Title = $"Purchase return {returnNo} completed",
            Message = $"Purchase return {returnNo} was completed for {Money(total)}.",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Purchase,
            EntityType = "PurchaseReturn",
            EntityId = returnId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"purchase.return.completed:{returnId}"
        };

    // ------------------------------------------------------------ inventory

    /// <summary>
    /// Low/out-of-stock alerts are bucketed by hour: a busy sales day cannot
    /// create one notification per sale for the same product, but the state is
    /// still re-announced later if it persists.
    /// </summary>
    public static NotificationRequest StockAlert(
        long companyId, long? branchId, long productId, string productCode, string productName,
        decimal availableQuantity, decimal reorderLevel, DateTime occurredAtUtc)
    {
        var outOfStock = availableQuantity <= 0;
        var bucket = HourBucket(occurredAtUtc);
        return new NotificationRequest
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = outOfStock ? NotificationTypes.OutOfStock : NotificationTypes.LowStock,
            Title = outOfStock
                ? $"{productCode} is out of stock"
                : $"{productCode} is below its reorder level",
            Message = outOfStock
                ? $"{productName} ({productCode}) has no available stock. Reorder level: {Money(reorderLevel)}."
                : $"{productName} ({productCode}) has {Money(availableQuantity)} available, at or below the reorder level of {Money(reorderLevel)}.",
            Severity = outOfStock ? NotificationSeverities.Critical : NotificationSeverities.Warning,
            SourceModule = NotificationModules.Inventory,
            EntityType = "Product",
            EntityId = productId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"inventory.{(outOfStock ? "outofstock" : "lowstock")}:{productId}:{bucket}"
        };
    }

    public static NotificationRequest StockAdjustmentPosted(
        long companyId, long? branchId, long adjustmentId, string adjustmentNumber, int lineCount)
        => new()
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.StockAdjustmentPosted,
            Title = $"Adjustment {adjustmentNumber} posted",
            Message = $"Stock adjustment {adjustmentNumber} was posted with {lineCount} line(s).",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Inventory,
            EntityType = "StockAdjustment",
            EntityId = adjustmentId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"inventory.adjustment.posted:{adjustmentId}"
        };

    public static NotificationRequest StockTransferStatusChanged(
        long companyId, long? branchId, long transferId, string transferNumber, string status)
        => new()
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.StockTransferStatusChanged,
            Title = $"Transfer {transferNumber} is {status}",
            Message = $"Stock transfer {transferNumber} moved to status {status}.",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Inventory,
            EntityType = "StockTransfer",
            EntityId = transferId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"inventory.transfer.status:{transferId}:{status.ToUpperInvariant()}"
        };

    public static NotificationRequest StockCountPosted(
        long companyId, long? branchId, long countId, string countNumber, int lineCount)
        => new()
        {
            CompanyId = companyId,
            BranchId = branchId,
            NotificationType = NotificationTypes.StockCountPosted,
            Title = $"Stock count {countNumber} posted",
            Message = $"Stock count {countNumber} was posted and reconciled over {lineCount} line(s).",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Inventory,
            EntityType = "StockCount",
            EntityId = countId.ToString(CultureInfo.InvariantCulture),
            DedupeKey = $"inventory.count.posted:{countId}"
        };

    public static NotificationRequest OpeningStockPosted(
        long companyId, int lineCount, DateTime occurredAtUtc)
        => new()
        {
            CompanyId = companyId,
            NotificationType = NotificationTypes.OpeningStockPosted,
            Title = "Opening stock posted",
            Message = $"Opening stock was posted for {lineCount} line(s).",
            Severity = NotificationSeverities.Info,
            SourceModule = NotificationModules.Inventory,
            EntityType = "StockOpening",
            // Opening stock has no document id; the hour bucket keeps a retry
            // of the same posting from double-notifying.
            DedupeKey = $"inventory.opening.posted:{companyId}:{HourBucket(occurredAtUtc)}"
        };

    // ------------------------------------------------------------- security

    public static NotificationRequest PasswordChanged(int userId, string username, DateTime occurredAtUtc)
        => new()
        {
            CompanyId = 0,
            NotificationType = NotificationTypes.PasswordChanged,
            Title = "Your password was changed",
            Message = $"The password for {username} was changed. If this was not you, contact an administrator immediately.",
            Severity = NotificationSeverities.Warning,
            SourceModule = NotificationModules.Security,
            EntityType = "User",
            EntityId = userId.ToString(CultureInfo.InvariantCulture),
            // Delivered only to the affected user (see RecipientUserIds).
            RecipientUserIds = new[] { userId },
            DedupeKey = $"security.password.changed:{userId}:{occurredAtUtc:yyyyMMddHHmmss}"
        };
}
