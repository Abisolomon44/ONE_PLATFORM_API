using System.Data;
using System.Data.Common;
using Dapper;
using Microsoft.Data.SqlClient;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Services;

// ============================================================
// DTOs
// ============================================================

public class PurchaseSettingsDto
{
    public long CompanyId { get; set; }
    public string PurchaseWorkflowMode { get; set; } = "BILLING";
    public bool RequirePurchaseOrder { get; set; }
    public bool RequireGoodsReceipt { get; set; }
    public bool RequirePurchaseApproval { get; set; }
    public bool RequireInvoiceMatching { get; set; }
    public bool AllowPartialReceipt { get; set; } = true;
    public bool AllowExcessReceipt { get; set; }
    public decimal ExcessReceiptTolerancePercent { get; set; } = 5.0m;
    public bool EnableLandedCost { get; set; }
    public bool RequireReturnApproval { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>Base64 rowversion token for optimistic concurrency.</summary>
    public byte[]? ConcurrencyVersion { get; set; }
}

public class UpdatePurchaseSettingsRequest : IPurchaseWorkflowFlags
{
    public string PurchaseWorkflowMode { get; set; } = "BILLING";
    public bool RequirePurchaseOrder { get; set; }
    public bool RequireGoodsReceipt { get; set; }
    public bool RequirePurchaseApproval { get; set; }
    public bool RequireInvoiceMatching { get; set; }
    public bool AllowPartialReceipt { get; set; } = true;
    public bool AllowExcessReceipt { get; set; }
    public decimal ExcessReceiptTolerancePercent { get; set; } = 5.0m;
    public bool EnableLandedCost { get; set; }
    public bool RequireReturnApproval { get; set; }
    public byte[]? ConcurrencyVersion { get; set; }
}

public class ApprovalRuleDto
{
    public long ApprovalSettingId { get; set; }
    public string DocumentType { get; set; } = "PURCHASE";
    public int ApprovalLevel { get; set; }
    public decimal MinimumAmount { get; set; }
    public decimal? MaximumAmount { get; set; }
    public long ApproverRoleId { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertApprovalRuleRequest
{
    public long ApprovalSettingId { get; set; }
    public string DocumentType { get; set; } = "PURCHASE";
    public int ApprovalLevel { get; set; }
    public decimal MinimumAmount { get; set; }
    public decimal? MaximumAmount { get; set; }
    public long ApproverRoleId { get; set; }
    public bool IsActive { get; set; }
}

// ============================================================
// Service contract
// ============================================================

public interface IPurchaseSettingsService
{
    Task<PurchaseSettingsDto> GetAsync(long companyId, CancellationToken ct = default);
    Task<PurchaseSettingsDto> UpdateAsync(long companyId, UpdatePurchaseSettingsRequest request, long userId, CancellationToken ct = default);
    Task<IReadOnlyList<ApprovalRuleDto>> GetRulesAsync(long companyId, CancellationToken ct = default);
    Task<IReadOnlyList<ApprovalRuleDto>> SaveRulesAsync(long companyId, List<UpsertApprovalRuleRequest> rules, long userId, CancellationToken ct = default);
    Task DeleteRuleAsync(long companyId, long ruleId, long userId, CancellationToken ct = default);

    /// <summary>Cached read used by the purchase write path. Returns null when no row (defaults apply).</summary>
    Task<PurchaseSettingsDto?> GetEffectiveAsync(long companyId, CancellationToken ct = default);
}

// ============================================================
// Implementation
// ============================================================

public class PurchaseSettingsService : IPurchaseSettingsService
{
    private readonly IApplicationSettingRepository _appSettings;   // legacy ApplicationSettings (reuse, not duplicate)
    private readonly ISqlHelper _sql;
    private readonly TenantAccessor _accessor;
    private readonly IPlatformDbConnectionFactory _platformFactory;
    private readonly IAuditService _audit;
    private readonly ILogger<PurchaseSettingsService> _logger;

    public PurchaseSettingsService(
        IApplicationSettingRepository appSettings,
        ISqlHelper sql,
        TenantAccessor accessor,
        IPlatformDbConnectionFactory platformFactory,
        IAuditService audit,
        ILogger<PurchaseSettingsService> logger)
    {
        _appSettings = appSettings;
        _sql = sql;
        _accessor = accessor;
        _platformFactory = platformFactory;
        _audit = audit;
        _logger = logger;
    }

    public async Task<PurchaseSettingsDto?> GetEffectiveAsync(long companyId, CancellationToken ct = default)
    {
        using var conn = Open();
        var row = await _sql.QueryFirstOrDefaultAsync<PurchaseSettingsDto>(conn,
            @"SELECT CompanyId, PurchaseWorkflowMode AS PurchaseWorkflowMode,
                     RequirePurchaseOrder, RequireGoodsReceipt, RequirePurchaseApproval,
                     RequireInvoiceMatching, AllowPartialReceipt, AllowExcessReceipt,
                     ExcessReceiptTolerancePercent, EnableLandedCost, RequireReturnApproval,
                     CreatedAt, UpdatedAt, RowVersion AS ConcurrencyVersion
              FROM dbo.PurchaseSettings WHERE CompanyId = @companyId", new { companyId });
        return row;
    }

    public async Task<PurchaseSettingsDto> GetAsync(long companyId, CancellationToken ct = default)
    {
        var dto = await GetEffectiveAsync(companyId, ct);
        if (dto is not null) return dto;

        // Default BILLING configuration (also produced by migration backfill).
        return new PurchaseSettingsDto { CompanyId = companyId };
    }

    public async Task<PurchaseSettingsDto> UpdateAsync(long companyId, UpdatePurchaseSettingsRequest r, long userId, CancellationToken ct = default)
    {
        // ERP gating: ERP-only flags must not be enabled in BILLING mode (server-enforced).
        PurchaseWorkflowPolicy.NormalizeForMode(r, r.PurchaseWorkflowMode);
        PurchaseWorkflowPolicy.ValidateTolerance(r.ExcessReceiptTolerancePercent);

        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            // Concurrency: only update when RowVersion matches the caller's view.
            var updated = await _sql.ExecuteScalarAsync<int>(conn,
                @"UPDATE dbo.PurchaseSettings SET
                      PurchaseWorkflowMode = @mode,
                      RequirePurchaseOrder = @rpo, RequireGoodsReceipt = @rgr,
                      RequirePurchaseApproval = @rpa, RequireInvoiceMatching = @rim,
                      AllowPartialReceipt = @apr, AllowExcessReceipt = @aer,
                      ExcessReceiptTolerancePercent = @ert, EnableLandedCost = @elc,
                      RequireReturnApproval = @rra,
                      UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @uid
                  WHERE CompanyId = @companyId
                    AND (@rv IS NULL OR RowVersion = @rv);
                SELECT @@ROWCOUNT;",
                new
                {
                    companyId, uid = userId, mode = r.PurchaseWorkflowMode,
                    rpo = r.RequirePurchaseOrder, rgr = r.RequireGoodsReceipt,
                    rpa = r.RequirePurchaseApproval, rim = r.RequireInvoiceMatching,
                    apr = r.AllowPartialReceipt, aer = r.AllowExcessReceipt,
                    ert = r.ExcessReceiptTolerancePercent, elc = r.EnableLandedCost,
                    rra = r.RequireReturnApproval,
                    rv = r.ConcurrencyVersion is null ? (object)DBNull.Value : (object)r.ConcurrencyVersion,
                }, tx);

            if (updated == 0)
                throw new DomainException(
                    "Purchase settings were changed by someone else. Reload and reapply your changes.", 409);

            tx.Commit();
        }
        catch
        {
            try { tx.Rollback(); } catch { /* connection may already be torn down */ }
            throw;
        }

        await _audit.WriteAsync("PurchaseSettings", companyId.ToString(), "UPDATE",
            $"mode={r.PurchaseWorkflowMode}; rpo={r.RequirePurchaseOrder}; rgr={r.RequireGoodsReceipt}; rpa={r.RequirePurchaseApproval}");

        return await GetAsync(companyId, ct);
    }

    public async Task<IReadOnlyList<ApprovalRuleDto>> GetRulesAsync(long companyId, CancellationToken ct = default)
    {
        using var conn = Open();
        var rows = await _sql.QueryAsync<ApprovalRuleDto>(conn,
            @"SELECT ApprovalSettingId, DocumentType, ApprovalLevel, MinimumAmount,
                     MaximumAmount, ApproverRoleId, IsActive
              FROM dbo.PurchaseApprovalSettings
              WHERE CompanyId = @companyId AND IsActive = 1
              ORDER BY DocumentType, ApprovalLevel", new { companyId });
        return rows.ToList();
    }

    public async Task<IReadOnlyList<ApprovalRuleDto>> SaveRulesAsync(long companyId, List<UpsertApprovalRuleRequest> rules, long userId, CancellationToken ct = default)
    {
        // Non-overlapping amount bands per (DocumentType, Level) with ordering sanity.
        PurchaseWorkflowPolicy.ValidateApprovalRules(rules.Select(r =>
            (r.DocumentType, r.ApprovalLevel, r.MinimumAmount, r.MaximumAmount)));

        using var conn = Open();
        using var tx = (SqlTransaction)conn.BeginTransaction();
        try
        {
            await _sql.ExecuteAsync(conn,
                @"DELETE FROM dbo.PurchaseApprovalSettings WHERE CompanyId = @companyId;", new { companyId }, tx);
            foreach (var rule in rules)
            {
                await _sql.ExecuteAsync(conn,
                    @"INSERT INTO dbo.PurchaseApprovalSettings
                          (CompanyId, DocumentType, ApprovalLevel, MinimumAmount, MaximumAmount, ApproverRoleId, IsActive)
                      VALUES (@companyId, @docType, @level, @min, @max, @roleId, @isActive);",
                    new
                    {
                        companyId, docType = rule.DocumentType, level = rule.ApprovalLevel,
                        min = rule.MinimumAmount, max = rule.MaximumAmount,
                        roleId = rule.ApproverRoleId, isActive = rule.IsActive,
                    }, tx);
            }
            tx.Commit();
        }
        catch
        {
            try { tx.Rollback(); } catch { }
            throw;
        }

        await _audit.WriteAsync("PurchaseApprovalSettings", companyId.ToString(), "UPDATE",
            $"rules={rules.Count}; updatedBy={userId}");
        return await GetRulesAsync(companyId, ct);
    }

    public async Task DeleteRuleAsync(long companyId, long ruleId, long userId, CancellationToken ct = default)
    {
        using var conn = Open();
        await _sql.ExecuteAsync(conn,
            @"DELETE FROM dbo.PurchaseApprovalSettings
              WHERE ApprovalSettingId = @ruleId AND CompanyId = @companyId;",
            new { ruleId, companyId });
        await _audit.WriteAsync("PurchaseApprovalSettings", ruleId.ToString(), "DELETE", $"by={userId}");
    }

    private IDbConnection Open() => _accessor.OpenTenantConnection();
}
