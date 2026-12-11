using Dapper;
using ONEERP.ERP.API.DTOs;

namespace ONEERP.ERP.API.Repositories;

public interface IPartnerGroupRepository
{
    Task<(IReadOnlyList<PartnerGroupDto> Items, int Total)> ListGroupsAsync(long companyId, int page, int size, string? search, string? type, bool? active, string sortBy, bool desc);
    Task<PartnerGroupDto?> GetGroupAsync(long companyId, long id);
    Task<IReadOnlyList<PartnerGroupDto>> GetChildrenAsync(long companyId, long id);
    Task<IReadOnlyList<PartnerGroupDto>> DropdownAsync(long companyId, string? type, long? excludeId);
    Task<long> NextCodeNumberAsync();
    Task<long> CreateGroupAsync(long companyId, string code, PartnerGroupInput input, long userId);
    Task<bool> UpdateGroupAsync(long companyId, long id, PartnerGroupInput input, long userId);
    Task<bool> SetGroupStatusAsync(long companyId, long id, bool active, long userId);
    Task<bool> HasActiveChildrenAsync(long companyId, long id);
    Task<bool> HasActiveMappingsAsync(long companyId, long id);
    Task<(IReadOnlyList<PartnerGroupMappingDto> Items, int Total)> ListMappingsAsync(long companyId, int page, int size, string? search, string? type, bool? active, string sortBy, bool desc);
    Task<PartnerGroupMappingDto?> GetMappingAsync(long companyId, long id);
    Task<IReadOnlyList<PartnerGroupMappingDto>> GetPartnerMappingsAsync(long companyId, long partnerId);
    Task<IReadOnlyList<PartnerGroupMappingDto>> GetGroupMappingsAsync(long companyId, long groupId);
    Task<PartnerGroupPartnerDto?> GetPartnerAsync(long companyId, long id);
    Task<IReadOnlyList<PartnerGroupPartnerDto>> SearchPartnersAsync(long companyId, string? search, string? type);
    Task<bool> HasActiveMappingAsync(long companyId, long partnerId, string type, long? exceptId = null);
    Task<long> CreateMappingAsync(long companyId, long partnerId, long groupId, string type, long userId);
    Task<bool> UpdateMappingAsync(long companyId, long id, long groupId, long userId);
    Task<bool> DeactivateMappingAsync(long companyId, long id, long userId);
}

