using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.Repositories;

namespace ONEERP.ERP.API.Services;

public interface IFileStorageProvider
{
    Task TestConnectionAsync(string endpoint, CancellationToken ct);
    Task UploadAsync(string endpoint, string objectKey, Stream content, string contentType, CancellationToken ct);
    Task<Stream> DownloadAsync(string endpoint, string objectKey, CancellationToken ct);
    Task DeleteAsync(string endpoint, string objectKey, CancellationToken ct);
}

public sealed class SeaweedFileStorageProvider(IHttpClientFactory clients) : IFileStorageProvider
{
    private HttpClient Client => clients.CreateClient("seaweedfs");
    private static string Url(string endpoint, string key) => endpoint.TrimEnd('/') + "/" + string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
    public async Task TestConnectionAsync(string endpoint, CancellationToken ct) { using var r = await Client.GetAsync(endpoint, ct); r.EnsureSuccessStatusCode(); }
    public async Task UploadAsync(string endpoint, string objectKey, Stream content, string contentType, CancellationToken ct)
    { using var request = new HttpRequestMessage(HttpMethod.Put, Url(endpoint, objectKey)); request.Content = new StreamContent(content); request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType); (await Client.SendAsync(request, ct)).EnsureSuccessStatusCode(); }
    public async Task<Stream> DownloadAsync(string endpoint, string objectKey, CancellationToken ct) => await Client.GetStreamAsync(Url(endpoint, objectKey), ct);
    public async Task DeleteAsync(string endpoint, string objectKey, CancellationToken ct) { (await Client.DeleteAsync(Url(endpoint, objectKey), ct)).EnsureSuccessStatusCode(); }
}

public sealed class FileManagementService(ISqlHelper sql, TenantAccessor accessor, ICurrentUser user)
{
    public async Task<IEnumerable<dynamic>> ProvidersAsync() { using var c=accessor.OpenTenantConnection(); return await sql.QueryAsync<dynamic>(c,"SELECT p.ProviderId,p.ProviderCode,p.ProviderName,p.IsActive,c.ConfigurationId,c.EndpointUrl,c.BucketName,c.IsDefault,c.IsActive ConfigurationActive FROM dbo.StorageProviderMaster p LEFT JOIN dbo.StorageProviderConfigurations c ON c.ProviderId=p.ProviderId AND c.CompanyId=@companyId ORDER BY p.ProviderName",new{companyId=user.CompanyId}); }
    public async Task<IEnumerable<dynamic>> CategoriesAsync() { using var c=accessor.OpenTenantConnection(); return await sql.QueryAsync<dynamic>(c,"SELECT * FROM dbo.FileCategoryMaster WHERE CompanyId IN (0,@companyId) AND IsActive=1 ORDER BY CategoryName",new{companyId=user.CompanyId}); }
    public async Task<dynamic?> ConfigAsync() { using var c=accessor.OpenTenantConnection(); return await sql.QueryFirstOrDefaultAsync<dynamic>(c,"SELECT TOP 1 c.*,p.ProviderCode FROM dbo.StorageProviderConfigurations c JOIN dbo.StorageProviderMaster p ON p.ProviderId=c.ProviderId WHERE c.CompanyId=@companyId AND c.IsActive=1 ORDER BY c.IsDefault DESC,c.ConfigurationId DESC",new{companyId=user.CompanyId}); }
    public async Task<int> SaveProviderAsync(string providerCode,string endpoint,string bucket,string? secretReference,bool isDefault)
    { using var c=accessor.OpenTenantConnection(); var id=await sql.ExecuteScalarAsync<int>(c,"SELECT ProviderId FROM dbo.StorageProviderMaster WHERE ProviderCode=@providerCode",new{providerCode}); if(id==0) throw new InvalidOperationException("Provider is not installed"); if(isDefault) await sql.ExecuteAsync(c,"UPDATE dbo.StorageProviderConfigurations SET IsDefault=0 WHERE CompanyId=@companyId",new{companyId=user.CompanyId}); return await sql.ExecuteScalarAsync<int>(c,"INSERT dbo.StorageProviderConfigurations(CompanyId,ProviderId,EndpointUrl,BucketName,SecretReference,IsDefault) OUTPUT INSERTED.ConfigurationId VALUES(@companyId,@id,@endpoint,@bucket,@secretReference,@isDefault)",new{companyId=user.CompanyId,id,endpoint,bucket,secretReference,isDefault}); }
    public async Task<IEnumerable<dynamic>> FilesAsync() { using var c=accessor.OpenTenantConnection(); return await sql.QueryAsync<dynamic>(c,"SELECT TOP 200 * FROM dbo.FileMetadata WHERE CompanyId=@companyId ORDER BY UploadedAt DESC",new{companyId=user.CompanyId}); }
    public async Task<dynamic?> FileAsync(long id) { using var c=accessor.OpenTenantConnection(); return await sql.QueryFirstOrDefaultAsync<dynamic>(c,"SELECT * FROM dbo.FileMetadata WHERE CompanyId=@companyId AND FileMetadataId=@id",new{companyId=user.CompanyId,id}); }
    public async Task MarkDeletedAsync(long id,bool deleted) { using var c=accessor.OpenTenantConnection(); await sql.ExecuteAsync(c,"UPDATE dbo.FileMetadata SET IsDeleted=@deleted,DeletedAt=CASE WHEN @deleted=1 THEN SYSUTCDATETIME() ELSE NULL END WHERE CompanyId=@companyId AND FileMetadataId=@id",new{companyId=user.CompanyId,id,deleted}); }
    public async Task<long> AddFileAsync(string name,string key,string contentType,long size,int? categoryId)
    { using var c=accessor.OpenTenantConnection(); return await sql.ExecuteScalarAsync<long>(c,"INSERT dbo.FileMetadata(CompanyId,OriginalFileName,ObjectKey,ContentType,FileSize,StorageProvider,BucketName,CategoryId,UploadedBy) OUTPUT INSERTED.FileMetadataId VALUES(@companyId,@name,@key,@contentType,@size,'SEAWEEDFS',(SELECT TOP 1 BucketName FROM dbo.StorageProviderConfigurations WHERE CompanyId=@companyId AND IsActive=1),@categoryId,@userId)",new{companyId=user.CompanyId,name,key,contentType,size,categoryId,userId=user.UserId}); }
}
