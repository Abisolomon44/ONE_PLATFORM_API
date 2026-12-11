using FluentValidation;
using System.Globalization;
using System.Text.RegularExpressions;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;

namespace ONEERP.ERP.API.Services;

public static class SettingsPolicy
{
    public static readonly IReadOnlySet<string> SupportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { "DefaultLanguage", "DateFormat", "TimeZone", "TimeFormat", "NumberFormat", "Currency", "DecimalPrecision" };

    public static bool IsSupported(string key) => !string.IsNullOrWhiteSpace(key) && SupportedKeys.Contains(key);

    public static string? Validate(string key, string? value)
    {
        if (!IsSupported(key)) return $"Unsupported setting key '{key}'.";
        if (string.IsNullOrWhiteSpace(value)) return $"{key} is required.";
        value = value.Trim();
        return key.ToLowerInvariant() switch
        {
            "defaultlanguage" => value.Length <= 10 ? null : "DefaultLanguage must be at most 10 characters.",
            "currency" => Regex.IsMatch(value, "^[A-Za-z]{3,10}$") ? null : "Currency must be a valid currency code.",
            "timezone" => value.Length <= 100 ? null : "TimeZone must be at most 100 characters.",
            "dateformat" => value.Length <= 20 ? null : "DateFormat must be at most 20 characters.",
            "timeformat" => value is "HH:mm" or "hh:mm a" or "HH:mm:ss" or "hh:mm:ss a" ? null : "TimeFormat is not supported.",
            "numberformat" => value.Length <= 20 ? null : "NumberFormat must be at most 20 characters.",
            "decimalprecision" => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 6 ? null : "DecimalPrecision must be between 0 and 6.",
            _ => null
        };
    }
}

public interface ISettingsService
{
    Task<IEnumerable<ApplicationSetting>> GetAllAsync();
    Task<bool> UpdateAsync(UpdateSettingsRequest request, string currentUser);
}

public class SettingsService : ISettingsService
{
    private readonly IApplicationSettingRepository _repository;
    private readonly IAuditService _auditService;

    public SettingsService(IApplicationSettingRepository repository, IAuditService auditService)
    {
        _repository = repository;
        _auditService = auditService;
    }

    public async Task<IEnumerable<ApplicationSetting>> GetAllAsync() => await _repository.GetAllAsync();

    public async Task<bool> UpdateAsync(UpdateSettingsRequest request, string currentUser)
    {
        if (request.Settings is null || request.Settings.Count == 0) return false;
        foreach (var (key, value) in request.Settings)
        {
            var error = SettingsPolicy.Validate(key, value);
            if (error is not null) throw new ValidationException(error);
            await _repository.UpsertAsync(key, value?.Trim(), currentUser);
        }
        await _auditService.WriteAsync("ApplicationSetting", null, "Update", string.IsNullOrWhiteSpace(currentUser) ? "unknown" : currentUser);
        return true;
    }
}


