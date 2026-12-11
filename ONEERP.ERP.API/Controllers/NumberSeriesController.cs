using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

[Authorize]
public sealed class NumberSeriesController : BaseController
{
    private readonly INumberSeriesService _service;
    public NumberSeriesController(INumberSeriesService service) => _service = service;
    [HttpGet]
    [Permission(Permissions.SettingsView)]
    public async Task<IActionResult> List([FromQuery] NumberSeriesListQueryDto query) => Ok(ApiResponse<PaginatedResult<NumberSeriesResponseDto>>.Ok(await _service.ListAsync(query)));
    [HttpGet("{id:long}")]
    [Permission(Permissions.SettingsView)]
    public async Task<IActionResult> Get(long id) => Ok(ApiResponse<NumberSeriesResponseDto?>.Ok(await _service.GetAsync(id)));
    [HttpGet("document-types")]
    [Permission(Permissions.SettingsView)]
    public async Task<IActionResult> DocumentTypes() => Ok(ApiResponse<IReadOnlyList<NumberSeriesDocumentTypeDto>>.Ok(await _service.DocumentTypesAsync()));
    [HttpGet("preview")]
    [Permission(Permissions.SettingsView)]
    public async Task<IActionResult> Preview([FromQuery] string documentType, [FromQuery] long companyId, [FromQuery] long? branchId, [FromQuery] long? financialYearId, [FromQuery] DateTime? documentDate) => Ok(ApiResponse<NumberSeriesPreviewResponseDto>.Ok(await _service.PreviewAsync(documentType, companyId, branchId, financialYearId, documentDate ?? DateTime.UtcNow)));
    [HttpPost]
    [Permission(Permissions.SettingsEdit)]
    public async Task<IActionResult> Create([FromBody] NumberSeriesCreateRequestDto request) => Ok(ApiResponse<NumberSeriesResponseDto>.Ok(await _service.CreateAsync(request)));
    [HttpPut("{id:long}")]
    [Permission(Permissions.SettingsEdit)]
    public async Task<IActionResult> Update(long id, [FromBody] NumberSeriesUpdateRequestDto request) => Ok(ApiResponse<NumberSeriesResponseDto>.Ok(await _service.UpdateAsync(id, request)));
}
