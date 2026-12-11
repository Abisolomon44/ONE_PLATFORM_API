using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.Platform.API.DTOs;
using ONEERP.Platform.API.Repositories;
using ONEERP.Platform.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.Platform.API.Controllers;

[ApiController, Authorize, Route("api/platform/versions")]
public sealed class VersionDashboardController(IVersionControlService service, IVersionControlRepository repository) : ControllerBase
{
    [HttpGet("dashboard"), MigrationAuthorization(VersionControlPermissions.DashboardView)]
    public async Task<IActionResult> Dashboard(CancellationToken ct) => Ok(ApiResponse<VersionDashboardDto>.Ok(await service.GetDashboardAsync(ct)));

    [HttpGet("tenants"), MigrationAuthorization(VersionControlPermissions.DashboardView)]
    public async Task<IActionResult> Tenants([FromQuery] string environment="Production", CancellationToken ct=default)
        => Ok(ApiResponse<object>.Ok(await repository.GetVersionCandidatesAsync(environment, ct)));
}

[ApiController, Authorize, Route("api/platform/releases")]
public sealed class ReleasesController(IVersionControlRepository repository, IVersionControlService service, ICurrentUser user, IAuditService audit) : ControllerBase
{
    [HttpGet, MigrationAuthorization(VersionControlPermissions.ReleaseView)]
    public async Task<IActionResult> List([FromQuery] ReleaseListQuery query, CancellationToken ct) => Ok(ApiResponse<PaginatedResult<ONEERP.Platform.API.Models.PlatformRelease>>.Ok(await repository.GetReleasesAsync(query, ct)));

    [HttpGet("{id:long}"), MigrationAuthorization(VersionControlPermissions.ReleaseView)]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var release=await repository.GetReleaseAsync(id,ct); if(release is null)return NotFound(ApiResponse.Fail("Release was not found."));
        return Ok(ApiResponse<object>.Ok(new { Release=release, Migrations=await repository.GetReleaseMigrationsAsync(id,ct) }));
    }

    [HttpPost, MigrationAuthorization(VersionControlPermissions.ReleaseCreate)]
    public async Task<IActionResult> Create(CreateReleaseRequest request, CancellationToken ct)
    {
        var result=await service.CreateReleaseAsync(request,user.Username,ct); if(!result.Success)return BadRequest(ApiResponse.Fail(result.Message));
        await audit.WriteAsync("PlatformRelease",result.Value.ToString(),"CreateDraft",user.Username,newValues:System.Text.Json.JsonSerializer.Serialize(request));
        return Ok(ApiResponse<object>.Ok(new { ReleaseId=result.Value },result.Message));
    }

    [HttpPost("{id:long}/draft"), MigrationAuthorization(VersionControlPermissions.ReleaseEditDraft)]
    public async Task<IActionResult> EditDraft(long id, CreateReleaseRequest request, CancellationToken ct)
    {
        var result=await service.UpdateReleaseDraftAsync(id,request,user.Username,ct); if(!result.Success)return Conflict(ApiResponse.Fail(result.Message));
        await audit.WriteAsync("PlatformRelease",id.ToString(),"UpdateDraft",user.Username,newValues:System.Text.Json.JsonSerializer.Serialize(request));
        return Ok(ApiResponse.Ok(result.Message));
    }

    [HttpPost("{id:long}/validate"), MigrationAuthorization(VersionControlPermissions.ReleaseValidate)]
    public async Task<IActionResult> Validate(long id, CancellationToken ct)
    {
        var result=await service.ValidateReleaseAsync(id,ct); if(result is null)return NotFound(ApiResponse.Fail("Release was not found."));
        await audit.WriteAsync("PlatformRelease",id.ToString(),"Validate",user.Username,newValues:System.Text.Json.JsonSerializer.Serialize(result));
        return Ok(ApiResponse<ReleaseValidationDto>.Ok(result));
    }

    [HttpPost("{id:long}/publish"), MigrationAuthorization(VersionControlPermissions.ReleasePublish)]
    public async Task<IActionResult> Publish(long id,CancellationToken ct)
    {
        var release=await repository.GetReleaseAsync(id,ct); if(release is null)return NotFound(ApiResponse.Fail("Release was not found."));
        if(release.ValidationStatus!="VALID")return Conflict(ApiResponse.Fail("Validate the draft successfully before publishing."));
        if(!await repository.PublishReleaseAsync(id,user.Username,ct))return Conflict(ApiResponse.Fail("Release could not be published."));
        await audit.WriteAsync("PlatformRelease",id.ToString(),"Publish",user.Username); return Ok(ApiResponse.Ok("Release published; its metadata is now immutable."));
    }

    [HttpPost("{id:long}/deprecate"), MigrationAuthorization(VersionControlPermissions.ReleaseDeprecate)]
    public async Task<IActionResult> Deprecate(long id,CancellationToken ct)
    {
        if(!await repository.DeprecateReleaseAsync(id,user.Username,ct))return Conflict(ApiResponse.Fail("Only published releases can be deprecated."));
        await audit.WriteAsync("PlatformRelease",id.ToString(),"Deprecate",user.Username); return Ok(ApiResponse.Ok("Release deprecated."));
    }
}

