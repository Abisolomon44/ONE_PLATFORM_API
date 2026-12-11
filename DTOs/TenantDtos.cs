namespace ONEERP.Platform.API.DTOs;

public class TenantDto
{
    public int TenantId { get; set; }
    public string TenantCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string? CompanyName { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public int? PlanId { get; set; }
    public string? PlanName { get; set; }
    public string? CurrencyCode { get; set; }
    public string? CountryCode { get; set; }
    public int? StateId { get; set; }
    public int? CityId { get; set; }
    public string? PostalCode { get; set; }
    public string? RegionalCurrencyCode { get; set; }
    public string? LanguageCode { get; set; }
    public string? TimeZoneCode { get; set; }
    public string? DateFormat { get; set; }
    public string? TimeFormat { get; set; }
    public string? NumberFormat { get; set; }
    public string? ContactEmail { get; set; }
    public string? AdminUsername { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? SubscriptionStatus { get; set; }
    public DateTime? SubscriptionStart { get; set; }
    public DateTime? SubscriptionEnd { get; set; }
    public bool DatabaseProvisioned { get; set; }
    public DateTime CreatedDate { get; set; }
}

public record CreateTenantRequest(
    string TenantName,
    string TenantCode,
    string DatabaseName,
    int PlanId,
    DateTime SubscriptionStart,
    DateTime SubscriptionEnd,
    string CompanyName,
    string AdminUsername,
    string AdminPassword,
    string? ContactEmail = null,
    string Status = "Active",
    string? CountryCode = null,
    int? StateId = null,
    int? CityId = null,
    string? PostalCode = null,
    string? RegionalCurrencyCode = null,
    string? LanguageCode = null,
    string? TimeZoneCode = null,
    string? DateFormat = null,
    string? TimeFormat = null,
    string? NumberFormat = null,
    string? BusinessTypeName = null,
    string? IndustryTypeName = null,
    string? BusinessCategoryName = null);

public record UpdateTenantRequest(
    string TenantName,
    string CompanyName,
    string? ContactEmail,
    string Status);

public record UpdateStatusRequest(string Status);

public class TenantConnectionDto
{
    public int ConnectionId { get; set; }
    public int TenantId { get; set; }
    public string ServerName { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedDate { get; set; }
}
