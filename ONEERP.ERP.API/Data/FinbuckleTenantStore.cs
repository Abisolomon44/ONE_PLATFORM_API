using Finbuckle.MultiTenant.Abstractions;
using ONEERP.Shared.Exceptions;

namespace ONEERP.ERP.API.Data;

public sealed class OneErpTenantInfo : ITenantInfo
{
    public string? Id { get; set; }
    public string? Identifier { get; set; }
    public string? Name { get; set; }
    public int TenantId { get; set; }
    public string ConnectionString { get; set; } = string.Empty;
}

// The platform database remains the source of truth. Do not cache tenant status
// here: deleting or disabling a tenant must invalidate its next request.
public sealed class PlatformTenantStore : IMultiTenantStore<OneErpTenantInfo>
{
    private readonly ITenantConnectionResolver _resolver;

    public PlatformTenantStore(ITenantConnectionResolver resolver) => _resolver = resolver;

    public async Task<OneErpTenantInfo?> TryGetByIdentifierAsync(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return null;
        try
        {
            var tenant = await _resolver.ResolveTenantAsync(identifier.Trim());
            return new OneErpTenantInfo
            {
                Id = tenant.TenantCode,
                Identifier = tenant.TenantCode,
                Name = tenant.TenantName,
                TenantId = tenant.TenantId,
                ConnectionString = tenant.ConnectionString
            };
        }
        catch (DomainException)
        {
            return null;
        }
    }

    public Task<OneErpTenantInfo?> TryGetAsync(string id) => TryGetByIdentifierAsync(id);
    public Task<bool> TryAddAsync(OneErpTenantInfo tenantInfo) => Task.FromResult(false);
    public Task<bool> TryUpdateAsync(OneErpTenantInfo tenantInfo) => Task.FromResult(false);
    public Task<bool> TryRemoveAsync(string id) => Task.FromResult(false);
    public Task<IEnumerable<OneErpTenantInfo>> GetAllAsync() =>
        throw new NotSupportedException("Tenant enumeration is managed by the platform API.");
    public Task<IEnumerable<OneErpTenantInfo>> GetAllAsync(int take, int skip) =>
        throw new NotSupportedException("Tenant enumeration is managed by the platform API.");
}
