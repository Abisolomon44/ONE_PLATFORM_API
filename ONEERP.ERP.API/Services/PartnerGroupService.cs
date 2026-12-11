using Microsoft.Data.SqlClient;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Services;

public interface IPartnerGroupService
{
    Task<PaginatedResult<PartnerGroupDto>> ListGroupsAsync(int page, int size, string? search, string? type, bool? active, string? sort, bool desc);
    Task<PartnerGroupDetailsDto> GetGroupAsync(long id);
    Task<IReadOnlyList<PartnerGroupDto>> DropdownAsync(string? type, long? excludeId);
    Task<PartnerGroupDto> CreateGroupAsync(PartnerGroupInput input);
    Task<PartnerGroupDto> UpdateGroupAsync(long id, PartnerGroupInput input);
    Task<PartnerGroupDto> SetGroupStatusAsync(long id, bool active);
    Task<PaginatedResult<PartnerGroupMappingDto>> ListMappingsAsync(int page, int size, string? search, string? type, bool? active, string? sort, bool desc);
    Task<PartnerGroupMappingDto> GetMappingAsync(long id);
    Task<IReadOnlyList<PartnerGroupMappingDto>> GetPartnerMappingsAsync(long partnerId);
    Task<IReadOnlyList<PartnerGroupPartnerDto>> SearchPartnersAsync(string? search, string? type);
    Task<PartnerGroupMappingDto> CreateMappingAsync(PartnerGroupMappingInput input);
    Task<PartnerGroupMappingDto> UpdateMappingAsync(long id, PartnerGroupMappingInput input);
    Task<PartnerGroupMappingDto> DeactivateMappingAsync(long id);
}

public sealed class PartnerGroupService : IPartnerGroupService
{
    private readonly IPartnerGroupRepository _repo;
    private readonly ICurrentUser _user;
    private readonly IAuditService _audit;
    private long CompanyId => _user.CompanyId;
    private long UserId => _user.UserId;

    public PartnerGroupService(IPartnerGroupRepository repo, ICurrentUser user, IAuditService audit)
    { _repo = repo; _user = user; _audit = audit; }

