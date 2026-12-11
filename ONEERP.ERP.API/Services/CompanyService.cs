using System.Data;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Services;

public interface ICompanyService
{
    Task<PaginatedResult<CompanyDto>> GetPagedAsync(int pageNumber, int pageSize, string search);
    Task<CompanyDto> GetByIdAsync(int companyId);
    Task<string> GetNextCodeAsync();
    Task<CompanyDto> CreateAsync(CreateCompanyRequest request);
    Task<CompanyDto> UpdateAsync(int companyId, UpdateCompanyRequest request);
    Task<bool> DeleteAsync(int companyId);
}

public class CompanyService : ICompanyService
{
    private readonly ICompanyRepository _companyRepository;
    private readonly IEntityService _entityService;
    private readonly IEntityRepository _entityRepository;
    private readonly IAddressTypeRepository _addressTypeRepository;
    private readonly ICompanyGroupRepository _companyGroupRepository;
    private readonly IBusinessCategoryRepository _businessCategoryRepository;
    private readonly ICountryRepository _countryRepository;
    private readonly IFinancialYearRepository _financialYearRepository;
    private readonly IWarehouseRepository _warehouseRepository;
    private readonly IAuditService _auditService;
    private readonly ICurrentUser _currentUser;
    private readonly IDataScopeResolver _dataScopeResolver;
    private readonly TenantAccessor _tenantAccessor;
    private readonly ITenantConnectionResolver _tenantResolver;
    private readonly IReferenceIntegrityGuard _referenceGuard;

    public CompanyService(ICompanyRepository companyRepository, IEntityService entityService, IEntityRepository entityRepository, ICompanyGroupRepository companyGroupRepository, IBusinessCategoryRepository businessCategoryRepository, ICountryRepository countryRepository, IFinancialYearRepository financialYearRepository, IWarehouseRepository warehouseRepository, IAuditService auditService, ICurrentUser currentUser, IDataScopeResolver dataScopeResolver, TenantAccessor tenantAccessor, ITenantConnectionResolver tenantResolver, IReferenceIntegrityGuard referenceGuard, IAddressTypeRepository addressTypeRepository)
    {
        _companyRepository = companyRepository;
        _entityService = entityService;
        _entityRepository = entityRepository;
        _addressTypeRepository = addressTypeRepository;
        _companyGroupRepository = companyGroupRepository;
        _businessCategoryRepository = businessCategoryRepository;
        _countryRepository = countryRepository;
        _financialYearRepository = financialYearRepository;
        _warehouseRepository = warehouseRepository;
        _auditService = auditService;
        _currentUser = currentUser;
        _dataScopeResolver = dataScopeResolver;
        _tenantAccessor = tenantAccessor;
        _tenantResolver = tenantResolver;
        _referenceGuard = referenceGuard;
    }

    public async Task<PaginatedResult<CompanyDto>> GetPagedAsync(int pageNumber, int pageSize, string search)
    {
        var normalizedPage = pageNumber < 1 ? 1 : pageNumber;
        var normalizedSize = pageSize < 1 ? 10 : pageSize;

        // null => unrestricted (super admin). Otherwise the IN-list is applied in SQL before pagination.
        var allowedCompanyIds = await _dataScopeResolver.GetAllowedCompanyIdsAsync();
        var (items, total) = await _companyRepository.GetPagedScopedAsync(normalizedPage, normalizedSize, search, allowedCompanyIds);

        return new PaginatedResult<CompanyDto>
        {
            Items = items.Select(ToDto).ToList(),
            TotalCount = total,
            PageNumber = normalizedPage,
            PageSize = normalizedSize
        };
    }

    public async Task<CompanyDto> GetByIdAsync(int companyId)
    {
        if (!await _dataScopeResolver.CanAccessCompanyAsync(companyId))
            throw new NotFoundException($"Company '{companyId}' was not found.");
        var company = await _companyRepository.GetByIdAsync(companyId)
            ?? throw new NotFoundException($"Company '{companyId}' was not found.");

        return ToDto(company);
    }

    public async Task<string> GetNextCodeAsync()
        => await _companyRepository.GetNextCodeAsync();

