using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

[Authorize]
public abstract class BatchAControllerBase(IBatchAProductFoundationService service, ICurrentUser currentUser) : BaseController
{
    protected readonly IBatchAProductFoundationService Service = service; protected new readonly ICurrentUser User = currentUser;
    protected long Company => User.CompanyId;
}

[Route("api/product-variants")]
public sealed class ProductVariantsController(IBatchAProductFoundationService s, ICurrentUser u) : BatchAControllerBase(s,u)
{
    [HttpGet, Permission(Permissions.ProductVariantsView)] public async Task<IActionResult> Get() => Ok(ApiResponse<IEnumerable<ProductVariant>>.Ok(await Service.Variants(Company)));
    [HttpGet("{id:long}"), Permission(Permissions.ProductVariantsView)] public async Task<IActionResult> Get(long id) => Ok(ApiResponse<ProductVariant>.Ok(await Service.Variant(Company,id)));
    [HttpPost, Permission(Permissions.ProductVariantsCreate)] public async Task<IActionResult> Post(CreateProductVariantRequest r) => Ok(ApiResponse<ProductVariant>.Ok(await Service.CreateVariant(Company,r,User.UserId)));
    [HttpPut("{id:long}"), Permission(Permissions.ProductVariantsEdit)] public async Task<IActionResult> Put(long id,UpdateProductVariantRequest r) => Ok(ApiResponse<ProductVariant>.Ok(await Service.UpdateVariant(Company,id,r,User.UserId)));
    [HttpDelete("{id:long}"), Permission(Permissions.ProductVariantsDelete)] public async Task<IActionResult> Delete(long id){await Service.DeleteVariant(Company,id,User.UserId);return Ok(ApiResponse.Ok("Variant deleted successfully"));}
}

[Route("api/product-models")]
public sealed class ProductModelsController(IBatchAProductFoundationService s, ICurrentUser u) : BatchAControllerBase(s,u)
{
    [HttpGet, Permission(Permissions.ProductModelsView)] public async Task<IActionResult> Get()=>Ok(ApiResponse<IEnumerable<ProductModel>>.Ok(await Service.Models(Company)));
    [HttpPost, Permission(Permissions.ProductModelsCreate)] public async Task<IActionResult> Post(CreateProductModelRequest r)=>Ok(ApiResponse<ProductModel>.Ok(await Service.CreateModel(Company,r,User.UserId)));
    [HttpPut("{id:long}"), Permission(Permissions.ProductModelsEdit)] public async Task<IActionResult> Put(long id,UpdateProductModelRequest r)=>Ok(ApiResponse<ProductModel>.Ok(await Service.UpdateModel(Company,id,r,User.UserId)));
    [HttpDelete("{id:long}"), Permission(Permissions.ProductModelsDelete)] public async Task<IActionResult> Delete(long id){await Service.DeleteModel(Company,id,User.UserId);return Ok(ApiResponse.Ok("Model deleted successfully"));}
}

[Route("api/product-specifications")]
public sealed class ProductSpecificationsController(IBatchAProductFoundationService s, ICurrentUser u) : BatchAControllerBase(s,u)
{
    [HttpGet, Permission(Permissions.ProductSpecificationsView)] public async Task<IActionResult> Get()=>Ok(ApiResponse<IEnumerable<ProductSpecification>>.Ok(await Service.Specifications(Company)));
    [HttpPost, Permission(Permissions.ProductSpecificationsCreate)] public async Task<IActionResult> Post(CreateProductSpecificationRequest r)=>Ok(ApiResponse<ProductSpecification>.Ok(await Service.CreateSpecification(Company,r,User.UserId)));
    [HttpPut("{id:long}"), Permission(Permissions.ProductSpecificationsEdit)] public async Task<IActionResult> Put(long id,UpdateProductSpecificationRequest r)=>Ok(ApiResponse<ProductSpecification>.Ok(await Service.UpdateSpecification(Company,id,r,User.UserId)));
    [HttpDelete("{id:long}"), Permission(Permissions.ProductSpecificationsDelete)] public async Task<IActionResult> Delete(long id){await Service.DeleteSpecification(Company,id,User.UserId);return Ok(ApiResponse.Ok("Specification deleted successfully"));}
}

