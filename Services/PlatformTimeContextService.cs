using Dapper;
using ONEERP.Platform.API.Data;

namespace ONEERP.Platform.API.Services;

public sealed record PlatformTimeContextDto(
    DateTime UtcNow,
    string TimeZoneId,
    string LocalDateTime,
    string DateFormat,
    string TimeFormat,
    string Locale,
    string FirstDayOfWeek);

public interface IPlatformTimeContextService
{
    Task<PlatformTimeContextDto> GetAsync(CancellationToken cancellationToken = default);
    DateTime ConvertUtcToLocal(DateTime utc, string timeZoneId);
}

public sealed class PlatformTimeContextService(IDbConnectionFactory connections) : IPlatformTimeContextService
{
    public async Task<PlatformTimeContextDto> GetAsync(CancellationToken cancellationToken = default)
    {
        using var db = connections.CreatePlatformConnection();
        var values = (await db.QueryAsync<(string SettingKey, string? SettingValue)>(
            "SELECT SettingKey, SettingValue FROM dbo.Settings WHERE SettingKey LIKE 'Regional.%'"))
            .ToDictionary(x => x.SettingKey, x => x.SettingValue, StringComparer.OrdinalIgnoreCase);

        var timeZoneId = Value(values, "Regional.DefaultTimeZoneCode", "UTC");
        var utcNow = DateTime.UtcNow;
        var local = ConvertUtcToLocal(utcNow, timeZoneId);
        return new PlatformTimeContextDto(
            utcNow,
            ResolveTimeZone(timeZoneId).Id,
            local.ToString("O"),
            Value(values, "Regional.DateFormat", "yyyy-MM-dd"),
            Value(values, "Regional.TimeFormat", "24-hour"),
            Value(values, "Regional.Locale", "en-US"),
            Value(values, "Regional.FirstDayOfWeek", "Monday"));
    }

    public DateTime ConvertUtcToLocal(DateTime utc, string timeZoneId)
    {
        var normalized = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(normalized, ResolveTimeZone(timeZoneId));
    }

    private static TimeZoneInfo ResolveTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
        catch (InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }

    private static string Value(IReadOnlyDictionary<string, string?> values, string key, string fallback) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;
}
