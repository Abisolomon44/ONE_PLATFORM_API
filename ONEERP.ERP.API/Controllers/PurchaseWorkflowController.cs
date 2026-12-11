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
/// ERP-mode Purchase workflow surface: Purchase Orders, Goods Receipts and
/// Purchase invoice matching. All operations are company-scoped from the
/// authenticated user; workflow transitions are server-enforced.
/// </summary>
[Authorize]
[Route("api")]
public class PurchaseWorkflowController : BaseController
{
    private readonly IPurchaseOrderService _po;
    private readonly IGoodsReceiptService _grn;
    private readonly ICurrentUser _currentUser;

    public PurchaseWorkflowController(IPurchaseOrderService po, IGoodsReceiptService grn, ICurrentUser currentUser)
    {
        _po = po; _grn = grn; _currentUser = currentUser;
    }

    // ---------------- Purchase Orders ----------------

    [HttpGet("purchase-orders")]
    [Permission(Permissions.PurchasesView)]
    [ProducesResponseType(typeof(ApiResponse<PaginatedResult<PurchaseOrderDto>>), 200)]
    public async Task<IActionResult> ListOrders([FromQuery] int page = 1, [FromQuery] int size = 20,
        [FromQuery] string status = "", [FromQuery] string search = "")
        => Ok(ApiResponse<PaginatedResult<PurchaseOrderDto>>.Ok(
            await _po.GetPagedAsync(_currentUser.CompanyId, page, size, status, search)));

    [HttpGet("purchase-orders/{id:long}")]
    [Permission(Permissions.PurchasesView)]
    public async Task<IActionResult> GetOrder(long id, CancellationToken ct)
        => Ok(ApiResponse<PurchaseOrderDto>.Ok(await _po.GetByIdAsync(_currentUser.CompanyId, id)));

    [HttpPost("purchase-orders")]
    [Permission(Permissions.PurchasesCreate, Permissions.PurchasesManage)]
    public async Task<IActionResult> CreateOrder([FromBody] CreatePurchaseOrderRequest r, CancellationToken ct)
        => Ok(ApiResponse<PurchaseOrderDto>.Ok(
            await _po.CreateAsync(_currentUser.CompanyId, _currentUser.UserId, r), "Purchase order created"));

    [HttpPost("purchase-orders/{id:long}/submit")]
    [Permission(Permissions.PurchasesCreate, Permissions.PurchasesManage)]
    public async Task<IActionResult> SubmitOrder(long id, CancellationToken ct)
        => Ok(ApiResponse<PurchaseOrderDto>.Ok(await _po.SubmitAsync(_currentUser.CompanyId, id, _currentUser.UserId), "Purchase order submitted"));

    [HttpPost("purchase-orders/{id:long}/approve")]
    [Permission(Permissions.PurchasesManage)]
    public async Task<IActionResult> ApproveOrder(long id, CancellationToken ct)
        => Ok(ApiResponse<PurchaseOrderDto>.Ok(await _po.ApproveAsync(_currentUser.CompanyId, id, _currentUser.UserId), "Purchase order approved"));

    [HttpPost("purchase-orders/{id:long}/reject")]
    [Permission(Permissions.PurchasesManage)]
    public async Task<IActionResult> RejectOrder(long id, [FromBody] RejectReasonDto? body, CancellationToken ct)
        => Ok(ApiResponse<PurchaseOrderDto>.Ok(await _po.RejectAsync(_currentUser.CompanyId, id, _currentUser.UserId, body?.Reason), "Purchase order rejected"));

    [HttpPost("purchase-orders/{id:long}/cancel")]
    [Permission(Permissions.PurchasesManage, Permissions.PurchasesCancel)]
    public async Task<IActionResult> CancelOrder(long id, [FromBody] RejectReasonDto? body, CancellationToken ct)
        => Ok(ApiResponse<PurchaseOrderDto>.Ok(await _po.CancelAsync(_currentUser.CompanyId, id, _currentUser.UserId, body?.Reason), "Purchase order cancelled"));

    [HttpGet("purchase-orders/{id:long}/receipt-status")]
    [Permission(Permissions.PurchasesView)]
    public async Task<IActionResult> ReceiptStatus(long id, CancellationToken ct)
        => Ok(ApiResponse<ReceiptStatusDto>.Ok(await _po.GetReceiptStatusAsync(_currentUser.CompanyId, id)));

    // ---------------- Goods Receipts ----------------

    [HttpGet("goods-receipts")]
    [Permission(Permissions.PurchasesView)]
    public async Task<IActionResult> ListReceipts([FromQuery] int page = 1, [FromQuery] int size = 20, [FromQuery] string status = "")
        => Ok(ApiResponse<PaginatedResult<GoodsReceiptDto>>.Ok(
            await _grn.GetPagedAsync(_currentUser.CompanyId, page, size, status)));

    [HttpGet("goods-receipts/{id:long}")]
    [Permission(Permissions.PurchasesView)]
    public async Task<IActionResult> GetReceipt(long id, CancellationToken ct)
        => Ok(ApiResponse<GoodsReceiptDto>.Ok(await _grn.GetByIdAsync(_currentUser.CompanyId, id)));

    [HttpPost("goods-receipts")]
    [Permission(Permissions.PurchasesCreate, Permissions.PurchasesManage)]
    public async Task<IActionResult> CreateReceipt([FromBody] CreateGoodsReceiptRequest r, CancellationToken ct)
        => Ok(ApiResponse<GoodsReceiptDto>.Ok(
            await _grn.CreateAsync(_currentUser.CompanyId, _currentUser.UserId, r), "GRN created (DRAFT)"));

    [HttpPost("goods-receipts/{id:long}/post")]
    [Permission(Permissions.PurchasesManage)]
    public async Task<IActionResult> PostReceipt(long id, CancellationToken ct)
        => Ok(ApiResponse<GoodsReceiptDto>.Ok(
            await _grn.PostAsync(_currentUser.CompanyId, id, _currentUser.UserId), "GRN posted — stock updated"));

    [HttpPost("goods-receipts/{id:long}/cancel")]
    [Permission(Permissions.PurchasesManage)]
    public async Task<IActionResult> CancelReceipt(long id, [FromBody] RejectReasonDto? body, CancellationToken ct)
        => Ok(ApiResponse<GoodsReceiptDto>.Ok(
            await _grn.CancelAsync(_currentUser.CompanyId, id, _currentUser.UserId, body?.Reason), "GRN cancelled"));

    // ---------------- Invoice Matching ---------------

    [HttpGet("purchases/{id:long}/matching")]
    [Permission(Permissions.PurchasesView, Permissions.PurchasesEdit)]
    public async Task<IActionResult> Matching(long id, CancellationToken ct)
        => Ok(ApiResponse<InvoiceMatchingDto>.Ok(await _grn.GetMatchingAsync(_currentUser.CompanyId, id)));
}

public class RejectReasonDto
{
    public string? Reason { get; set; }
}
