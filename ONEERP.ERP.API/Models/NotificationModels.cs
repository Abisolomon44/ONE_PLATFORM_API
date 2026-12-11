namespace ONEERP.ERP.API.Models;

/// <summary>
/// One notification event, shared by every recipient. Read/archive state is
/// stored per user in <see cref="UserNotification"/>.
/// </summary>
public class Notification
{
    public long NotificationId { get; set; }
    public long CompanyId { get; set; }
    public long? BranchId { get; set; }
    public string NotificationType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    /// <summary>Info | Success | Warning | Critical</summary>
    public string Severity { get; set; } = NotificationSeverities.Info;
    public string SourceModule { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? DedupeKey { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public class UserNotification
{
    public long UserNotificationId { get; set; }
    public long NotificationId { get; set; }
    public int UserId { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class NotificationPreference
{
    public int UserId { get; set; }
    public string NotificationType { get; set; } = string.Empty;
    public bool InAppEnabled { get; set; } = true;
    public bool EmailEnabled { get; set; }
    public bool SmsEnabled { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Severity vocabulary. Must match CK_Notifications_Severity.</summary>
public static class NotificationSeverities
{
    public const string Info = "Info";
    public const string Success = "Success";
    public const string Warning = "Warning";
    public const string Critical = "Critical";

    public static readonly string[] All = { Info, Success, Warning, Critical };

    public static bool IsSupported(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && All.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Normalises to the stored casing, or returns null when unsupported.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = All.FirstOrDefault(s => string.Equals(s, value.Trim(), StringComparison.OrdinalIgnoreCase));
        return match;
    }
}

/// <summary>
/// Notification type catalogue. Each constant is a stable code that is stored
/// in the database and referenced by preferences, so it must not be renamed.
/// </summary>
public static class NotificationTypes
{
    // Sales
    public const string SalesInvoiceCreated = "Sales.InvoiceCreated";
    public const string SalesPaymentReceived = "Sales.PaymentReceived";
    public const string SalesReturnCompleted = "Sales.ReturnCompleted";

    // Purchase
    public const string PurchaseCreated = "Purchase.Created";
    public const string PurchaseOrderStatusChanged = "Purchase.OrderStatusChanged";
    public const string PurchaseReturnCompleted = "Purchase.ReturnCompleted";
    public const string GoodsReceiptCreated = "Purchase.GoodsReceiptCreated";

    // Inventory
    public const string LowStock = "Inventory.LowStock";
    public const string OutOfStock = "Inventory.OutOfStock";
    public const string StockAdjustmentPosted = "Inventory.AdjustmentPosted";
    public const string StockTransferStatusChanged = "Inventory.TransferStatusChanged";
    public const string StockCountPosted = "Inventory.CountPosted";
    public const string OpeningStockPosted = "Inventory.OpeningStockPosted";

    // Security
    public const string PasswordChanged = "Security.PasswordChanged";

    // System
    public const string BackgroundOperationFailed = "System.BackgroundOperationFailed";
    public const string PlatformAnnouncement = "System.PlatformAnnouncement";

    public static readonly string[] All =
    {
        SalesInvoiceCreated, SalesPaymentReceived, SalesReturnCompleted,
        PurchaseCreated, PurchaseOrderStatusChanged, PurchaseReturnCompleted, GoodsReceiptCreated,
        LowStock, OutOfStock, StockAdjustmentPosted, StockTransferStatusChanged,
        StockCountPosted, OpeningStockPosted,
        PasswordChanged,
        BackgroundOperationFailed, PlatformAnnouncement
    };

    public static bool IsSupported(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && All.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}

/// <summary>Source module codes reused from the audit vocabulary.</summary>
public static class NotificationModules
{
    public const string Sales = "SALES";
    public const string Purchase = "PURCHASE";
    public const string Inventory = "INVENTORY";
    public const string Security = "SECURITY";
    public const string System = "SYSTEM";

    public static readonly string[] All = { Sales, Purchase, Inventory, Security, System };
}