public sealed class PartnerGroupRepository : TenantRepositoryBase, IPartnerGroupRepository
{
    public PartnerGroupRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory) { }

    private const string GroupSelect = @"SELECT g.Id,g.CompanyId,g.GroupCode,g.GroupName,g.GroupType,g.ParentGroupId,
        parent.GroupName ParentGroupName,g.Description,g.IsActive,g.CreatedBy,g.CreatedAt,g.ModifiedBy,g.ModifiedAt
        FROM dbo.PartnerGroups g LEFT JOIN dbo.PartnerGroups parent ON parent.Id=g.ParentGroupId AND parent.CompanyId=g.CompanyId";

    public async Task<(IReadOnlyList<PartnerGroupDto> Items, int Total)> ListGroupsAsync(long companyId, int page, int size, string? search, string? type, bool? active, string sortBy, bool desc)
    {
        using var db = OpenTenant();
        const string where = @" WHERE g.CompanyId=@companyId AND (@type IS NULL OR g.GroupType=@type)
AND (@active IS NULL OR g.IsActive=@active) AND (@search IS NULL OR g.GroupCode LIKE @term OR g.GroupName LIKE @term OR g.Description LIKE @term)";
        var order = sortBy switch { "code" => "g.GroupCode", "type" => "g.GroupType", "created" => "g.CreatedAt", _ => "g.GroupName" };
        var args = new { companyId, type, active, search, term = $"%{search?.Trim()}%", offset = (page - 1) * size, size };
        var total = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.PartnerGroups g" + where, args);
        var rows = await db.QueryAsync<PartnerGroupDto>(GroupSelect + where + $" ORDER BY {order} {(desc ? "DESC" : "ASC")},g.Id OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY", args);
        return (rows.ToList(), total);
    }

    public async Task<PartnerGroupDto?> GetGroupAsync(long companyId, long id)
    {
        using var db = OpenTenant();
        return await db.QuerySingleOrDefaultAsync<PartnerGroupDto>(GroupSelect + " WHERE g.CompanyId=@companyId AND g.Id=@id", new { companyId, id });
    }

    public async Task<IReadOnlyList<PartnerGroupDto>> GetChildrenAsync(long companyId, long id)
    {
        using var db = OpenTenant();
        return (await db.QueryAsync<PartnerGroupDto>(GroupSelect + " WHERE g.CompanyId=@companyId AND g.ParentGroupId=@id ORDER BY g.GroupName", new { companyId, id })).ToList();
    }

    public async Task<IReadOnlyList<PartnerGroupDto>> DropdownAsync(long companyId, string? type, long? excludeId)
    {
        using var db = OpenTenant();
        return (await db.QueryAsync<PartnerGroupDto>(GroupSelect + " WHERE g.CompanyId=@companyId AND g.IsActive=1 AND (@type IS NULL OR g.GroupType=@type) AND (@excludeId IS NULL OR g.Id<>@excludeId) ORDER BY g.GroupName", new { companyId, type, excludeId })).ToList();
    }

    public async Task<long> NextCodeNumberAsync()
    {
        using var db = OpenTenant();
        return await db.ExecuteScalarAsync<long>("SELECT NEXT VALUE FOR dbo.PartnerGroupCodeSequence");
    }

    public async Task<long> CreateGroupAsync(long companyId, string code, PartnerGroupInput input, long userId)
    {
        using var db = OpenTenant();
        return await db.ExecuteScalarAsync<long>(@"INSERT INTO dbo.PartnerGroups(CompanyId,GroupCode,GroupName,GroupType,ParentGroupId,Description,IsActive,CreatedBy)
OUTPUT INSERTED.Id VALUES(@companyId,@code,@name,@type,@parentId,@description,@active,@userId)", new { companyId, code, name = input.GroupName.Trim(), type = input.GroupType, parentId = input.ParentGroupId, description = input.Description?.Trim(), active = input.IsActive, userId });
    }

    public async Task<bool> UpdateGroupAsync(long companyId, long id, PartnerGroupInput input, long userId)
    {
        using var db = OpenTenant();
        return await db.ExecuteAsync(@"UPDATE dbo.PartnerGroups SET GroupName=@name,ParentGroupId=@parentId,Description=@description,
IsActive=@active,ModifiedBy=@userId,ModifiedAt=SYSUTCDATETIME()
WHERE CompanyId=@companyId AND Id=@id AND GroupType=@type", new { companyId, id, name = input.GroupName.Trim(), parentId = input.ParentGroupId, description = input.Description?.Trim(), active = input.IsActive, type = input.GroupType, userId }) > 0;
    }

    public async Task<bool> SetGroupStatusAsync(long companyId, long id, bool active, long userId)
    {
        using var db = OpenTenant();
        return await db.ExecuteAsync("UPDATE dbo.PartnerGroups SET IsActive=@active,ModifiedBy=@userId,ModifiedAt=SYSUTCDATETIME() WHERE CompanyId=@companyId AND Id=@id", new { companyId, id, active, userId }) > 0;
    }

    public async Task<bool> HasActiveChildrenAsync(long companyId, long id)
    {
        using var db = OpenTenant();
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.PartnerGroups WHERE CompanyId=@companyId AND ParentGroupId=@id AND IsActive=1", new { companyId, id }) > 0;
    }

    public async Task<bool> HasActiveMappingsAsync(long companyId, long id)
    {
        using var db = OpenTenant();
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.BusinessPartnerGroupMappings WHERE CompanyId=@companyId AND PartnerGroupId=@id AND IsActive=1", new { companyId, id }) > 0;
    }

    private const string MappingSelect = @"SELECT m.Id,m.CompanyId,m.BusinessPartnerId,bp.PartnerCode,bp.PartnerName,
bp.PatnerRoleIds PartnerRoles,
CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.BusinessPartnerRoles r WHERE r.Code='CUSTOMER' AND r.IsActive=1 AND r.IsDeleted=0
AND (','+REPLACE(bp.PatnerRoleIds,' ','')+',') LIKE '%,'+CAST(r.BusinessPartnerRoleId AS VARCHAR(11))+',%') THEN 1 ELSE 0 END AS bit) HasCustomerRole,
CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.BusinessPartnerRoles r WHERE r.Code='VENDOR' AND r.IsActive=1 AND r.IsDeleted=0
AND (','+REPLACE(bp.PatnerRoleIds,' ','')+',') LIKE '%,'+CAST(r.BusinessPartnerRoleId AS VARCHAR(11))+',%') THEN 1 ELSE 0 END AS bit) HasSupplierRole,
m.PartnerGroupId,g.GroupCode,g.GroupName,m.GroupType,m.IsActive,m.CreatedBy,m.CreatedAt,m.ModifiedBy,m.ModifiedAt
FROM dbo.BusinessPartnerGroupMappings m JOIN dbo.BusinessPartners bp ON bp.Id=m.BusinessPartnerId AND bp.CompanyId=m.CompanyId
JOIN dbo.PartnerGroups g ON g.Id=m.PartnerGroupId AND g.CompanyId=m.CompanyId";

    public async Task<(IReadOnlyList<PartnerGroupMappingDto> Items, int Total)> ListMappingsAsync(long companyId, int page, int size, string? search, string? type, bool? active, string sortBy, bool desc)
    {
        using var db = OpenTenant();
        const string where = @" WHERE m.CompanyId=@companyId AND (@type IS NULL OR m.GroupType=@type)
AND (@active IS NULL OR m.IsActive=@active) AND (@search IS NULL OR bp.PartnerCode LIKE @term OR bp.PartnerName LIKE @term OR g.GroupName LIKE @term)";
        var args = new { companyId, type, active, search, term = $"%{search?.Trim()}%", offset = (page - 1) * size, size };
        var total = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.BusinessPartnerGroupMappings m JOIN dbo.BusinessPartners bp ON bp.Id=m.BusinessPartnerId AND bp.CompanyId=m.CompanyId JOIN dbo.PartnerGroups g ON g.Id=m.PartnerGroupId AND g.CompanyId=m.CompanyId" + where, args);
        var order = sortBy switch { "partner" => "bp.PartnerName", "group" => "g.GroupName", "type" => "m.GroupType", _ => "m.CreatedAt" };
        var rows = await db.QueryAsync<PartnerGroupMappingDto>(MappingSelect + where + $" ORDER BY {order} {(desc ? "DESC" : "ASC")},m.Id DESC OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY", args);
        return (rows.ToList(), total);
    }

    public async Task<PartnerGroupMappingDto?> GetMappingAsync(long companyId, long id)
    {
        using var db = OpenTenant();
        return await db.QuerySingleOrDefaultAsync<PartnerGroupMappingDto>(MappingSelect + " WHERE m.CompanyId=@companyId AND m.Id=@id", new { companyId, id });
    }

    public async Task<IReadOnlyList<PartnerGroupMappingDto>> GetPartnerMappingsAsync(long companyId, long partnerId)
    {
        using var db = OpenTenant();
        return (await db.QueryAsync<PartnerGroupMappingDto>(MappingSelect + " WHERE m.CompanyId=@companyId AND m.BusinessPartnerId=@partnerId ORDER BY m.IsActive DESC,m.CreatedAt DESC", new { companyId, partnerId })).ToList();
    }

    public async Task<IReadOnlyList<PartnerGroupMappingDto>> GetGroupMappingsAsync(long companyId, long groupId)
    {
        using var db = OpenTenant();
        return (await db.QueryAsync<PartnerGroupMappingDto>(MappingSelect + " WHERE m.CompanyId=@companyId AND m.PartnerGroupId=@groupId AND m.IsActive=1 ORDER BY bp.PartnerName", new { companyId, groupId })).ToList();
    }

    private const string PartnerSelect = @"SELECT bp.Id,bp.PartnerCode,bp.PartnerName,bp.PatnerRoleIds PartnerRoles,bp.IsActive,
CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.BusinessPartnerRoles r WHERE r.Code='CUSTOMER' AND r.IsActive=1 AND r.IsDeleted=0
AND (','+REPLACE(bp.PatnerRoleIds,' ','')+',') LIKE '%,'+CAST(r.BusinessPartnerRoleId AS VARCHAR(11))+',%') THEN 1 ELSE 0 END AS bit) HasCustomerRole,
CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.BusinessPartnerRoles r WHERE r.Code='VENDOR' AND r.IsActive=1 AND r.IsDeleted=0
AND (','+REPLACE(bp.PatnerRoleIds,' ','')+',') LIKE '%,'+CAST(r.BusinessPartnerRoleId AS VARCHAR(11))+',%') THEN 1 ELSE 0 END AS bit) HasSupplierRole
FROM dbo.BusinessPartners bp";

    public async Task<PartnerGroupPartnerDto?> GetPartnerAsync(long companyId, long id)
    {
        using var db = OpenTenant();
        return await db.QuerySingleOrDefaultAsync<PartnerGroupPartnerDto>(PartnerSelect + " WHERE bp.CompanyId=@companyId AND bp.Id=@id", new { companyId, id });
    }

    public async Task<IReadOnlyList<PartnerGroupPartnerDto>> SearchPartnersAsync(long companyId, string? search, string? type)
    {
        using var db = OpenTenant();
        var rows = await db.QueryAsync<PartnerGroupPartnerDto>(PartnerSelect + @" WHERE bp.CompanyId=@companyId AND bp.IsActive=1
AND (@search IS NULL OR bp.PartnerCode LIKE @term OR bp.PartnerName LIKE @term)
AND (@type IS NULL OR EXISTS(SELECT 1 FROM dbo.BusinessPartnerRoles r
 WHERE r.Code=CASE WHEN @type='Customer' THEN 'CUSTOMER' ELSE 'VENDOR' END AND r.IsActive=1 AND r.IsDeleted=0
 AND (','+REPLACE(bp.PatnerRoleIds,' ','')+',') LIKE '%,'+CAST(r.BusinessPartnerRoleId AS VARCHAR(11))+',%'))
ORDER BY bp.PartnerName OFFSET 0 ROWS FETCH NEXT 50 ROWS ONLY",
            new { companyId, search, type, term = $"%{search?.Trim()}%" });
        return rows.ToList();
    }

    public async Task<bool> HasActiveMappingAsync(long companyId, long partnerId, string type, long? exceptId = null)
    {
        using var db = OpenTenant();
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.BusinessPartnerGroupMappings WHERE CompanyId=@companyId AND BusinessPartnerId=@partnerId AND GroupType=@type AND IsActive=1 AND (@exceptId IS NULL OR Id<>@exceptId)", new { companyId, partnerId, type, exceptId }) > 0;
    }

    public async Task<long> CreateMappingAsync(long companyId, long partnerId, long groupId, string type, long userId)
    {
        using var db = OpenTenant();
        return await db.ExecuteScalarAsync<long>(@"INSERT INTO dbo.BusinessPartnerGroupMappings(CompanyId,BusinessPartnerId,PartnerGroupId,GroupType,CreatedBy)
OUTPUT INSERTED.Id VALUES(@companyId,@partnerId,@groupId,@type,@userId)", new { companyId, partnerId, groupId, type, userId });
    }

    public async Task<bool> UpdateMappingAsync(long companyId, long id, long groupId, long userId)
    {
        using var db = OpenTenant();
        return await db.ExecuteAsync("UPDATE dbo.BusinessPartnerGroupMappings SET PartnerGroupId=@groupId,ModifiedBy=@userId,ModifiedAt=SYSUTCDATETIME() WHERE CompanyId=@companyId AND Id=@id AND IsActive=1", new { companyId, id, groupId, userId }) > 0;
    }

    public async Task<bool> DeactivateMappingAsync(long companyId, long id, long userId)
    {
        using var db = OpenTenant();
        return await db.ExecuteAsync("UPDATE dbo.BusinessPartnerGroupMappings SET IsActive=0,ModifiedBy=@userId,ModifiedAt=SYSUTCDATETIME() WHERE CompanyId=@companyId AND Id=@id AND IsActive=1", new { companyId, id, userId }) > 0;
    }
}