[ApiController, Authorize, Route("api/platform/deployments")]
public sealed class DeploymentsController(IVersionControlRepository repository, IVersionControlService service, ICurrentUser user, IAuditService audit) : ControllerBase
{
    [HttpGet, MigrationAuthorization(VersionControlPermissions.DeploymentView)]
    public async Task<IActionResult> List([FromQuery] DeploymentListQuery query,CancellationToken ct)=>Ok(ApiResponse<PaginatedResult<ONEERP.Platform.API.Models.PlatformDeployment>>.Ok(await repository.GetDeploymentsAsync(query,ct)));

    [HttpPost("targets/preview"), MigrationAuthorization(VersionControlPermissions.DeploymentCreate)]
    public async Task<IActionResult> Preview(VersionTargetPreviewRequest request,CancellationToken ct)
    {
        if(request.TargetType is not("SingleTenant" or "SelectedTenants" or "AllEligibleTenants" or "PlanBasedTenants"))return BadRequest(ApiResponse.Fail("Unsupported tenant target strategy."));
        if(string.IsNullOrWhiteSpace(request.Environment)||request.Environment.Length>80)return BadRequest(ApiResponse.Fail("Environment is required and must be at most 80 characters."));
        if(request.TargetType=="SingleTenant"&&request.TenantIds.Distinct().Count()!=1)return BadRequest(ApiResponse.Fail("Single tenant targeting requires exactly one tenant ID."));
        if(request.TargetType=="SelectedTenants"&&request.TenantIds.Count==0)return BadRequest(ApiResponse.Fail("Select at least one tenant."));
        if(request.TargetType=="PlanBasedTenants"&&request.PlanIds.Count==0)return BadRequest(ApiResponse.Fail("Select at least one plan ID."));
        var result=await service.PreviewTargetsAsync(request,ct); if(result is null)return NotFound(ApiResponse.Fail("Only a published release can be planned."));if(result.UnresolvedTargetCount>0)return BadRequest(ApiResponse.Fail("One or more selected tenant IDs are not available."));return Ok(ApiResponse<VersionTargetPreviewDto>.Ok(result));
    }

    [HttpPost, MigrationAuthorization(VersionControlPermissions.DeploymentCreate)]
    public async Task<IActionResult> Create(CreateDeploymentRequest request,CancellationToken ct)
    {
        if(request.TargetType is not("SingleTenant" or "SelectedTenants" or "AllEligibleTenants" or "PlanBasedTenants"))return BadRequest(ApiResponse.Fail("Unsupported tenant target strategy."));
        if(string.IsNullOrWhiteSpace(request.Environment)||request.Environment.Length>80)return BadRequest(ApiResponse.Fail("Environment is required and must be at most 80 characters."));
        if(request.DeploymentStrategy is not("Sequential" or "Batch" or "Canary"))return BadRequest(ApiResponse.Fail("Unsupported deployment strategy."));
        if(request.TargetType=="SingleTenant"&&request.TenantIds.Distinct().Count()!=1)return BadRequest(ApiResponse.Fail("Single tenant targeting requires exactly one tenant ID."));
        if(request.TargetType=="SelectedTenants"&&request.TenantIds.Count==0)return BadRequest(ApiResponse.Fail("Select at least one tenant."));
        if(request.TargetType=="PlanBasedTenants"&&request.PlanIds.Count==0)return BadRequest(ApiResponse.Fail("Select at least one plan ID."));
        var preview=await service.PreviewTargetsAsync(request,ct); if(preview is null)return BadRequest(ApiResponse.Fail("Only a published release can be planned."));if(preview.UnresolvedTargetCount>0)return BadRequest(ApiResponse.Fail("One or more selected tenant IDs are not available."));
        if(preview.TotalCount==0)return BadRequest(ApiResponse.Fail("The selected target strategy resolved to no tenants."));
        var targets=preview.Targets;
        var deployment=new ONEERP.Platform.API.Models.PlatformDeployment { ReleaseId=request.ReleaseId,DeploymentType="Immediate",DeploymentStrategy=request.DeploymentStrategy,Environment=request.Environment,DeploymentStatus="Draft",ScheduledAtUtc=null,DeploymentTimeZone=request.DeploymentTimeZone,BatchSize=request.BatchSize,DelayBetweenBatchesSeconds=request.DelayBetweenBatchesSeconds,MaximumConcurrentDeployments=request.MaximumConcurrentDeployments,FailureThreshold=request.FailureThreshold,StopOnFailure=request.StopOnFailure,MaintenanceWindowReference=request.MaintenanceWindowReference };
        var id=await repository.CreateDeploymentPlanAsync(deployment,targets,user.Username,ct);
        await audit.WriteAsync("PlatformDeployment",id.ToString(),"CreatePlan",user.Username,newValues:System.Text.Json.JsonSerializer.Serialize(new { request.ReleaseId,request.Environment,request.TargetType,TargetCount=targets.Count,EligibleCount=preview.EligibleCount }));
        return Ok(ApiResponse<object>.Ok(new { DeploymentId=id,ExecutionProviderConfigured=false,DeploymentStatus="Draft" },"Deployment plan and target snapshot created. No deployment was executed."));
    }