    public async Task<CompanyDto> CreateAsync(CreateCompanyRequest request)
    {
        var tenant = await _tenantResolver.ResolveTenantAsync(_currentUser.TenantCode);
        if (tenant.MaxCompanies > 0 && await _companyRepository.CountAsync(string.Empty) >= tenant.MaxCompanies)
            throw new DomainException($"Company limit reached for this tenant ({tenant.MaxCompanies}).", 400);

        var companyCode = string.IsNullOrWhiteSpace(request.CompanyCode)
            ? await _companyRepository.GetNextCodeAsync()
            : request.CompanyCode.Trim();

        if (await _companyRepository.CodeInUseAsync(companyCode))
            throw new DomainException($"Company code '{companyCode}' is already in use.");

        await ValidateReferencesAsync(request.CompanyGroupId, request.DefaultFinancialYearId, request.DefaultWarehouseId, request.BusinessCategoryId, request.CountryId, resolvingCompanyId: null);

        // Code-assignment race (P2.3): /next-code is advisory only. The unique DB index
        // (UQ_Companies_CompanyCode) is authoritative — a concurrent create that wins the
        // race surfaces as SQL error 2601/2627, which we translate into the same controlled
        // conflict message instead of a raw 500. See MapUniqueViolation below.

        await ValidateBillingAddressAsync(request);

        var company = new Company
        {
            CompanyCode = companyCode,
            CompanyName = request.CompanyName.Trim(),
            ShortName = request.ShortName?.Trim(),
            Abbreviation = request.Abbreviation?.Trim(),
            BusinessTypeId = request.BusinessTypeId,
            IndustryTypeId = request.IndustryTypeId,
            BusinessCategoryId = request.BusinessCategoryId,
            CountryId = request.CountryId,
            GSTRegistrationTypeId = request.GSTRegistrationTypeId,
            GSTNumber = request.GSTNumber?.Trim(),
            PANNumber = request.PANNumber?.Trim(),
            TANNumber = request.TANNumber?.Trim(),
            CINNumber = request.CINNumber?.Trim(),
            RegistrationNumber = request.RegistrationNumber?.Trim(),
            CurrencyId = request.CurrencyId,
            LanguageId = request.LanguageId,
            TimeZoneId = request.TimeZoneId,
            CompanyGroupId = request.CompanyGroupId,
            BusinessUnitId = request.BusinessUnitId,
            Website = request.Website?.Trim(),
            Email = request.Email?.Trim(),
            Phone = request.Phone?.Trim(),
            Mobile = request.Mobile?.Trim(),
            LogoUrl = request.LogoUrl,
            DefaultFinancialYearId = request.DefaultFinancialYearId,
            MultiBranchEnabled = request.MultiBranchEnabled,
            MultiWarehouseEnabled = request.MultiWarehouseEnabled,
            MultiCurrencyEnabled = request.MultiCurrencyEnabled,
            DateFormat = request.DateFormat,
            TimeFormat = request.TimeFormat,
            NumberFormat = request.NumberFormat,
            FirstDayOfWeek = request.FirstDayOfWeek,
            DefaultWarehouseId = request.DefaultWarehouseId,
            Theme = request.Theme,
            PrimaryColor = request.PrimaryColor,
            SecondaryColor = request.SecondaryColor,
            Remarks = request.Remarks,
            IsActive = true,
            IsBlocked = false,
            CreatedBy = _currentUser.UserId,
            ModifiedBy = _currentUser.UserId
        };

        var hasEntityPayload = request.Entity is not null &&
            ((request.Entity.Addresses?.Count ?? 0) + (request.Entity.Contacts?.Count ?? 0) +
             (request.Entity.Files?.Count ?? 0) + (request.Entity.Notes?.Count ?? 0) +
             (request.Entity.Tags?.Count ?? 0)) > 0;

        if (request.EntityId.HasValue)
        {
            // ---- Attach an EXISTING Entity (validated) — no new Entity row is created. ----
            var entity = await _entityRepository.GetByIdAsync(request.EntityId.Value)
                ?? throw new DomainException($"Entity '{request.EntityId.Value}' was not found and cannot be attached.");

            if (await _entityRepository.IsEntityLinkedToMasterAsync(request.EntityId.Value))
                throw new DomainException($"Entity '{request.EntityId.Value}' is already linked to another business master and cannot be reused.");

            company.EntityId = request.EntityId.Value;
            company.Id = await _companyRepository.InsertAsync(company);
        }
        else if (hasEntityPayload)
        {
            // ---- Atomic path: create the Entity + children and the Company row in ONE transaction. ----
            using var connection = _tenantAccessor.OpenTenantConnection();
            using var transaction = connection.BeginTransaction();

            var entity = new Entity
            {
                EntityType = "COMPANY",
                EntityCode = await _entityRepository.GetNextCodeAsync("COMPANY", connection, transaction),
                EntityName = company.CompanyName,
                IsActive = true,
                CreatedBy = _currentUser.UserId,
                ModifiedBy = _currentUser.UserId
            };

            var entityDto = await _entityService.CreateWithinTransactionAsync(entity, request.Entity, connection, transaction);
            company.EntityId = entityDto.EntityId;            company.Id = await _companyRepository.InsertAsync(company, connection, transaction);
            transaction.Commit();
        }
        else
        {
            company.Id = await _companyRepository.InsertAsync(company);
        }

        await _auditService.WriteAsync("Company", company.Id.ToString(), "Create", _currentUser.Username);

        return ToDto(company);
    }

