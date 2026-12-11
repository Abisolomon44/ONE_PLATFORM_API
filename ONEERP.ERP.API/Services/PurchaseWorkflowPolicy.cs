using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Services;

/// <summary>
/// Pure purchase-workflow policy rules, extracted from PurchaseSettingsService /
/// PurchaseService so they can be unit-tested without a database.
/// These are the server-side gates the frontend cannot bypass.
/// </summary>
public static class PurchaseWorkflowPolicy
{
    public const string ModeBilling = "BILLING";
    public const string ModeErp = "ERP";

    /// <summary>
    /// BILLING mode must not carry ERP-only flags. Mutates the request in place
    /// (same behaviour the settings endpoint always had) and returns it.
    /// </summary>
    public static T NormalizeForMode<T>(T request, string mode) where T : class, IPurchaseWorkflowFlags
    {
        if (mode == ModeBilling)
        {
            request.RequirePurchaseOrder = false;
            request.RequireGoodsReceipt = false;
            request.RequireInvoiceMatching = false;
            request.AllowPartialReceipt = false;
            request.AllowExcessReceipt = false;
        }
        return request;
    }

    public static void ValidateTolerance(decimal excessReceiptTolerancePercent)
    {
        if (excessReceiptTolerancePercent < 0 || excessReceiptTolerancePercent > 100)
            throw new DomainException("Excess tolerance must be between 0 and 100 percent.", 400);
    }

    /// <summary>
    /// Returns an error message when a direct (Billing Mode style) purchase bill
    /// must be blocked for this company, or null when it is allowed.
    /// </summary>
    public static string? ValidateDirectBill(PurchaseSettingsDto? settings)
    {
        if (settings is null) return null; // no row -> system defaults (Billing, unrestricted)
        if (settings.PurchaseWorkflowMode != ModeErp) return null; // Billing mode keeps legacy flow

        if (settings.RequirePurchaseOrder)
            return "This company runs Purchase in ERP mode with mandatory purchase orders. " +
                   "Create and approve a Purchase Order, receive via GRN, then enter the invoice.";
        if (settings.RequireGoodsReceipt)
            return "This company requires a Goods Receipt before the purchase bill can be posted. Post the GRN first.";
        if (settings.RequirePurchaseApproval)
            return "Direct purchase posting is disabled because purchase approval is required. " +
                   "Submit the document through the approval workflow.";
        return null;
    }

    /// <summary>Approval amount-band sanity checks (per document type).</summary>
    public static void ValidateApprovalRules(IEnumerable<(string DocumentType, int ApprovalLevel, decimal MinimumAmount, decimal? MaximumAmount)> rules)
    {
        foreach (var group in rules.GroupBy(r => r.DocumentType))
        {
            var ordered = group.OrderBy(r => r.ApprovalLevel).ToList();
            for (int i = 0; i < ordered.Count; i++)
            {
                var rule = ordered[i];
                if (rule.ApprovalLevel <= 0)
                    throw new DomainException("Approval levels must start at 1.", 400);
                if (i > 0 && rule.MinimumAmount < ordered[i - 1].MinimumAmount)
                    throw new DomainException("Approval rules must have non-decreasing MinimumAmount per level order.", 400);
                if (rule.MaximumAmount.HasValue && rule.MaximumAmount.Value < rule.MinimumAmount)
                    throw new DomainException("MaximumAmount must be >= MinimumAmount.", 400);
            }
        }
    }
}

/// <summary>Flags shared by create/update settings requests for policy normalization.</summary>
public interface IPurchaseWorkflowFlags
{
    bool RequirePurchaseOrder { get; set; }
    bool RequireGoodsReceipt { get; set; }
    bool RequireInvoiceMatching { get; set; }
    bool AllowPartialReceipt { get; set; }
    bool AllowExcessReceipt { get; set; }
}