    [HttpGet("{id:long}"), MigrationAuthorization(VersionControlPermissions.DeploymentView)]
    public async Task<IActionResult> Get(long id,CancellationToken ct){var d=await repository.GetDeploymentAsync(id,ct);return d is null?NotFound(ApiResponse.Fail("Deployment plan was not found.")):Ok(ApiResponse<object>.Ok(new{Deployment=d,Targets=await repository.GetDeploymentTargetsAsync(id,ct),History=await repository.GetDeploymentHistoryAsync(id,ct)}));}
    [HttpGet("{id:long}/targets"), MigrationAuthorization(VersionControlPermissions.DeploymentView)]
    public async Task<IActionResult> Targets(long id,CancellationToken ct){if(await repository.GetDeploymentAsync(id,ct)is null)return NotFound(ApiResponse.Fail("Deployment plan was not found."));return Ok(ApiResponse<object>.Ok(await repository.GetDeploymentTargetsAsync(id,ct)));}
    [HttpGet("{id:long}/history"), MigrationAuthorization(VersionControlPermissions.DeploymentViewHistory)]
    public async Task<IActionResult> History(long id,CancellationToken ct){if(await repository.GetDeploymentAsync(id,ct)is null)return NotFound(ApiResponse.Fail("Deployment plan was not found."));return Ok(ApiResponse<object>.Ok(await repository.GetDeploymentHistoryAsync(id,ct)));}
    [HttpGet("{id:long}/logs"), MigrationAuthorization(VersionControlPermissions.DeploymentViewLogs)]
    public async Task<IActionResult> Logs(long id,CancellationToken ct){if(await repository.GetDeploymentAsync(id,ct)is null)return NotFound(ApiResponse.Fail("Deployment plan was not found."));return Ok(ApiResponse<object>.Ok(Array.Empty<object>(),"No execution logs exist because no execution provider is configured."));}

