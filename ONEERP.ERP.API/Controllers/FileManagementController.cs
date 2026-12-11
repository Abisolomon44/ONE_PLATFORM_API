using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.Services;

namespace ONEERP.ERP.API.Controllers;

[ApiController, Authorize, Route("api/v1/file-management")]
public sealed class FileManagementController(FileManagementService service, IFileStorageProvider storage) : ControllerBase
{
 [HttpGet("providers")] public Task<IEnumerable<dynamic>> Providers() => service.ProvidersAsync();
 [HttpGet("categories")] public Task<IEnumerable<dynamic>> Categories() => service.CategoriesAsync();
 [HttpGet("configuration")] public Task<dynamic?> Configuration() => service.ConfigAsync();
 [HttpPost("providers")]
 public async Task<IActionResult> SaveProvider([FromBody] ProviderRequest request) { if(!Uri.TryCreate(request.EndpointUrl,UriKind.Absolute,out _)) return BadRequest("A valid provider endpoint is required."); return Ok(new { configurationId=await service.SaveProviderAsync(request.ProviderCode,request.EndpointUrl,request.BucketName,request.SecretReference,request.IsDefault) }); }
 [HttpPost("providers/test")]
 public async Task<IActionResult> TestProvider([FromBody] TestRequest request) { try { await storage.TestConnectionAsync(request.EndpointUrl,HttpContext.RequestAborted); return Ok(new { healthy=true }); } catch(Exception ex) { return StatusCode(502,new { healthy=false,message=ex.Message }); } }
 [HttpGet("files")] public Task<IEnumerable<dynamic>> Files() => service.FilesAsync();
 [HttpDelete("files/{id:long}")] public async Task<IActionResult> Delete(long id){await service.MarkDeletedAsync(id,true);return NoContent();}
 [HttpPost("files/{id:long}/restore")] public async Task<IActionResult> Restore(long id){await service.MarkDeletedAsync(id,false);return NoContent();}
 [HttpGet("files/{id:long}/download")] public async Task<IActionResult> Download(long id){var f=await service.FileAsync(id);if(f is null)return NotFound();var c=await service.ConfigAsync();if(c is null)return Conflict("No active storage provider configured.");try{return File(await storage.DownloadAsync((string)c.EndpointUrl,(string)f.ObjectKey,HttpContext.RequestAborted),(string)(f.ContentType??"application/octet-stream"),(string)f.OriginalFileName);}catch(Exception ex){return StatusCode(502,new{message="Storage download failed",detail=ex.Message});}}
 [HttpPost("files")]
 public async Task<IActionResult> Upload(IFormFile file,[FromForm] int? categoryId) { if(file is null || file.Length==0) return BadRequest("A non-empty file is required."); var config=await service.ConfigAsync(); if(config is null) return Conflict("No active storage provider configured."); var key=$"{DateTime.UtcNow:yyyy/MM/dd}/{Guid.NewGuid():N}-{Path.GetFileName(file.FileName)}"; try { await using var stream=file.OpenReadStream(); await storage.UploadAsync((string)config.EndpointUrl,key,stream,file.ContentType??"application/octet-stream",HttpContext.RequestAborted); var id=await service.AddFileAsync(file.FileName,key,file.ContentType??"application/octet-stream",file.Length,categoryId); return Ok(new { fileMetadataId=id,objectKey=key }); } catch(Exception ex) { return StatusCode(502,new { message="Storage upload failed",detail=ex.Message }); } }
 [HttpPost("backup"),HttpPost("migration")] public IActionResult Unsupported() => StatusCode(409,new { supported=false,message="Not Supported: no backup/migration worker is configured." });
 public sealed record ProviderRequest(string ProviderCode,string EndpointUrl,string BucketName,string? SecretReference,bool IsDefault);
 public sealed record TestRequest(string EndpointUrl);
}
