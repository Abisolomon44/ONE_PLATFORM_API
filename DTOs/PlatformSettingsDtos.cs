namespace ONEERP.Platform.API.DTOs;

public sealed class PlatformSettingsDto
{
    public GeneralDefaultsDto GeneralDefaults { get; set; } = new();
    public RegionalSettingsDto RegionalSettings { get; set; } = new();
}

public class GeneralDefaultsDto
{
    public string PlatformName { get; set; } = "ONE ERP";
    public int DefaultPageSize { get; set; } = 25;
    public string DefaultLandingPage { get; set; } = "dashboard";
    public int SessionTimeoutMinutes { get; set; } = 30;
    public bool SelfRegistration { get; set; }
    public bool MaintenanceMode { get; set; }
}

public class RegionalSettingsDto
{
    public string? DefaultCountryCode { get; set; }
    public string? DefaultCurrencyCode { get; set; }
    public string? DefaultTimeZoneCode { get; set; }
    public string? DefaultLanguageCode { get; set; }
    public string DateFormat { get; set; } = "dd/MM/yyyy";
    public string TimeFormat { get; set; } = "24-hour";
    public string NumberFormat { get; set; } = "1,234.56";
    public string FirstDayOfWeek { get; set; } = "Monday";
}

public sealed class UpdateGeneralDefaultsRequest : GeneralDefaultsDto
{
    public bool ConfirmMaintenanceMode { get; set; }
}

public sealed class UpdateRegionalSettingsRequest : RegionalSettingsDto
{
}
