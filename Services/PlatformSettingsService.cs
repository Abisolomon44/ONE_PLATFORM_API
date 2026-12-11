using System.Text.Json;
using Dapper;
using ONEERP.Platform.API.Data;
using ONEERP.Platform.API.DTOs;
using ONEERP.Shared.Exceptions;

namespace ONEERP.Platform.API.Services;

public interface IPlatformSettingsService
{
    Task<PlatformSettingsDto> GetAsync();
    Task<GeneralDefaultsDto> GetGeneralAsync();
    Task<RegionalSettingsDto> GetRegionalAsync();
    Task<GeneralDefaultsDto> UpdateGeneralAsync(UpdateGeneralDefaultsRequest request, string? actor);
    Task<RegionalSettingsDto> UpdateRegionalAsync(UpdateRegionalSettingsRequest request, string? actor);
}

public sealed class PlatformSettingsService : IPlatformSettingsService
{
    private sealed class SettingPair { public string SettingKey { get; set; } = string.Empty; public string? SettingValue { get; set; } }
    private static readonly string[] AllowedLandingPages = ["dashboard", "tenants", "plans", "subscriptions", "migrations", "database-manager", "settings", "platform-admin"];
    private static readonly string[] AllowedDateFormats = ["dd/MM/yyyy", "MM/dd/yyyy", "yyyy-MM-dd"];
    private static readonly string[] AllowedTimeFormats = ["12-hour", "24-hour"];
    private static readonly string[] AllowedNumberFormats = ["1,234.56", "1.234,56", "1 234,56"];
    private static readonly string[] AllowedDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    private readonly IDbConnectionFactory _connections;
    private readonly IAuditService _audit;

    public PlatformSettingsService(IDbConnectionFactory connections, IAuditService audit)
    {
        _connections = connections;
        _audit = audit;
    }

    public async Task<PlatformSettingsDto> GetAsync() => new()
    {
        GeneralDefaults = await GetGeneralAsync(),
        RegionalSettings = await GetRegionalAsync()
    };

    public async Task<GeneralDefaultsDto> GetGeneralAsync()
    {
        var values = await ReadAsync("General.");
        return new GeneralDefaultsDto
        {
            PlatformName = Value(values, "General.PlatformName", "ONE ERP"),
            DefaultPageSize = IntValue(values, "General.DefaultPageSize", 25),
            DefaultLandingPage = Value(values, "General.DefaultLandingPage", "dashboard"),
            SessionTimeoutMinutes = IntValue(values, "General.SessionTimeoutMinutes", 30),
            SelfRegistration = BoolValue(values, "General.SelfRegistration"),
            MaintenanceMode = BoolValue(values, "General.MaintenanceMode")
        };
    }

    public async Task<RegionalSettingsDto> GetRegionalAsync()
    {
        var values = await ReadAsync("Regional.");
        return new RegionalSettingsDto
        {
            DefaultCountryCode = NullableValue(values, "Regional.DefaultCountryCode"),
            DefaultCurrencyCode = NullableValue(values, "Regional.DefaultCurrencyCode"),
            DefaultTimeZoneCode = NullableValue(values, "Regional.DefaultTimeZoneCode"),
            DefaultLanguageCode = NullableValue(values, "Regional.DefaultLanguageCode"),
            DateFormat = Value(values, "Regional.DateFormat", "dd/MM/yyyy"),
            TimeFormat = Value(values, "Regional.TimeFormat", "24-hour"),
            NumberFormat = Value(values, "Regional.NumberFormat", "1,234.56"),
            FirstDayOfWeek = Value(values, "Regional.FirstDayOfWeek", "Monday")
        };
    }

    public async Task<GeneralDefaultsDto> UpdateGeneralAsync(UpdateGeneralDefaultsRequest request, string? actor)
    {
        ValidateGeneral(request);
        var before = await GetGeneralAsync();
        if (request.MaintenanceMode && !before.MaintenanceMode && !request.ConfirmMaintenanceMode)
            throw new DomainException("Confirm enabling global maintenance mode before saving.", 400);

        var values = new Dictionary<string, string?>
        {
            ["General.PlatformName"] = request.PlatformName.Trim(),
            ["General.DefaultPageSize"] = request.DefaultPageSize.ToString(),
            ["General.DefaultLandingPage"] = request.DefaultLandingPage,
            ["General.SessionTimeoutMinutes"] = request.SessionTimeoutMinutes.ToString(),
            ["General.SelfRegistration"] = request.SelfRegistration ? "true" : "false",
            ["General.MaintenanceMode"] = request.MaintenanceMode ? "true" : "false",
            ["General.MaintenanceModeOverride"] = request.MaintenanceMode ? "true" : "false"
        };
        await WriteAsync(values, actor);
        var after = await GetGeneralAsync();
        await _audit.WriteAsync("PlatformSettings", "GeneralDefaults", "Update", actor,
            oldValues: JsonSerializer.Serialize(before), newValues: JsonSerializer.Serialize(after));
        return after;
    }