    private async Task ValidateBillingAddressAsync(CreateCompanyRequest request)
    {
        var billingType = await _addressTypeRepository.GetByNameAsync("Billing")
            ?? throw new DomainException("Billing address type is not configured.", 400);

        IReadOnlyList<AddressDto> addresses;
        if (request.EntityId.HasValue)
        {
            addresses = (await _entityRepository.GetAddressesAsync(request.EntityId.Value)).ToList();
        }
        else
        {
            addresses = (request.Entity?.Addresses ?? new List<CreateAddressRequest>())
                .Select(a => new AddressDto
                {
                    AddressTypeId = a.AddressTypeId,
                    AddressLine1 = a.AddressLine1,
                    CityId = a.CityId,
                    StateId = a.StateId,
                    CountryId = a.CountryId,
                    PostalCode = a.PostalCode
                }).ToList();
        }

        if (addresses.Count != 1 || addresses[0].AddressTypeId != billingType.AddressTypeId)
            throw new DomainException("Exactly one Billing Address is required.", 400);

        var address = addresses[0];
        if (string.IsNullOrWhiteSpace(address.AddressLine1) ||
            string.IsNullOrWhiteSpace(address.PostalCode) ||
            address.CityId is null or <= 0 || address.StateId is null or <= 0 ||
            address.CountryId is null or <= 0)
            throw new DomainException("Billing Address requires Address Line 1, city, state, postal code, and country.", 400);
    }