    private static string? Type(string? type, bool required = false)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            if (required) throw new DomainException("Group type is required.");
            return null;
        }
        return type.Trim().ToLowerInvariant() switch
        {
            "customer" => "Customer", "supplier" => "Supplier",
            _ => throw new DomainException("Group type must be Customer or Supplier.")
        };
    }

    private static (int Page, int Size) Paging(int page, int size) => (Math.Max(1, page), Math.Clamp(size, 1, 100));

    public async Task<PaginatedResult<PartnerGroupDto>> ListGroupsAsync(int page, int size, string? search, string? type, bool? active, string? sort, bool desc)
    {
        (page, size) = Paging(page, size);
        var (items, total) = await _repo.ListGroupsAsync(CompanyId, page, size, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), Type(type), active, sort ?? "name", desc);
        return new PaginatedResult<PartnerGroupDto> { Items = items.ToList(), TotalCount = total, PageNumber = page, PageSize = size };
    }

    private async Task<PartnerGroupDto> RequireGroup(long id) => await _repo.GetGroupAsync(CompanyId, id) ?? throw new NotFoundException("Partner group was not found.");

    public async Task<PartnerGroupDetailsDto> GetGroupAsync(long id)
    {
        var group = await RequireGroup(id);
        return new PartnerGroupDetailsDto { Group = group, Children = await _repo.GetChildrenAsync(CompanyId, id), Mappings = await _repo.GetGroupMappingsAsync(CompanyId, id) };
    }

    public Task<IReadOnlyList<PartnerGroupDto>> DropdownAsync(string? type, long? excludeId) => _repo.DropdownAsync(CompanyId, Type(type), excludeId);

    private static PartnerGroupInput Normalize(PartnerGroupInput input)
    {
        if (string.IsNullOrWhiteSpace(input.GroupName) || input.GroupName.Trim().Length > 150)
            throw new DomainException("Group name must contain 1 to 150 characters.");
        if (input.Description?.Trim().Length > 500) throw new DomainException("Description exceeds 500 characters.");
        return input with { GroupName = input.GroupName.Trim(), GroupType = Type(input.GroupType, true)!, Description = input.Description?.Trim() };
    }

    private async Task ValidateParent(PartnerGroupInput input, long? currentId = null)
    {
        var next = input.ParentGroupId;
        var seen = new HashSet<long>();
        while (next is long id)
        {
            if (id == currentId || !seen.Add(id)) throw new DomainException("Group hierarchy cannot contain a cycle.");
            var parent = await _repo.GetGroupAsync(CompanyId, id) ?? throw new DomainException("Parent group was not found in this company.");
            if (parent.GroupType != input.GroupType) throw new DomainException("Parent group type must match.");
            if (!parent.IsActive && input.IsActive) throw new DomainException("An active group requires an active parent.");
            next = parent.ParentGroupId;
        }
    }

    private async Task ValidateDeactivate(long id)
    {
        if (await _repo.HasActiveChildrenAsync(CompanyId, id)) throw new DomainException("Deactivate child groups first.");
        if (await _repo.HasActiveMappingsAsync(CompanyId, id)) throw new DomainException("Deactivate or move active partner mappings first.");
    }

    private async Task Audit(string entity, long id, string action) => await _audit.WriteAsync(entity, id.ToString(), action, _user.Username);

    public async Task<PartnerGroupDto> CreateGroupAsync(PartnerGroupInput input)
    {
        input = Normalize(input);
        await ValidateParent(input);
        var code = (input.GroupType == "Customer" ? "CG" : "SG") + (await _repo.NextCodeNumberAsync()).ToString("D6");
        try
        {
            var id = await _repo.CreateGroupAsync(CompanyId, code, input, UserId);
            await Audit("PartnerGroup", id, "CREATE");
            return await RequireGroup(id);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627 or 547) { throw new DomainException("Group could not be saved because a related record changed. Retry the request."); }
    }

    public async Task<PartnerGroupDto> UpdateGroupAsync(long id, PartnerGroupInput input)
    {
        input = Normalize(input);
        var old = await RequireGroup(id);
        if (old.GroupType != input.GroupType) throw new DomainException("Group type cannot be changed.");
        if (old.IsActive && !input.IsActive) await ValidateDeactivate(id);
        await ValidateParent(input, id);
        try
        {
            if (!await _repo.UpdateGroupAsync(CompanyId, id, input, UserId)) throw new NotFoundException("Partner group was not found.");
            await Audit("PartnerGroup", id, "UPDATE");
            return await RequireGroup(id);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627 or 547) { throw new DomainException("Group could not be saved because a related record changed. Retry the request."); }
    }

    public async Task<PartnerGroupDto> SetGroupStatusAsync(long id, bool active)
    {
        var group = await RequireGroup(id);
        if (!active) await ValidateDeactivate(id);
        else await ValidateParent(new PartnerGroupInput(group.GroupName, group.GroupType, group.ParentGroupId, group.Description, true), id);
        if (!await _repo.SetGroupStatusAsync(CompanyId, id, active, UserId)) throw new NotFoundException("Partner group was not found.");
        await Audit("PartnerGroup", id, active ? "ACTIVATE" : "DEACTIVATE");
        return await RequireGroup(id);
    }

    public async Task<PaginatedResult<PartnerGroupMappingDto>> ListMappingsAsync(int page, int size, string? search, string? type, bool? active, string? sort, bool desc)
    {
        (page, size) = Paging(page, size);
        var (items, total) = await _repo.ListMappingsAsync(CompanyId, page, size, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), Type(type), active, sort ?? "created", desc);
        return new PaginatedResult<PartnerGroupMappingDto> { Items = items.ToList(), TotalCount = total, PageNumber = page, PageSize = size };
    }

    private async Task<PartnerGroupMappingDto> RequireMapping(long id) => await _repo.GetMappingAsync(CompanyId, id) ?? throw new NotFoundException("Partner group mapping was not found.");
    public Task<PartnerGroupMappingDto> GetMappingAsync(long id) => RequireMapping(id);

    public async Task<IReadOnlyList<PartnerGroupMappingDto>> GetPartnerMappingsAsync(long partnerId)
    {
        if (await _repo.GetPartnerAsync(CompanyId, partnerId) is null) throw new NotFoundException("Business partner was not found.");
        return await _repo.GetPartnerMappingsAsync(CompanyId, partnerId);
    }

    public Task<IReadOnlyList<PartnerGroupPartnerDto>> SearchPartnersAsync(string? search, string? type) => _repo.SearchPartnersAsync(CompanyId, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), Type(type));

    private async Task<PartnerGroupDto> ValidateMapping(PartnerGroupMappingInput input)
    {
        var group = await RequireGroup(input.PartnerGroupId);
        if (!group.IsActive) throw new DomainException("Select an active group.");
        var partner = await _repo.GetPartnerAsync(CompanyId, input.BusinessPartnerId) ?? throw new NotFoundException("Business partner was not found.");
        if (!partner.IsActive) throw new DomainException("Business partner is inactive.");
        if (group.GroupType == "Customer" && !partner.HasCustomerRole) throw new DomainException("Business partner needs the Customer role.");
        if (group.GroupType == "Supplier" && !partner.HasSupplierRole) throw new DomainException("Business partner needs the Vendor role.");
        return group;
    }

    public async Task<PartnerGroupMappingDto> CreateMappingAsync(PartnerGroupMappingInput input)
    {
        var group = await ValidateMapping(input);
        if (await _repo.HasActiveMappingAsync(CompanyId, input.BusinessPartnerId, group.GroupType)) throw new DomainException("An active mapping already exists for this partner and group type.", 409);
        try
        {
            var id = await _repo.CreateMappingAsync(CompanyId, input.BusinessPartnerId, group.Id, group.GroupType, UserId);
            await Audit("BusinessPartnerGroupMapping", id, "CREATE");
            return await RequireMapping(id);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627) { throw new DomainException("An active mapping already exists for this partner and group type.", 409); }
        catch (SqlException ex) when (ex.Number == 547) { throw new DomainException("Partner or group is no longer available."); }
    }

    public async Task<PartnerGroupMappingDto> UpdateMappingAsync(long id, PartnerGroupMappingInput input)
    {
        var current = await RequireMapping(id);
        if (!current.IsActive) throw new DomainException("Inactive mappings cannot be edited.");
        if (current.BusinessPartnerId != input.BusinessPartnerId) throw new DomainException("Business partner cannot be changed on an existing mapping.");
        var group = await ValidateMapping(input);
        if (current.GroupType != group.GroupType) throw new DomainException("Mapping type cannot be changed.");
        try
        {
            if (!await _repo.UpdateMappingAsync(CompanyId, id, group.Id, UserId)) throw new NotFoundException("Active mapping was not found.");
            await Audit("BusinessPartnerGroupMapping", id, "UPDATE");
            return await RequireMapping(id);
        }
        catch (SqlException ex) when (ex.Number == 547) { throw new DomainException("Group is no longer available."); }
    }

    public async Task<PartnerGroupMappingDto> DeactivateMappingAsync(long id)
    {
        await RequireMapping(id);
        if (!await _repo.DeactivateMappingAsync(CompanyId, id, UserId)) throw new DomainException("Mapping is already inactive.");
        await Audit("BusinessPartnerGroupMapping", id, "DEACTIVATE");
        return await RequireMapping(id);
    }
}
