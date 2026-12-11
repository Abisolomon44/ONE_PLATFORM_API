using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.Repositories;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

[Authorize, Route("api/product-variant-attributes")]
public sealed class ProductVariantAttributesController(ISqlHelper sql, TenantAccessor accessor, ICurrentUser user) : BaseController
{
    [HttpGet, Permission(Permissions.ProductVariantsView)]
    public async Task<IActionResult> Get([FromQuery] long variantId)
    {
        using var c = accessor.OpenTenantConnection();
        var rows = await sql.QueryAsync<dynamic>(c, "SELECT Id, VariantId, AttributeName, AttributeValue FROM dbo.ProductVariantAttributes WHERE VariantId=@variantId AND EXISTS (SELECT 1 FROM dbo.ProductVariants WHERE Id=VariantId AND CompanyId=@companyId)", new { variantId, companyId = user.CompanyId });
        return Ok(ApiResponse<IEnumerable<dynamic>>.Ok(rows));
    }

    [HttpPost, Permission(Permissions.ProductVariantsEdit)]
    public async Task<IActionResult> Post([FromBody] VariantAttributeRequest request)
    {
        if (request.VariantId <= 0 || string.IsNullOrWhiteSpace(request.AttributeName) || string.IsNullOrWhiteSpace(request.AttributeValue))
            return BadRequest(ApiResponse.Fail("Variant, attribute name, and value are required."));
        using var c = accessor.OpenTenantConnection();
        var owns = await sql.ExecuteScalarAsync<bool>(c, "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.ProductVariants WHERE Id=@variantId AND CompanyId=@companyId) THEN 1 ELSE 0 END", new { request.VariantId, companyId = user.CompanyId });
        if (!owns) return NotFound(ApiResponse.Fail("Variant not found."));
        var id = await sql.QuerySingleOrDefaultAsync<long>(c, "INSERT INTO dbo.ProductVariantAttributes(VariantId,AttributeName,AttributeValue) VALUES(@VariantId,@AttributeName,@AttributeValue); SELECT CAST(SCOPE_IDENTITY() AS bigint)", request);
        return Ok(ApiResponse<object>.Ok(new { id, request.VariantId, request.AttributeName, request.AttributeValue }, "Variant attribute created successfully"));
    }

    [HttpDelete("{id:long}"), Permission(Permissions.ProductVariantsEdit)]
    public async Task<IActionResult> Delete(long id)
    {
        using var c = accessor.OpenTenantConnection();
        await sql.ExecuteAsync(c, "DELETE a FROM dbo.ProductVariantAttributes a INNER JOIN dbo.ProductVariants v ON v.Id=a.VariantId WHERE a.Id=@id AND v.CompanyId=@companyId", new { id, companyId = user.CompanyId });
        return Ok(ApiResponse.Ok("Variant attribute deleted successfully"));
    }
}

public sealed record VariantAttributeRequest(long VariantId, string AttributeName, string AttributeValue);