    /// <summary>SQL Server unique-index violation (2601 = duplicate key in index, 2627 = constraint).</summary>
    private static bool IsUniqueViolation(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is Microsoft.Data.SqlClient.SqlException se && (se.Number == 2601 || se.Number == 2627))
                return true;
        }
        return false;
    }

    public async Task<CompanyDto> UpdateAsync(int companyId, UpdateCompanyRequest request)
    {
        if (!await _dataScopeResolver.CanAccessCompanyAsync(companyId))
            throw new NotFoundException($"Company '{companyId}' was not found.");
        var company = await _companyRepository.GetByIdAsync(companyId)
            ?? throw new NotFoundException($"Company '{companyId}' was not found.");

        await ValidateBillingAddressAsync(new CreateCompanyRequest { EntityId = company.EntityId });

        if (request.IsSetupCompleted == true &&
            (!_currentUser.HasRole("Administrator") || _currentUser.IsSuperAdmin))
            throw new DomainException("Only the tenant Administrator can complete company setup.", 403);
        if (company.IsSetupCompleted && request.IsSetupCompleted == false)
            throw new DomainException("Company setup can only be completed once.", 400);

        await ValidateReferencesAsync(request.CompanyGroupId, request.DefaultFinancialYearId, request.DefaultWarehouseId, request.BusinessCategoryId, request.CountryId, resolvingCompanyId: companyId);

        company.CompanyName = request.CompanyName.Trim();
        company.ConcurrencyVersion = request.ConcurrencyVersion;
        company.ShortName = request.ShortName?.Trim();
        company.Abbreviation = request.Abbreviation?.Trim();
        company.BusinessTypeId = request.BusinessTypeId;
        company.IndustryTypeId = request.IndustryTypeId;
        company.BusinessCategoryId = request.BusinessCategoryId;
        company.CountryId = request.CountryId;
        company.GSTRegistrationTypeId = request.GSTRegistrationTypeId;
        company.GSTNumber = request.GSTNumber?.Trim();
        company.PANNumber = request.PANNumber?.Trim();
        company.TANNumber = request.TANNumber?.Trim();
        company.CINNumber = request.CINNumber?.Trim();
        company.RegistrationNumber = request.RegistrationNumber?.Trim();
        company.CurrencyId = request.CurrencyId;
        company.LanguageId = request.LanguageId;
        company.TimeZoneId = request.TimeZoneId;
        company.IsActive = request.IsActive;
        company.IsBlocked = request.IsBlocked;
        if (request.IsSetupCompleted.HasValue) company.IsSetupCompleted = request.IsSetupCompleted.Value;
        company.CompanyGroupId = request.CompanyGroupId;
        company.BusinessUnitId = request.BusinessUnitId;
        company.Website = request.Website?.Trim();
        company.Email = request.Email?.Trim();
        company.Phone = request.Phone?.Trim();
        company.Mobile = request.Mobile?.Trim();
        company.LogoUrl = request.LogoUrl;
        company.LogoData = request.LogoData;
        company.DefaultFinancialYearId = request.DefaultFinancialYearId;
        company.MultiBranchEnabled = request.MultiBranchEnabled ?? company.MultiBranchEnabled;
        company.MultiWarehouseEnabled = request.MultiWarehouseEnabled ?? company.MultiWarehouseEnabled;
        company.MultiCurrencyEnabled = request.MultiCurrencyEnabled ?? company.MultiCurrencyEnabled;
        company.DateFormat = request.DateFormat;
        company.TimeFormat = request.TimeFormat;
        company.NumberFormat = request.NumberFormat;
        company.FirstDayOfWeek = request.FirstDayOfWeek;
        company.DefaultWarehouseId = request.DefaultWarehouseId;
        company.Theme = request.Theme;
        company.PrimaryColor = request.PrimaryColor;
        company.SecondaryColor = request.SecondaryColor;
        company.Remarks = request.Remarks;
        company.ModifiedBy = _currentUser.UserId;

        // Optimistic concurrency: when the client supplies a rowversion token, a stale
        // write is rejected as a conflict instead of silently overwriting newer data.
        if (request.ConcurrencyVersion is not null)
        {
            var updated = await _companyRepository.UpdateWithVersionAsync(company);
            if (!updated)
                throw new DomainException("This company was changed by another user. Reload it and re-apply your changes.", 409);
            await _auditService.WriteAsync("Company", companyId.ToString(), "Update", _currentUser.Username);
        }
        else
        {
            await _companyRepository.UpdateAsync(company);
            await _auditService.WriteAsync("Company", companyId.ToString(), "Update", _currentUser.Username);
        }

        // Re-read so the response carries the NEW rowversion token.
        var refreshed = await _companyRepository.GetByIdAsync(companyId) ?? company;
        return ToDto(refreshed);
    }

    public async Task<bool> DeleteAsync(int companyId)
    {
        if (!await _dataScopeResolver.CanAccessCompanyAsync(companyId))
            throw new NotFoundException($"Company '{companyId}' was not found.");
        var company = await _companyRepository.GetByIdAsync(companyId)
            ?? throw new NotFoundException($"Company '{companyId}' was not found.");

        await _referenceGuard.EnsureNotReferencedAsync("Companies", "Id", companyId, "company");

        await _companyRepository.SoftDeleteAsync(companyId, _currentUser.UserId);
        await _auditService.WriteAsync("Company", companyId.ToString(), "Delete", _currentUser.Username);
        return true;
    }

    /// <summary>
    /// Validates optional reference fields for create/update:
    ///  - CompanyGroupId must exist (global master, no tenant ownership by design).
    ///  - DefaultFinancialYearId must belong to the SAME company (cross-company FY rejected).
    ///  - DefaultWarehouseId must belong to the SAME company.
    /// For create, financial year / warehouse can only be validated post-insert when the
    /// company id exists, so a pre-populated DefaultFinancialYearId/DefaultWarehouseId is
    /// rejected unless the referenced row is company-neutral or matches the new company id
    /// (which is generated inside the transaction). Creation-time values pointing at another
    /// company are always refused.
    /// </summary>
    private async Task ValidateReferencesAsync(int? companyGroupId, int? defaultFinancialYearId, int? defaultWarehouseId, int? businessCategoryId, int? countryId, int? resolvingCompanyId)
    {
        if (companyGroupId.HasValue)
        {
            var group = await _companyGroupRepository.GetByIdAsync(companyGroupId.Value)
                ?? throw new DomainException($"Company group '{companyGroupId.Value}' was not found.");
            if (!group.IsActive)
                throw new DomainException($"Company group '{companyGroupId.Value}' is inactive.");
        }

        if (businessCategoryId.HasValue)
        {
            var category = await _businessCategoryRepository.GetByIdAsync(businessCategoryId.Value)
                ?? throw new DomainException($"Business category '{businessCategoryId.Value}' was not found.");
            if (!category.IsActive)
                throw new DomainException($"Business category '{businessCategoryId.Value}' is inactive.");
        }

        if (countryId.HasValue)
        {
            var country = await _countryRepository.GetByIdAsync(countryId.Value)
                ?? throw new DomainException($"Country '{countryId.Value}' was not found.");
            if (!country.IsActive)
                throw new DomainException($"Country '{country.Name}' is inactive.");
        }

        if (defaultFinancialYearId.HasValue)
        {
            var fy = await _financialYearRepository.GetByIdAsync(defaultFinancialYearId.Value)
                ?? throw new DomainException($"Financial year '{defaultFinancialYearId.Value}' was not found.");
            var mustMatch = resolvingCompanyId ?? _currentUser.CompanyId;
            if (mustMatch > 0 && fy.CompanyId != mustMatch)
                throw new DomainException($"Financial year '{defaultFinancialYearId.Value}' belongs to another company and cannot be used as this company's default.");
        }

        if (defaultWarehouseId.HasValue)
        {
            var wh = await _warehouseRepository.GetByIdAsync(defaultWarehouseId.Value)
                ?? throw new DomainException($"Warehouse '{defaultWarehouseId.Value}' was not found.");
            var mustMatch = resolvingCompanyId ?? _currentUser.CompanyId;
            if (mustMatch > 0 && wh.CompanyId != mustMatch)
                throw new DomainException($"Warehouse '{defaultWarehouseId.Value}' belongs to another company and cannot be used as this company's default.");
        }
    }

    private static CompanyDto ToDto(Company c) => new()
    {
        Id = c.Id,
        EntityId = c.EntityId,
        CompanyCode = c.CompanyCode,
        CompanyName = c.CompanyName,
        ShortName = c.ShortName,
        Abbreviation = c.Abbreviation,
        BusinessTypeId = c.BusinessTypeId,
        IndustryTypeId = c.IndustryTypeId,
        BusinessCategoryId = c.BusinessCategoryId,
        CountryId = c.CountryId,
        GSTRegistrationTypeId = c.GSTRegistrationTypeId,
        GSTNumber = c.GSTNumber,
        PANNumber = c.PANNumber,
        TANNumber = c.TANNumber,
        CINNumber = c.CINNumber,
        RegistrationNumber = c.RegistrationNumber,
        CurrencyId = c.CurrencyId,
        LanguageId = c.LanguageId,
        TimeZoneId = c.TimeZoneId,
        IsActive = c.IsActive,
        IsBlocked = c.IsBlocked,
        IsSetupCompleted = c.IsSetupCompleted,
        LastLoginDate = c.LastLoginDate,
        CreatedBy = c.CreatedBy,
        CreatedDate = c.CreatedDate,
        ModifiedBy = c.ModifiedBy,
        ModifiedDate = c.ModifiedDate,
        CompanyGroupId = c.CompanyGroupId,
        BusinessUnitId = c.BusinessUnitId,
        Website = c.Website,
        Email = c.Email,
        Phone = c.Phone,
        Mobile = c.Mobile,
        LogoUrl = c.LogoUrl,
        LogoData = c.LogoData,
        DefaultFinancialYearId = c.DefaultFinancialYearId,
        MultiBranchEnabled = c.MultiBranchEnabled,
        MultiWarehouseEnabled = c.MultiWarehouseEnabled,
        MultiCurrencyEnabled = c.MultiCurrencyEnabled,
        DateFormat = c.DateFormat,
        TimeFormat = c.TimeFormat,
        NumberFormat = c.NumberFormat,
        FirstDayOfWeek = c.FirstDayOfWeek,
        DefaultWarehouseId = c.DefaultWarehouseId,
        Theme = c.Theme,
        PrimaryColor = c.PrimaryColor,
        SecondaryColor = c.SecondaryColor,
        Remarks = c.Remarks,
        ConcurrencyVersion = c.ConcurrencyVersion
    };
}
