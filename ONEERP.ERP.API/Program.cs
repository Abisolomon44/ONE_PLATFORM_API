using System.Reflection;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Finbuckle.MultiTenant;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.Middleware;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Exceptions;
using Serilog;
using static ONEERP.ERP.API.Repositories.PriceListRepository;

var builder = WebApplication.CreateBuilder(args);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/erp-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
    .CreateLogger();

builder.Host.UseSerilog();

builder.Services.AddControllers(options => options.Filters.Add<PermissionAuthorizationFilter>())
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DictionaryKeyPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "ONE ERP Tenant API",
        Version = "v1",
        Description = "Tenant-scoped ERP API. Authenticated requests use the tenant in the validated access token."
    });
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Description = "Enter 'Bearer' followed by a space and the JWT token."
    });
    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient("seaweedfs", client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<IFileStorageProvider, SeaweedFileStorageProvider>();
builder.Services.AddScoped<FileManagementService>();
builder.Services.AddScoped<BarcodeManagementService>();

// Data infrastructure
builder.Services.AddSingleton<IPlatformDbConnectionFactory, PlatformDbConnectionFactory>();
builder.Services.AddScoped<ISqlHelper, SqlHelper>();
builder.Services.AddScoped<ITenantConnectionResolver, TenantConnectionResolver>();
builder.Services.AddScoped<TenantAccessor>();
builder.Services.AddScoped<IReferenceIntegrityGuard, ReferenceIntegrityGuard>();
// Username-only login resolves its tenant in AuthService. Once authenticated,
// Finbuckle uses only the signed tenant claim and the live platform tenant store.
builder.Services.AddMultiTenant<OneErpTenantInfo>()
    .WithDelegateStrategy(context => Task.FromResult(
        (context as HttpContext)?.User.Identity?.IsAuthenticated == true
            ? (context as HttpContext)?.User.FindFirst(ClaimTypes.TenantCode)?.Value
            : null))
    .WithStore<PlatformTenantStore>(ServiceLifetime.Scoped);

// Repositories
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IRoleRepository, RoleRepository>();
builder.Services.AddScoped<ICompanyRepository, CompanyRepository>();
builder.Services.AddScoped<IApplicationSettingRepository, ApplicationSettingRepository>();
builder.Services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
    builder.Services.AddScoped<IBusinessTypeRepository, BusinessTypeRepository>();
    builder.Services.AddScoped<IBusinessPartnerRoleRepository, BusinessPartnerRoleRepository>();
    builder.Services.AddScoped<IBusinessPartnerRepository, BusinessPartnerRepository>();
    builder.Services.AddScoped<IPartnerGroupRepository, PartnerGroupRepository>();
    builder.Services.AddScoped<IIndustryTypeRepository, IndustryTypeRepository>();
builder.Services.AddScoped<ICompanyGroupRepository, CompanyGroupRepository>();
builder.Services.AddScoped<IBusinessCategoryRepository, BusinessCategoryRepository>();
builder.Services.AddScoped<ICountryRepository, CountryRepository>();
builder.Services.AddScoped<IStateRepository, StateRepository>();
builder.Services.AddScoped<ICityRepository, CityRepository>();
builder.Services.AddScoped<ILanguageRepository, LanguageRepository>();
builder.Services.AddScoped<ITimeZoneRepository, TimeZoneRepository>();
builder.Services.AddScoped<IGstRegistrationTypeRepository, GstRegistrationTypeRepository>();
builder.Services.AddScoped<ITenantConfigurationRepository, TenantConfigurationRepository>();
builder.Services.AddScoped<IPurchaseRepository, PurchaseRepository>();
builder.Services.AddScoped<IPurchaseService, PurchaseService>();
builder.Services.AddScoped<IPurchaseReportRepository, PurchaseReportRepository>();
builder.Services.AddScoped<IPurchaseReportService, PurchaseReportService>();
builder.Services.AddScoped<ISalesRepository, SalesRepository>();
builder.Services.AddScoped<ISalesReturnRepository, SalesReturnRepository>();
builder.Services.AddScoped<ISalesReturnService, SalesReturnService>();
builder.Services.AddScoped<IIdempotencyService, IdempotencyService>();
builder.Services.AddScoped<IPOSOperationsRepository, POSOperationsRepository>();
builder.Services.AddScoped<IPOSOperationsService, POSOperationsService>();
builder.Services.AddScoped<IInventoryRepository, InventoryRepository>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IPurchaseSettingsService, PurchaseSettingsService>();
builder.Services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();
builder.Services.AddScoped<IGoodsReceiptService, GoodsReceiptService>();
builder.Services.AddScoped<ISalesService, SalesService>();
builder.Services.AddScoped<ISalesReportRepository, SalesReportRepository>();
builder.Services.AddScoped<ISalesReportService, SalesReportService>();
builder.Services.AddScoped<IStatusRepository, StatusRepository>();
builder.Services.AddScoped<IStockRepository, StockRepository>();
builder.Services.AddScoped<IStockService, StockService>();
builder.Services.AddScoped<IPurchaseReturnRepository, PurchaseReturnRepository>();
builder.Services.AddScoped<IPurchaseReturnService, PurchaseReturnService>();
builder.Services.AddScoped<IPaymentTypeRepository, PaymentTypeRepository>();
builder.Services.AddScoped<IPaymentTypeService, PaymentTypeService>();
builder.Services.AddScoped<IPaymentMethodRepository, PaymentMethodRepository>();
builder.Services.AddScoped<IPaymentMethodService, PaymentMethodService>();
builder.Services.AddScoped<IPaymentMethodDetailRepository, PaymentMethodDetailRepository>();
builder.Services.AddScoped<IPaymentMethodDetailService, PaymentMethodDetailService>();
builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddHostedService<RecurringExpenseWorker>();
builder.Services.AddScoped<IAddressTypeRepository, AddressTypeRepository>();
builder.Services.AddScoped<IContactTypeRepository, ContactTypeRepository>();
builder.Services.AddScoped<IDocumentTypeRepository, DocumentTypeRepository>();
builder.Services.AddScoped<IOrganizationTypeRepository, OrganizationTypeRepository>();
builder.Services.AddScoped<IAdministrationRepository, AdministrationRepository>();
builder.Services.AddScoped<IAdministrationService, AdministrationService>();
builder.Services.AddScoped<IBranchTypeRepository, BranchTypeRepository>();
builder.Services.AddScoped<IWarehouseTypeRepository, WarehouseTypeRepository>();
builder.Services.AddScoped<IEmploymentTypeRepository, EmploymentTypeRepository>();
builder.Services.AddScoped<IStoreTypeRepository, StoreTypeRepository>();
builder.Services.AddScoped<IOperatorTypeRepository, OperatorTypeRepository>();
builder.Services.AddScoped<ISourceRepository, SourceRepository>();
// Organization Repositories
builder.Services.AddScoped<IBranchRepository, BranchRepository>();
builder.Services.AddScoped<IDepartmentRepository, DepartmentRepository>();
builder.Services.AddScoped<IDesignationRepository, DesignationRepository>();
builder.Services.AddScoped<IEmployeeRepository, EmployeeRepository>();
builder.Services.AddScoped<IWarehouseRepository, WarehouseRepository>();
builder.Services.AddScoped<IStoreRepository, StoreRepository>();
builder.Services.AddScoped<ICounterRepository, CounterRepository>();
builder.Services.AddScoped<IPOSSessionRepository, POSSessionRepository>();
builder.Services.AddScoped<IFinancialYearRepository, FinancialYearRepository>();
builder.Services.AddScoped<IEntityRepository, EntityRepository>();

// POS Repositories
builder.Services.AddScoped<IOperatorRepository, OperatorRepository>();
builder.Services.AddScoped<ICounterAssignmentRepository, CounterAssignmentRepository>();



// Services
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IRoleService, RoleService>();
builder.Services.AddScoped<ICompanyService, CompanyService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<INumberSeriesService, NumberSeriesService>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<IDataScopeResolver, DataScopeResolver>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IAuditLogQueryRepository, AuditLogQueryRepository>();
builder.Services.AddScoped<IAuditLogQueryService, AuditLogQueryService>();

// Notification module: one scoped instance serves both the read service and
// the publisher that business services call after their commit.
builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<INotificationService>(sp => sp.GetRequiredService<NotificationService>());
builder.Services.AddScoped<INotificationPublisher>(sp => sp.GetRequiredService<NotificationService>());
    builder.Services.AddScoped<IBusinessTypeService, BusinessTypeService>();
    builder.Services.AddScoped<IBusinessPartnerRoleService, BusinessPartnerRoleService>();
    builder.Services.AddScoped<IBusinessPartnerService, BusinessPartnerService>();
    builder.Services.AddScoped<IPartnerGroupService, PartnerGroupService>();
    builder.Services.AddScoped<IIndustryTypeService, IndustryTypeService>();
builder.Services.AddScoped<IStoreTypeService, StoreTypeService>();
builder.Services.AddScoped<IOperatorTypeService, OperatorTypeService>();
builder.Services.AddScoped<ISourceService, SourceService>();
builder.Services.AddScoped<ICompanyGroupService, CompanyGroupService>();
builder.Services.AddScoped<IBusinessCategoryService, BusinessCategoryService>();
builder.Services.AddScoped<ICountryService, CountryService>();
builder.Services.AddScoped<IStateService, StateService>();
builder.Services.AddScoped<ICityService, CityService>();
builder.Services.AddScoped<ILanguageService, LanguageService>();
builder.Services.AddScoped<ITimeZoneService, TimeZoneService>();
builder.Services.AddScoped<ITenantConfigurationService, TenantConfigurationService>();
builder.Services.AddScoped<IGstRegistrationTypeService, GstRegistrationTypeService>();
builder.Services.AddScoped<IAddressTypeService, AddressTypeService>();
builder.Services.AddScoped<IContactTypeService, ContactTypeService>();
builder.Services.AddScoped<IDocumentTypeService, DocumentTypeService>();
builder.Services.AddScoped<IOrganizationTypeService, OrganizationTypeService>();
builder.Services.AddScoped<IBranchService, BranchService>();
builder.Services.AddScoped<IDepartmentService, DepartmentService>();
builder.Services.AddScoped<IDesignationService, DesignationService>();
builder.Services.AddScoped<IEmployeeService, EmployeeService>();
builder.Services.AddScoped<IWarehouseService, WarehouseService>();
builder.Services.AddScoped<IStoreService, StoreService>();
builder.Services.AddScoped<ICounterService, CounterService>();
builder.Services.AddScoped<IPOSSessionService, POSSessionService>();
builder.Services.AddScoped<IFinancialYearService, FinancialYearService>();
builder.Services.AddScoped<IEntityService, EntityService>();

// POS Services
builder.Services.AddScoped<IOperatorService, OperatorService>();
builder.Services.AddScoped<ICounterAssignmentService, CounterAssignmentService>();

// Document module - master CRUD repos + service
builder.Services.AddScoped<IInvoiceTypeRepository, InvoiceTypeRepository>();
builder.Services.AddScoped<ITemplateCategoryRepository, TemplateCategoryRepository>();
builder.Services.AddScoped<ITemplateComponentRepository, TemplateComponentRepository>();
builder.Services.AddScoped<ITemplateVariableRepository, TemplateVariableRepository>();
builder.Services.AddScoped<IInvoiceFontRepository, InvoiceFontRepository>();
builder.Services.AddScoped<IDocumentPaperSizeRepository, DocumentPaperSizeRepository>();
builder.Services.AddScoped<IDocumentPrinterTypeRepository, DocumentPrinterTypeRepository>();
builder.Services.AddScoped<IDocumentPrinterModelRepository, DocumentPrinterModelRepository>();
builder.Services.AddScoped<IPrintOrientationRepository, PrintOrientationRepository>();
builder.Services.AddScoped<IPrintUnitRepository, PrintUnitRepository>();
builder.Services.AddScoped<IDocumentMasterGuardRepository, DocumentMasterGuardRepository>();
builder.Services.AddScoped<IDocumentMasterService, DocumentMasterService>();
builder.Services.AddScoped<IDocumentQueryRepository, DocumentQueryRepository>();
builder.Services.AddScoped<IInvoiceTemplateRepository, InvoiceTemplateRepository>();
builder.Services.AddScoped<IInvoiceTemplateLookupRepository, InvoiceTemplateLookupRepository>();
builder.Services.AddScoped<IInvoiceTemplateVersionRepository, InvoiceTemplateVersionRepository>();
builder.Services.AddScoped<IInvoiceTemplateAssignmentRepository, InvoiceTemplateAssignmentRepository>();
builder.Services.AddScoped<IInvoiceTemplatePrinterRepository, InvoiceTemplatePrinterRepository>();
builder.Services.AddScoped<IDocumentDesignService, DocumentDesignService>();
builder.Services.AddScoped<IDocumentSettingService, DocumentSettingService>();

// Sale Entry Context
builder.Services.AddScoped<ISaleEntryContextService, SaleEntryContextService>();

// Product / Billing Masters
builder.Services.AddScoped<IProductCategoryRepository, ProductCategoryRepository>();
builder.Services.AddScoped<IProductSubCategoryRepository, ProductSubCategoryRepository>();
builder.Services.AddScoped<IProductBrandRepository, ProductBrandRepository>();
builder.Services.AddScoped<IProductUnitRepository, ProductUnitRepository>();
builder.Services.AddScoped<IProductRepository, ProductRepository>();
builder.Services.AddScoped<IProductCategoryService, ProductCategoryService>();
builder.Services.AddScoped<IProductSubCategoryService, ProductSubCategoryService>();
builder.Services.AddScoped<IProductBrandService, ProductBrandService>();
builder.Services.AddScoped<IProductUnitService, ProductUnitService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<IBatchAProductFoundationService, BatchAProductFoundationService>();

builder.Services.AddScoped<ITaxTypeSystemRepository, TaxTypeSystemRepository>();
builder.Services.AddScoped<ITaxTypeSystemService, TaxTypeSystemService>();
builder.Services.AddScoped<ITaxRepository, TaxRepository>();
builder.Services.AddScoped<ITaxService, TaxService>();

// Billing Masters Repositories + Services
builder.Services.AddScoped<IPriceTypeRepository, PriceTypeRepository>();
builder.Services.AddScoped<IPriceTypeService, PriceTypeService>();
builder.Services.AddScoped<IUnitConversionRepository, UnitConversionRepository>();
builder.Services.AddScoped<IUnitConversionService, UnitConversionService>();
builder.Services.AddScoped<IBarcodeRepository, BarcodeRepository>();
builder.Services.AddScoped<IBarcodeService, BarcodeService>();
builder.Services.AddScoped<IHsnSacRepository, HsnSacRepository>();
builder.Services.AddScoped<IHsnSacService, HsnSacService>();
builder.Services.AddScoped<IServiceCategoryRepository, ServiceCategoryRepository>();
builder.Services.AddScoped<IServiceCategoryService, ServiceCategoryService>();
builder.Services.AddScoped<IServiceRepository, ServiceRepository>();
builder.Services.AddScoped<IServiceService, ServiceService>();
builder.Services.AddScoped<IPriceListRepository, PriceListRepository>();
builder.Services.AddScoped<IPriceListService, PriceListService>();
builder.Services.AddScoped<IPriceListPriceTypeRepository, PriceListPriceTypeRepository>();
builder.Services.AddScoped<IPriceListPriceTypeService, PriceListPriceTypeService>();
builder.Services.AddScoped<IPriceListDetailRepository, PriceListDetailRepository>();
builder.Services.AddScoped<IPriceListDetailService, PriceListDetailService>();
builder.Services.AddScoped<IDiscountRuleRepository, DiscountRuleRepository>();
builder.Services.AddScoped<IDiscountRuleService, DiscountRuleService>();
builder.Services.AddScoped<IOfferRepository, OfferRepository>();
builder.Services.AddScoped<IOfferService, OfferService>();
builder.Services.AddScoped<IOfferDetailRepository, OfferDetailRepository>();
builder.Services.AddScoped<IOfferDetailService, OfferDetailService>();
builder.Services.AddScoped<ICouponRepository, CouponRepository>();
builder.Services.AddScoped<ICouponService, CouponService>();

// Master Import (generic import engine + common import log)
builder.Services.AddScoped<IImportLogRepository, ImportLogRepository>();
builder.Services.AddScoped<IImportLogService, ImportLogService>();
builder.Services.AddScoped<IMasterImportService, MasterImportService>();
builder.Services.AddScoped<IMasterReferenceCatalog, MasterReferenceCatalog>();
builder.Services.AddScoped<IMasterExportService, MasterExportService>();

builder.Services.AddScoped<IBranchTypeService, BranchTypeService>();
builder.Services.AddScoped<IWarehouseTypeService, WarehouseTypeService>();
builder.Services.AddScoped<IEmploymentTypeService, EmploymentTypeService>();

// Permission System Repositories (Legacy)
builder.Services.AddScoped<IPermissionModuleRepository, PermissionModuleRepository>();
builder.Services.AddScoped<IPermissionActionRepository, PermissionActionRepository>();
builder.Services.AddScoped<IModulePermissionRepository, ModulePermissionRepository>();
builder.Services.AddScoped<IFieldPermissionRepository, FieldPermissionRepository>();

// Permission System Services (Legacy)
builder.Services.AddScoped<IPermissionModuleService, PermissionModuleService>();
builder.Services.AddScoped<IPermissionActionService, PermissionActionService>();
builder.Services.AddScoped<IModulePermissionService, ModulePermissionService>();
builder.Services.AddScoped<IFieldPermissionService, FieldPermissionService>();

// Enterprise Permission Engine Repositories
builder.Services.AddScoped<IWorkspaceRepository, WorkspaceRepository>();
builder.Services.AddScoped<IDomainRepository, DomainRepository>();
builder.Services.AddScoped<IModuleRepository, ModuleRepository>();
builder.Services.AddScoped<ISubModuleRepository, SubModuleRepository>();
builder.Services.AddScoped<IScreenRepository, ScreenRepository>();
builder.Services.AddScoped<IFieldRepository, FieldRepository>();
builder.Services.AddScoped<IActionRepository, ActionRepository>();
builder.Services.AddScoped<IRolePermissionEntryRepository, RolePermissionEntryRepository>();
builder.Services.AddScoped<IUserPermissionOverrideRepository, UserPermissionOverrideRepository>();
builder.Services.AddScoped<IRoleFieldPermissionEntryRepository, RoleFieldPermissionEntryRepository>();
builder.Services.AddScoped<IUserFieldPermissionEntryRepository, UserFieldPermissionEntryRepository>();
builder.Services.AddScoped<IDataScopeRepository, DataScopeRepository>();
builder.Services.AddScoped<IUserDataScopeOverrideRepository, UserDataScopeOverrideRepository>();
builder.Services.AddScoped<IWorkflowPermissionEntryRepository, WorkflowPermissionEntryRepository>();

// Enterprise Permission Engine Services
builder.Services.AddScoped<IWorkspaceService, WorkspaceService>();
builder.Services.AddScoped<IDomainService, DomainService>();
builder.Services.AddScoped<IModuleService, ModuleService>();
builder.Services.AddScoped<ISubModuleService, SubModuleService>();
builder.Services.AddScoped<IScreenService, ScreenService>();
builder.Services.AddScoped<IFieldService, FieldService>();
builder.Services.AddScoped<IActionService, ActionService>();
builder.Services.AddScoped<IRolePermissionEntryService, RolePermissionEntryService>();
builder.Services.AddScoped<IUserPermissionOverrideService, UserPermissionOverrideService>();
builder.Services.AddScoped<IRoleFieldPermissionEntryService, RoleFieldPermissionEntryService>();
builder.Services.AddScoped<IUserFieldPermissionEntryService, UserFieldPermissionEntryService>();
builder.Services.AddScoped<IDataScopeService, DataScopeService>();
builder.Services.AddScoped<IUserDataScopeOverrideService, UserDataScopeOverrideService>();
builder.Services.AddScoped<IWorkflowPermissionEntryService, WorkflowPermissionEntryService>();

// Permission Cache & Navigation
builder.Services.AddSingleton<IPermissionCache, InMemoryPermissionCache>();
builder.Services.AddScoped<INavigationService, NavigationService>();

builder.Services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());

var jwt = builder.Configuration.GetSection("Jwt");
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwt["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });

builder.Services.AddAuthorization();

// Resolves and injects the user's permission-code claims per request
// (the API stores authoritative codes in dbo.RolePermissionsLegacy).
builder.Services.AddScoped<IClaimsTransformation, PermissionClaimsTransformation>();

builder.Services.AddCors(options =>
{
    var origins = builder.Configuration["Cors:Origins"]?.Split(';', StringSplitOptions.RemoveEmptyEntries)
        ?? new[] { "http://localhost:4200", "http://localhost:55762" };
    options.AddPolicy("AngularUI", policy => policy
        .WithOrigins(origins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

  var app = builder.Build();

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseSerilogRequestLogging();
app.UseCors("AngularUI");

app.UseSwagger();
app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "ONE ERP Tenant API v1"));

app.UseAuthentication();
// This strategy reads HttpContext.User, so resolution follows JWT validation.
app.UseMultiTenant();
app.UseMiddleware<TenantContextMiddleware>();
app.UseAuthorization();

app.MapControllers();

try
{
    Log.Information("ONE ERP Tenant API starting");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "ONE ERP Tenant API terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}