    [HttpPost("{id:long}/validate"), MigrationAuthorization(VersionControlPermissions.DeploymentValidate)]
    public async Task<IActionResult> Validate(long id,CancellationToken ct){var result=await service.ValidateDeploymentAsync(id,ct);if(result is null)return NotFound(ApiResponse.Fail("Deployment plan was not found."));await audit.WriteAsync("PlatformDeployment",id.ToString(),"ValidatePlan",user.Username,newValues:System.Text.Json.JsonSerializer.Serialize(new{result.TargetCount,result.EligibleCount,result.ExcludedCount,CanExecute=result.CanExecute}));return Ok(ApiResponse<DeploymentValidationDto>.Ok(result));}
    [HttpPost("{id:long}/schedule"), MigrationAuthorization(VersionControlPermissions.DeploymentSchedule)]
    public async Task<IActionResult> Schedule(long id,ScheduleDeploymentRequest request,CancellationToken ct){if(request.ScheduledAtUtc<=DateTime.UtcNow)return BadRequest(ApiResponse.Fail("Schedule time must be in the future."));if(!await repository.ScheduleDeploymentAsync(id,request.ScheduledAtUtc,request.TimeZone,user.Username,ct))return Conflict(ApiResponse.Fail("Only a draft with eligible targets can be scheduled."));await audit.WriteAsync("PlatformDeployment",id.ToString(),"SchedulePlan",user.Username);return Ok(ApiResponse.Ok("Plan scheduled as metadata only. No execution provider is configured."));}
    [HttpPost("{id:long}/cancel"), MigrationAuthorization(VersionControlPermissions.DeploymentCancel)]
    public async Task<IActionResult> Cancel(long id,CancelDeploymentRequest request,CancellationToken ct){if(!await repository.CancelDeploymentAsync(id,user.Username,request.Reason,ct))return Conflict(ApiResponse.Fail("Plan was not found or can no longer be cancelled."));await audit.WriteAsync("PlatformDeployment",id.ToString(),"CancelPlan",user.Username,newValues:request.Reason);return Ok(ApiResponse.Ok("Deployment plan cancelled."));}
    [HttpPost("{id:long}/start"), MigrationAuthorization(VersionControlPermissions.DeploymentStart)]
    public IActionResult Start(long id)=>StatusCode(409,ApiResponse.Fail("Deployment execution is disabled: no approved and verified deployment provider is configured."));
    [HttpPost("{id:long}/application-rollback"), MigrationAuthorization(VersionControlPermissions.DeploymentApplicationRollback)]
    public IActionResult ApplicationRollback(long id)=>StatusCode(409,ApiResponse.Fail("Application rollback is disabled until an approved application deployment provider is configured and verified."));
    [HttpPost("{id:long}/database-recovery"), MigrationAuthorization(VersionControlPermissions.DeploymentDatabaseRecovery)]
    public IActionResult DatabaseRecovery(long id)=>StatusCode(409,ApiResponse.Fail("Database recovery is disabled until backup and restore execution is implemented and verified."));
}

public sealed class ScheduleDeploymentRequest { public DateTime ScheduledAtUtc { get; set; } public string? TimeZone { get; set; } }
public sealed class CancelDeploymentRequest { public string? Reason { get; set; } }

[ApiController, AllowAnonymous, Route("api/platform/versions/tenants/report")]
public sealed class TenantVersionReportsController(IVersionControlRepository repository, ITenantRepository tenants, IConfiguration configuration) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Report(TenantVersionReportRequest request,CancellationToken ct)
    {
        var expected=configuration["VersionReporting:ServiceToken"];
        var supplied=Request.Headers["X-ONEERP-Version-Report-Key"].ToString();
        if(string.IsNullOrWhiteSpace(expected)||expected.Length<32||!FixedEquals(expected,supplied))return Unauthorized(ApiResponse.Fail("Version reporting credentials are not configured or are invalid."));
        if(request.TenantId<=0||string.IsNullOrWhiteSpace(request.Environment)||request.Environment.Length>80||request.DatabaseSchemaVersion<0||!RegexVersion(request.ApplicationVersion)||request.HealthStatus is not("HEALTHY" or "WARNING" or "UNHEALTHY" or "UNKNOWN"))return BadRequest(ApiResponse.Fail("Tenant version report fields are invalid."));
        var tenant=await tenants.GetByIdAsync(request.TenantId);
        if(tenant is null||tenant.IsDeleted||!string.Equals(tenant.Status,"Active",StringComparison.OrdinalIgnoreCase)||!string.Equals(tenant.TenantCode,request.TenantCode,StringComparison.OrdinalIgnoreCase))return Unauthorized(ApiResponse.Fail("Tenant identity does not match an active platform tenant."));
        var correlation=Guid.NewGuid(); var now=DateTime.UtcNow;
        var state=await repository.SaveTenantVersionReportAsync(request,correlation,now,ct);
        return Ok(ApiResponse<TenantVersionReportDto>.Ok(new(){TenantId=state.TenantId,TenantCode=tenant.TenantCode,Environment=state.Environment,ApplicationVersion=state.ApplicationVersion,DatabaseSchemaVersion=state.DatabaseSchemaVersion,HealthStatus=state.HealthStatus,ReportedAtUtc=state.LastReportedAtUtc,CorrelationId=correlation},"Tenant version state recorded."));
    }
    private static bool FixedEquals(string expected,string supplied){var a=Encoding.UTF8.GetBytes(expected);var b=Encoding.UTF8.GetBytes(supplied);return a.Length==b.Length&&CryptographicOperations.FixedTimeEquals(a,b);}
    private static bool RegexVersion(string value)=>System.Text.RegularExpressions.Regex.IsMatch(value??"",@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$");
}