    public async Task<RegionalSettingsDto> UpdateRegionalAsync(UpdateRegionalSettingsRequest request, string? actor)
    {
        ValidateRegional(request);
        await ValidateMastersAsync(request);
        var before = await GetRegionalAsync();
        var values = new Dictionary<string, string?>
        {
            ["Regional.DefaultCountryCode"] = request.DefaultCountryCode?.Trim().ToUpperInvariant(),
            ["Regional.DefaultCurrencyCode"] = request.DefaultCurrencyCode?.Trim().ToUpperInvariant(),
            ["Regional.DefaultTimeZoneCode"] = request.DefaultTimeZoneCode?.Trim(),
            ["Regional.DefaultLanguageCode"] = request.DefaultLanguageCode?.Trim().ToLowerInvariant(),
            ["Regional.DateFormat"] = request.DateFormat,
            ["Regional.TimeFormat"] = request.TimeFormat,
            ["Regional.NumberFormat"] = request.NumberFormat,
            ["Regional.FirstDayOfWeek"] = request.FirstDayOfWeek
        };
        await WriteAsync(values, actor);
        var after = await GetRegionalAsync();
        await _audit.WriteAsync("PlatformSettings", "RegionalSettings", "Update", actor,
            oldValues: JsonSerializer.Serialize(before), newValues: JsonSerializer.Serialize(after));
        return after;
    }

    private async Task<Dictionary<string, string?>> ReadAsync(string prefix)
    {
        using var db = _connections.CreatePlatformConnection();
        var rows = await db.QueryAsync<SettingPair>(
            "SELECT SettingKey, SettingValue FROM dbo.Settings WHERE SettingKey LIKE @prefix + '%'", new { prefix });
        return rows.ToDictionary(x => x.SettingKey, x => x.SettingValue, StringComparer.OrdinalIgnoreCase);
    }

    private async Task WriteAsync(Dictionary<string, string?> values, string? actor)
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();
        foreach (var value in values)
            await db.ExecuteAsync(@"
                IF EXISTS (SELECT 1 FROM dbo.Settings WHERE SettingKey = @key)
                    UPDATE dbo.Settings SET SettingValue = @value, UpdatedBy = @actor, UpdatedDate = SYSUTCDATETIME() WHERE SettingKey = @key;
                ELSE
                    INSERT dbo.Settings (SettingKey, SettingValue, Description, UpdatedBy) VALUES (@key, @value, @description, @actor);",
                new { key = value.Key, value = value.Value, description = "Platform default setting", actor }, tx);
        tx.Commit();
    }

    private async Task ValidateMastersAsync(RegionalSettingsDto request)
    {
        using var db = _connections.CreatePlatformConnection();
        if (!string.IsNullOrWhiteSpace(request.DefaultCountryCode) && await db.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Countries WHERE CountryCode=@code AND IsActive=1", new { code = request.DefaultCountryCode.Trim().ToUpperInvariant() }) == 0)
            throw new DomainException("Default country must reference an active Country Master record.");
        if (!string.IsNullOrWhiteSpace(request.DefaultCurrencyCode) && await db.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Currencies WHERE CurrencyCode=@code AND IsActive=1", new { code = request.DefaultCurrencyCode.Trim().ToUpperInvariant() }) == 0)
            throw new DomainException("Default currency must reference an active Currency Master record.");
        if (!string.IsNullOrWhiteSpace(request.DefaultTimeZoneCode) && await db.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.TimeZones WHERE TimeZoneCode=@code AND IsActive=1", new { code = request.DefaultTimeZoneCode.Trim() }) == 0)
            throw new DomainException("Default time zone must reference an active Time Zone Master record.");
        if (!string.IsNullOrWhiteSpace(request.DefaultLanguageCode) && await db.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Languages WHERE LanguageCode=@code AND IsActive=1", new { code = request.DefaultLanguageCode.Trim().ToLowerInvariant() }) == 0)
            throw new DomainException("Default language must reference an active Language Master record.");
    }

    private static void ValidateGeneral(GeneralDefaultsDto request)
    {
        if (string.IsNullOrWhiteSpace(request.PlatformName) || request.PlatformName.Trim().Length > 200) throw new DomainException("Platform name is required and must be 200 characters or fewer.");
        if (request.DefaultPageSize is not (10 or 25 or 50 or 100)) throw new DomainException("Default page size must be 10, 25, 50, or 100.");
        if (!AllowedLandingPages.Contains(request.DefaultLandingPage, StringComparer.OrdinalIgnoreCase)) throw new DomainException("Default landing page is invalid.");
        if (request.SessionTimeoutMinutes is < 5 or > 1440) throw new DomainException("Session timeout must be between 5 and 1440 minutes.");
    }

    private static void ValidateRegional(RegionalSettingsDto request)
    {
        if (string.IsNullOrWhiteSpace(request.DefaultCountryCode)) throw new DomainException("Default country is required.");
        if (string.IsNullOrWhiteSpace(request.DefaultCurrencyCode)) throw new DomainException("Default currency is required.");
        if (string.IsNullOrWhiteSpace(request.DefaultTimeZoneCode)) throw new DomainException("Default time zone is required.");
        if (string.IsNullOrWhiteSpace(request.DefaultLanguageCode)) throw new DomainException("Default language is required.");
        if (!AllowedDateFormats.Contains(request.DateFormat)) throw new DomainException("Date format is invalid.");
        if (!AllowedTimeFormats.Contains(request.TimeFormat)) throw new DomainException("Time format is invalid.");
        if (!AllowedNumberFormats.Contains(request.NumberFormat)) throw new DomainException("Number format is invalid.");
        if (!AllowedDays.Contains(request.FirstDayOfWeek, StringComparer.OrdinalIgnoreCase)) throw new DomainException("First day of week is invalid.");
    }

    private static string Value(IReadOnlyDictionary<string, string?> values, string key, string fallback) => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;
    private static string? NullableValue(IReadOnlyDictionary<string, string?> values, string key) => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
    private static int IntValue(IReadOnlyDictionary<string, string?> values, string key, int fallback) => int.TryParse(NullableValue(values, key), out var value) ? value : fallback;
    private static bool BoolValue(IReadOnlyDictionary<string, string?> values, string key) => bool.TryParse(NullableValue(values, key), out var value) && value;
}
