using ONEERP.Platform.API.DTOs;
using ONEERP.Platform.API.Models;
using ONEERP.Platform.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;

namespace ONEERP.Platform.API.Services;

public interface IPlanService
{
    Task<PaginatedResult<PlanDto>> GetPagedAsync(int pageNumber, int pageSize, string search);
    Task<PlanDto> GetByIdAsync(int planId);
    Task<IEnumerable<PlanDto>> GetActiveAsync();
    Task<string> GetNextCodeAsync();
    Task<PlanDto> CreateAsync(CreatePlanRequest request, string? currentUser);
    Task<PlanDto> UpdateAsync(int planId, UpdatePlanRequest request, string? currentUser);
    Task<bool> DeleteAsync(int planId, string? currentUser);
}

public class PlanService : IPlanService
{
    private readonly IPlanRepository _repository;
    private readonly ISubscriptionRepository _subscriptionRepository;
    private readonly IAuditService _auditService;

    public PlanService(IPlanRepository repository, ISubscriptionRepository subscriptionRepository, IAuditService auditService)
    {
        _repository = repository;
        _subscriptionRepository = subscriptionRepository;
        _auditService = auditService;
    }

    public async Task<PaginatedResult<PlanDto>> GetPagedAsync(int pageNumber, int pageSize, string search)
    {
        var normalizedPage = pageNumber < 1 ? 1 : pageNumber;
        var normalizedSize = pageSize < 1 ? 10 : pageSize;

        var items = await _repository.GetPagedAsync(normalizedPage, normalizedSize, search);
        var total = await _repository.CountAsync(search);

        return new PaginatedResult<PlanDto>
        {
            Items = items.Select(PlanMapper.ToDto).ToList(),
            TotalCount = total,
            PageNumber = normalizedPage,
            PageSize = normalizedSize
        };
    }

    public async Task<PlanDto> GetByIdAsync(int planId)
    {
        var plan = await _repository.GetByIdAsync(planId)
            ?? throw new NotFoundException($"Plan '{planId}' was not found.");
        return PlanMapper.ToDto(plan);
    }

    public async Task<IEnumerable<PlanDto>> GetActiveAsync()
    {
        var plans = await _repository.GetAllAsync();
        return plans.Select(PlanMapper.ToDto);
    }

    public Task<string> GetNextCodeAsync() => _repository.GetNextCodeAsync();

    public async Task<PlanDto> CreateAsync(CreatePlanRequest request, string? currentUser)
    {
        await EnsurePlanReferencesAsync(request.CountryCode, request.CurrencyCode);

        var plan = new Plan
        {
            PlanName = request.PlanName,
            Description = request.Description,
            CountryCode = request.CountryCode,
            CountryName = request.CountryName,
            CurrencyCode = request.CurrencyCode,
            MonthlyPrice = request.MonthlyPrice,
            AnnualPrice = request.AnnualPrice,
            MaxUsers = request.MaxUsers,
            MaxCompanies = request.MaxCompanies,
            IsActive = request.IsActive,
            CreatedBy = currentUser,
            ModifiedBy = currentUser
        };

        plan.PlanId = await _repository.InsertAsync(plan);
        await _auditService.WriteAsync("Plan", plan.PlanId.ToString(), "Create", currentUser);

        return PlanMapper.ToDto(plan);
    }

    public async Task<PlanDto> UpdateAsync(int planId, UpdatePlanRequest request, string? currentUser)
    {
        var plan = await _repository.GetByIdAsync(planId)
            ?? throw new NotFoundException($"Plan '{planId}' was not found.");

        await EnsurePlanReferencesAsync(request.CountryCode, request.CurrencyCode);

        plan.PlanName = request.PlanName;
        plan.Description = request.Description;
        plan.CountryCode = request.CountryCode;
        plan.CountryName = request.CountryName;
        plan.CurrencyCode = request.CurrencyCode;
        plan.MonthlyPrice = request.MonthlyPrice;
        plan.AnnualPrice = request.AnnualPrice;
        plan.MaxUsers = request.MaxUsers;
        plan.MaxCompanies = request.MaxCompanies;
        plan.IsActive = request.IsActive;
        plan.ModifiedBy = currentUser;

        await _repository.UpdateAsync(plan);
        await _auditService.WriteAsync("Plan", planId.ToString(), "Update", currentUser);

        return PlanMapper.ToDto(plan);
    }

    public async Task<bool> DeleteAsync(int planId, string? currentUser)
    {
        var plan = await _repository.GetByIdAsync(planId)
            ?? throw new NotFoundException($"Plan '{planId}' was not found.");

        if (plan.IsActive)
            throw new DomainException("Active plans cannot be deleted. Deactivate the plan first.");

        var assignments = await _repository.CountActiveAssignmentsAsync(planId);
        if (assignments > 0)
            throw new DomainException($"Plan cannot be deleted because it is assigned to {assignments} active tenant or subscription record(s). Reassign them first.");

        await _repository.SoftDeleteAsync(planId, currentUser);
        await _auditService.WriteAsync("Plan", planId.ToString(), "Delete", currentUser);
        return true;
    }

    /// <summary>
    /// Plans price in an explicit currency of an explicit country, so both codes
    /// must exist in the active regional masters before a plan row is written.
    /// </summary>
    private async Task EnsurePlanReferencesAsync(string countryCode, string currencyCode)
    {
        if (!await _repository.CountryCodeExistsAsync(countryCode))
            throw new DomainException($"Country '{countryCode}' does not exist in the Countries master (or is inactive).");
        if (!await _repository.CurrencyCodeExistsAsync(currencyCode))
            throw new DomainException($"Currency '{currencyCode}' does not exist in the Currencies master (or is inactive).");
    }
}
