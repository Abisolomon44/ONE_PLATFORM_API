using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

/// <summary>
/// Purchase workflow settings (Billing / ERP modes) and approval rules.
/// Company context comes from the authenticated user, never from the client payload.
/// </summary>
[Authorize]
[Route("api/purchase-settings")]
public class PurchaseSettingsController : BaseController
{
    private readonly IPurchaseSettingsService _settings;
    private readonly ICurrentUser _currentUser;
    private readonly IValidator<UpdatePurchaseSettingsRequest> _settingsValidator;
    private readonly IValidator<List<UpsertApprovalRuleRequest>> _rulesValidator;

    public PurchaseSettingsController(
        IPurchaseSettingsService settings,
        ICurrentUser currentUser,
        IValidator<UpdatePurchaseSettingsRequest> settingsValidator,
        IValidator<List<UpsertApprovalRuleRequest>> rulesValidator)
    {
        _settings = settings;
        _currentUser = currentUser;
        _settingsValidator = settingsValidator;
        _rulesValidator = rulesValidator;
    }

    [HttpGet]
    [Permission(Permissions.PurchasesView)]
    [ProducesResponseType(typeof(ApiResponse<PurchaseSettingsDto>), 200)]
    public async Task<IActionResult> Get(CancellationToken ct)
        => Ok(ApiResponse<PurchaseSettingsDto>.Ok(await _settings.GetAsync(_currentUser.CompanyId, ct)));

    [HttpPut]
    [Permission(Permissions.PurchasesManage, Permissions.SettingsEdit)]
    [ProducesResponseType(typeof(ApiResponse<PurchaseSettingsDto>), 200)]
    [ProducesResponseType(typeof(ApiResponse<object>), 409)]
    public async Task<IActionResult> Update([FromBody] UpdatePurchaseSettingsRequest request, CancellationToken ct)
    {
        var errors = await ValidateAsync(_settingsValidator, request);
        if (errors.Count > 0)
            return BadRequest(ApiResponse<PurchaseSettingsDto>.Fail("Validation failed", errors));
        var result = await _settings.UpdateAsync(_currentUser.CompanyId, request, _currentUser.UserId, ct);
        return Ok(ApiResponse<PurchaseSettingsDto>.Ok(result, "Purchase settings saved"));
    }

    [HttpGet("approvals")]
    [Permission(Permissions.PurchasesView)]
    [ProducesResponseType(typeof(ApiResponse<List<ApprovalRuleDto>>), 200)]
    public async Task<IActionResult> GetRules(CancellationToken ct)
        => Ok(ApiResponse<List<ApprovalRuleDto>>.Ok((await _settings.GetRulesAsync(_currentUser.CompanyId, ct)).ToList()));

    [HttpPut("approvals")]
    [Permission(Permissions.PurchasesManage, Permissions.SettingsEdit)]
    public async Task<IActionResult> SaveRules([FromBody] List<UpsertApprovalRuleRequest> rules, CancellationToken ct)
    {
        var errors = await ValidateAsync(_rulesValidator, rules);
        if (errors.Count > 0)
            return BadRequest(ApiResponse<object>.Fail("Validation failed", errors));
        var result = await _settings.SaveRulesAsync(_currentUser.CompanyId, rules, _currentUser.UserId, ct);
        return Ok(ApiResponse<object>.Ok(result, "Approval rules saved"));
    }

    [HttpDelete("approvals/{ruleId:long}")]
    [Permission(Permissions.PurchasesManage, Permissions.SettingsEdit)]
    public async Task<IActionResult> DeleteRule(long ruleId, CancellationToken ct)
    {
        await _settings.DeleteRuleAsync(_currentUser.CompanyId, ruleId, _currentUser.UserId, ct);
        return Ok(ApiResponse.Ok("Approval rule removed"));
    }
}