[Route("api/product-unit-mappings")]
public sealed class ProductUnitMappingsController(IBatchAProductFoundationService s, ICurrentUser u) : BatchAControllerBase(s,u)
{
    [HttpGet, Permission(Permissions.ProductUnitMappingsView)] public async Task<IActionResult> Get()=>Ok(ApiResponse<IEnumerable<ProductUnitMapping>>.Ok(await Service.UnitMappings(Company)));
    [HttpPost, Permission(Permissions.ProductUnitMappingsCreate)] public async Task<IActionResult> Post(CreateProductUnitMappingRequest r)=>Ok(ApiResponse<ProductUnitMapping>.Ok(await Service.CreateUnitMapping(Company,r,User.UserId)));
    [HttpPut("{id:long}"), Permission(Permissions.ProductUnitMappingsEdit)] public async Task<IActionResult> Put(long id,UpdateProductUnitMappingRequest r)=>Ok(ApiResponse<ProductUnitMapping>.Ok(await Service.UpdateUnitMapping(Company,id,r,User.UserId)));
    [HttpDelete("{id:long}"), Permission(Permissions.ProductUnitMappingsDelete)] public async Task<IActionResult> Delete(long id){await Service.DeleteUnitMapping(Company,id,User.UserId);return Ok(ApiResponse.Ok("Unit mapping deleted successfully"));}
}

[Route("api/product-serials")]
public sealed class ProductSerialsController(IBatchAProductFoundationService s, ICurrentUser u) : BatchAControllerBase(s,u)
{
    [HttpGet, Permission(Permissions.ProductSerialsView)] public async Task<IActionResult> Get()=>Ok(ApiResponse<IEnumerable<ProductSerialNumber>>.Ok(await Service.Serials(Company)));
    [HttpPost, Permission(Permissions.ProductSerialsCreate)] public async Task<IActionResult> Post(CreateProductSerialRequest r)=>Ok(ApiResponse<ProductSerialNumber>.Ok(await Service.CreateSerial(Company,r,User.UserId)));
    [HttpPut("{id:long}"), Permission(Permissions.ProductSerialsEdit)] public async Task<IActionResult> Put(long id,UpdateProductSerialRequest r)=>Ok(ApiResponse<ProductSerialNumber>.Ok(await Service.UpdateSerial(Company,id,r,User.UserId)));
    [HttpDelete("{id:long}"), Permission(Permissions.ProductSerialsDelete)] public async Task<IActionResult> Delete(long id){await Service.DeleteSerial(Company,id,User.UserId);return Ok(ApiResponse.Ok("Serial number deleted successfully"));}
}

[Route("api/product-batches")]
public sealed class ProductBatchesController(IBatchAProductFoundationService s, ICurrentUser u) : BatchAControllerBase(s,u)
{
    [HttpGet, Permission(Permissions.ProductBatchesView)] public async Task<IActionResult> Get()=>Ok(ApiResponse<IEnumerable<ProductBatch>>.Ok(await Service.Batches(Company)));
    [HttpPost, Permission(Permissions.ProductBatchesCreate)] public async Task<IActionResult> Post(CreateProductBatchRequest r)=>Ok(ApiResponse<ProductBatch>.Ok(await Service.CreateBatch(Company,r,User.UserId)));
    [HttpPut("{id:long}"), Permission(Permissions.ProductBatchesEdit)] public async Task<IActionResult> Put(long id,UpdateProductBatchRequest r)=>Ok(ApiResponse<ProductBatch>.Ok(await Service.UpdateBatch(Company,id,r,User.UserId)));
    [HttpDelete("{id:long}"), Permission(Permissions.ProductBatchesDelete)] public async Task<IActionResult> Delete(long id){await Service.DeleteBatch(Company,id,User.UserId);return Ok(ApiResponse.Ok("Batch deleted successfully"));}
}

[Route("api/product-warranties")]
public sealed class ProductWarrantiesController(IBatchAProductFoundationService s, ICurrentUser u) : BatchAControllerBase(s,u)
{
    [HttpGet, Permission(Permissions.ProductWarrantiesView)] public async Task<IActionResult> Get()=>Ok(ApiResponse<IEnumerable<ProductWarranty>>.Ok(await Service.Warranties(Company)));
    [HttpPost, Permission(Permissions.ProductWarrantiesCreate)] public async Task<IActionResult> Post(CreateProductWarrantyRequest r)=>Ok(ApiResponse<ProductWarranty>.Ok(await Service.CreateWarranty(Company,r,User.UserId)));
    [HttpPut("{id:long}"), Permission(Permissions.ProductWarrantiesEdit)] public async Task<IActionResult> Put(long id,UpdateProductWarrantyRequest r)=>Ok(ApiResponse<ProductWarranty>.Ok(await Service.UpdateWarranty(Company,id,r,User.UserId)));
    [HttpDelete("{id:long}"), Permission(Permissions.ProductWarrantiesDelete)] public async Task<IActionResult> Delete(long id){await Service.DeleteWarranty(Company,id,User.UserId);return Ok(ApiResponse.Ok("Warranty deleted successfully"));}
}
