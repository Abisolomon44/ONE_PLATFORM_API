using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

[Authorize]
[Route("api/partner-groups")]
public sealed class PartnerGroupsController : BaseController
{
    private readonly IPartnerGroupService _service;
    public PartnerGroupsController(IPartnerGroupService service) => _service = service;

    [HttpGet, Permission(Permissions.PartnerGroupsView)]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int size = 25, [FromQuery] string? search = null,
        [FromQuery] string? type = null, [FromQuery] bool? active = null, [FromQuery] string? sort = null, [FromQuery] bool desc = false)
        => Ok(ApiResponse<PaginatedResult<PartnerGroupDto>>.Ok(await _service.ListGroupsAsync(page, size, search, type, active, sort, desc)));

    [HttpGet("dropdown"), Permission(Permissions.PartnerGroupsView, Permissions.PartnerGroupMappingsView)]
    public async Task<IActionResult> Dropdown([FromQuery] string? type = null, [FromQuery] long? excludeId = null)
        => Ok(ApiResponse<IReadOnlyList<PartnerGroupDto>>.Ok(await _service.DropdownAsync(type, excludeId)));

    [HttpGet("{id:long}"), Permission(Permissions.PartnerGroupsView)]
    public async Task<IActionResult> Get(long id) => Ok(ApiResponse<PartnerGroupDetailsDto>.Ok(await _service.GetGroupAsync(id)));

    [HttpPost, Permission(Permissions.PartnerGroupsManage)]
    public async Task<IActionResult> Create([FromBody] PartnerGroupInput input)
        => Ok(ApiResponse<PartnerGroupDto>.Ok(await _service.CreateGroupAsync(input)));

    [HttpPut("{id:long}"), Permission(Permissions.PartnerGroupsManage)]
    public async Task<IActionResult> Update(long id, [FromBody] PartnerGroupInput input)
        => Ok(ApiResponse<PartnerGroupDto>.Ok(await _service.UpdateGroupAsync(id, input)));

    [HttpPatch("{id:long}/status"), Permission(Permissions.PartnerGroupsManage)]
    public async Task<IActionResult> Status(long id, [FromBody] PartnerGroupStatusInput input)
        => Ok(ApiResponse<PartnerGroupDto>.Ok(await _service.SetGroupStatusAsync(id, input.IsActive)));
}

[Authorize]
[Route("api/partner-group-mappings")]
public sealed class PartnerGroupMappingsController : BaseController
{
    private readonly IPartnerGroupService _service;
    public PartnerGroupMappingsController(IPartnerGroupService service) => _service = service;

    [HttpGet, Permission(Permissions.PartnerGroupMappingsView)]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int size = 25, [FromQuery] string? search = null,
        [FromQuery] string? type = null, [FromQuery] bool? active = null, [FromQuery] string? sort = null, [FromQuery] bool desc = true)
        => Ok(ApiResponse<PaginatedResult<PartnerGroupMappingDto>>.Ok(await _service.ListMappingsAsync(page, size, search, type, active, sort, desc)));

    [HttpGet("partners"), Permission(Permissions.PartnerGroupMappingsView)]
    public async Task<IActionResult> Partners([FromQuery] string? search = null, [FromQuery] string? type = null)
        => Ok(ApiResponse<IReadOnlyList<PartnerGroupPartnerDto>>.Ok(await _service.SearchPartnersAsync(search, type)));

    [HttpGet("{id:long}"), Permission(Permissions.PartnerGroupMappingsView)]
    public async Task<IActionResult> Get(long id) => Ok(ApiResponse<PartnerGroupMappingDto>.Ok(await _service.GetMappingAsync(id)));

    [HttpPost, Permission(Permissions.PartnerGroupMappingsManage)]
    public async Task<IActionResult> Create([FromBody] PartnerGroupMappingInput input)
        => Ok(ApiResponse<PartnerGroupMappingDto>.Ok(await _service.CreateMappingAsync(input)));

    [HttpPut("{id:long}"), Permission(Permissions.PartnerGroupMappingsManage)]
    public async Task<IActionResult> Update(long id, [FromBody] PartnerGroupMappingInput input)
        => Ok(ApiResponse<PartnerGroupMappingDto>.Ok(await _service.UpdateMappingAsync(id, input)));

    [HttpPatch("{id:long}/deactivate"), Permission(Permissions.PartnerGroupMappingsManage)]
    public async Task<IActionResult> Deactivate(long id)
        => Ok(ApiResponse<PartnerGroupMappingDto>.Ok(await _service.DeactivateMappingAsync(id)));
}

[Authorize]
[Route("api/business-partners/{partnerId:long}/groups")]
public sealed class BusinessPartnerGroupsController : BaseController
{
    private readonly IPartnerGroupService _service;
    public BusinessPartnerGroupsController(IPartnerGroupService service) => _service = service;

    [HttpGet, Permission(Permissions.PartnerGroupMappingsView)]
    public async Task<IActionResult> List(long partnerId)
        => Ok(ApiResponse<IReadOnlyList<PartnerGroupMappingDto>>.Ok(await _service.GetPartnerMappingsAsync(partnerId)));
}
