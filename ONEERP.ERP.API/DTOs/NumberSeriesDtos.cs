namespace ONEERP.ERP.API.DTOs;

public sealed class NumberSeriesListQueryDto
{
    public long? CompanyId { get; set; }
    public string? DocumentType { get; set; }
    public string? ScopeLevel { get; set; }
    public long? BranchId { get; set; }
    public long? FinancialYearId { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed record NumberSeriesCreateRequestDto(long CompanyId, string DocumentType, string ScopeLevel, long? BranchId, long? FinancialYearId, string Prefix, string? Suffix, long StartingNumber, int Padding, string ResetFrequency, bool IsActive);
public sealed record NumberSeriesUpdateRequestDto(string Prefix, string? Suffix, int Padding, string ResetFrequency, bool IsActive);
public sealed record NumberSeriesResponseDto(long Id, long CompanyId, string DocumentType, string ScopeLevel, long? BranchId, long? FinancialYearId, string Prefix, string Suffix, long StartingNumber, int Padding, string ResetFrequency, bool IsActive, long? CurrentCounter, string? NextPreview, bool IsLocked, DateTime CreatedAt, string? CreatedBy, DateTime? ModifiedAt, string? ModifiedBy);
public sealed record NumberSeriesPreviewResponseDto(string DocumentType, string FormattedPreview, bool IsPreview, long CompanyId, long? BranchId, long? FinancialYearId);
public sealed record NumberSeriesDocumentTypeDto(string DocumentType, string DisplayName, string DefaultPrefix, int DefaultPadding, string DefaultResetFrequency);
