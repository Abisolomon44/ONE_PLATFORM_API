namespace ONEERP.ERP.API.DTOs;

public sealed class PartnerGroupDto
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string GroupCode { get; set; } = "";
    public string GroupName { get; set; } = "";
    public string GroupType { get; set; } = "";
    public long? ParentGroupId { get; set; }
    public string? ParentGroupName { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? ModifiedBy { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public sealed record PartnerGroupInput(string GroupName, string GroupType, long? ParentGroupId, string? Description, bool IsActive = true);
public sealed record PartnerGroupStatusInput(bool IsActive);
public sealed class PartnerGroupDetailsDto
{
    public PartnerGroupDto Group { get; set; } = new();
    public IReadOnlyList<PartnerGroupDto> Children { get; set; } = [];
    public IReadOnlyList<PartnerGroupMappingDto> Mappings { get; set; } = [];
}

public sealed class PartnerGroupMappingDto
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BusinessPartnerId { get; set; }
    public string PartnerCode { get; set; } = "";
    public string PartnerName { get; set; } = "";
    public string PartnerRoles { get; set; } = "";
    public bool HasCustomerRole { get; set; }
    public bool HasSupplierRole { get; set; }
    public long PartnerGroupId { get; set; }
    public string GroupCode { get; set; } = "";
    public string GroupName { get; set; } = "";
    public string GroupType { get; set; } = "";
    public bool IsActive { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? ModifiedBy { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public sealed record PartnerGroupMappingInput(long BusinessPartnerId, long PartnerGroupId);
public sealed class PartnerGroupPartnerDto
{
    public long Id { get; set; }
    public string PartnerCode { get; set; } = "";
    public string PartnerName { get; set; } = "";
    public string PartnerRoles { get; set; } = "";
    public bool IsActive { get; set; }
    public bool HasCustomerRole { get; set; }
    public bool HasSupplierRole { get; set; }
}
