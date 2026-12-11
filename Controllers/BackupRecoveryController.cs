using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.Platform.API.Data;
using ONEERP.Platform.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.Platform.API.Controllers;

public sealed class BackupListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public int? TenantId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public string? BackupType { get; set; }
    public string? Status { get; set; }
    public string? StorageProvider { get; set; }
    public string? Search { get; set; }
}
public sealed class BackupPolicyRecord
{
    public int BackupPolicyId { get; set; }
    public int? TenantId { get; set; }
    public string PolicyName { get; set; } = "";
    public string? Description { get; set; }
    public string? BackupScope { get; set; }
    public string? DatabaseName { get; set; }
    public string? BackupType { get; set; }
    public string? ScheduleType { get; set; }
    public string FrequencyCode { get; set; } = "";
    public DateTime? StartDate { get; set; }
    public TimeSpan? StartTime { get; set; }
    public string? Timezone { get; set; }
    public int RetentionDays { get; set; }
    public int? RetainedBackups { get; set; }
    public string? StorageProvider { get; set; }
    public string? StoragePath { get; set; }
    public bool EncryptionEnabled { get; set; }
    public bool CompressionEnabled { get; set; }
    public bool VerificationRequired { get; set; }
    public bool IsEnabled { get; set; }
}
public sealed class BackupPolicyInput
{
    public string PolicyName { get; set; } = "";
    public string? Description { get; set; }
    public string BackupScope { get; set; } = "Platform";
    public int? TenantId { get; set; }
    public string? DatabaseName { get; set; }
    public string BackupType { get; set; } = "Full";
    public string ScheduleType { get; set; } = "Manual";
    public string? FrequencyCode { get; set; }
    public DateTime? StartDate { get; set; }
    public TimeSpan? StartTime { get; set; }
    public string? Timezone { get; set; }
    public int RetentionDays { get; set; }
    public int RetainedBackups { get; set; }
    public string StorageProvider { get; set; } = "";
    public string StoragePath { get; set; } = "";
    public bool EncryptionEnabled { get; set; }
    public bool CompressionEnabled { get; set; }
    public bool VerificationRequired { get; set; }
    public bool IsEnabled { get; set; }
}
public sealed class BackupJobRecord
{
    public long JobId { get; set; }
    public int BackupPolicyId { get; set; }
    public string? PolicyName { get; set; }
    public int? TenantId { get; set; }
    public string? TenantName { get; set; }
    public string? DatabaseName { get; set; }
    public string BackupType { get; set; } = "";
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public int? DurationSeconds { get; set; }
    public long? SizeBytes { get; set; }
    public string? StorageLocation { get; set; }
    public string Status { get; set; } = "";
    public string? ErrorDetails { get; set; }
}
public sealed class RestoreRecord
{
    public long RestoreRequestId { get; set; }
    public long SourceBackupId { get; set; }
    public int? TenantId { get; set; }
    public string? TenantName { get; set; }
    public string SourceDatabase { get; set; } = "";
    public string TargetDatabase { get; set; } = "";
    public string RestoreType { get; set; } = "";
    public int RequestedBy { get; set; }
    public int? ApprovedBy { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string Status { get; set; } = "";
}
public sealed class RestoreInput
{
    public long SourceBackupId { get; set; }
    public string TargetDatabase { get; set; } = "";
    public string RestoreType { get; set; } = "";
    public string Reason { get; set; } = "";
}
public sealed class BackupIdInput { public long BackupId { get; set; } public bool TestRestore { get; set; } }
public sealed class PolicyIdInput { public int PolicyId { get; set; } }
public sealed class RestoreExecuteInput { public string Confirmation { get; set; } = ""; }

/// <summary>Metadata and approval API. Execution and verification remain blocked until a verified worker is configured.</summary>
[ApiController, Authorize, Route("api/platform/backup")]
public sealed class BackupRecoveryController(IDbConnectionFactory connections, ICurrentUser user) : ControllerBase
{
    private const string PolicyColumns = "BackupPolicyId,TenantId,PolicyName,Description,BackupScope,DatabaseName,BackupType,ScheduleType,FrequencyCode,StartDate,StartTime,Timezone,RetentionDays,RetainedBackups,StorageProvider,StoragePath,EncryptionEnabled,CompressionEnabled,VerificationRequired,IsEnabled";

    [HttpGet("dashboard"), MigrationAuthorization(BackupPermissions.View)]
    public async Task<IActionResult> Dashboard([FromQuery] BackupListQuery q, CancellationToken ct)
    {
        using var db = connections.CreatePlatformConnection();
        const string sql = @"SELECT COUNT(*) FROM dbo.BackupPolicies WHERE (@TenantId IS NULL OR TenantId=@TenantId);
SELECT COUNT(*) FROM dbo.BackupPolicies WHERE IsEnabled=1 AND (@TenantId IS NULL OR TenantId=@TenantId);
SELECT COUNT(*) FROM dbo.BackupJobs WHERE (@TenantId IS NULL OR TenantId=@TenantId);
SELECT COUNT(*) FROM dbo.BackupJobs WHERE Status=N'Completed' AND (@TenantId IS NULL OR TenantId=@TenantId);
SELECT COUNT(*) FROM dbo.BackupJobs WHERE Status=N'Failed' AND (@TenantId IS NULL OR TenantId=@TenantId);
SELECT COUNT(*) FROM dbo.BackupJobs WHERE Status=N'Running' AND (@TenantId IS NULL OR TenantId=@TenantId);
SELECT MAX(CompletedAtUtc) FROM dbo.BackupJobs WHERE Status=N'Completed' AND (@TenantId IS NULL OR TenantId=@TenantId);
SELECT COUNT(*) FROM dbo.RestoreRequests WHERE (@TenantId IS NULL OR TenantId=@TenantId);";
        using var result = await db.QueryMultipleAsync(new CommandDefinition(sql, new { q.TenantId }, cancellationToken: ct));
        var totalPolicies = await result.ReadFirstAsync<int>();
        var activePolicies = await result.ReadFirstAsync<int>();
        var totalJobs = await result.ReadFirstAsync<int>();
        var successfulBackups = await result.ReadFirstAsync<int>();
        var failedBackups = await result.ReadFirstAsync<int>();
        var runningBackups = await result.ReadFirstAsync<int>();
        var lastSuccessfulBackupUtc = await result.ReadFirstOrDefaultAsync<DateTime?>();
        var restoreOperations = await result.ReadFirstAsync<int>();
        var jobStatus = (await db.QueryAsync<object>(new CommandDefinition("SELECT Status,COUNT(*) AS Count FROM dbo.BackupJobs WHERE (@TenantId IS NULL OR TenantId=@TenantId) GROUP BY Status",new { q.TenantId },cancellationToken:ct))).ToArray();
        var recentJobs = (await db.QueryAsync<BackupJobRecord>(new CommandDefinition(JobSelect+" WHERE (@TenantId IS NULL OR j.TenantId=@TenantId) ORDER BY j.JobId DESC OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY",new { q.TenantId },cancellationToken:ct))).ToArray();
        var failedJobs = (await db.QueryAsync<BackupJobRecord>(new CommandDefinition(JobSelect+" WHERE j.Status=N'Failed' AND (@TenantId IS NULL OR j.TenantId=@TenantId) ORDER BY j.JobId DESC OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY",new { q.TenantId },cancellationToken:ct))).ToArray();
        var recentRestores = (await db.QueryAsync<RestoreRecord>(new CommandDefinition("SELECT TOP (5) RestoreRequestId,SourceBackupId,TenantId,SourceDatabase,TargetDatabase,RestoreType,RequestedBy,ApprovedBy,StartedAtUtc,CompletedAtUtc,Status FROM dbo.RestoreRequests WHERE (@TenantId IS NULL OR TenantId=@TenantId) ORDER BY RestoreRequestId DESC",new { q.TenantId },cancellationToken:ct))).ToArray();
        var recentVerifications = (await db.QueryAsync<object>(new CommandDefinition("SELECT TOP (5) VerificationId,BackupId,Status,IntegrityStatus,TestRestoreStatus,LastTestUtc,DurationSeconds,RpoMinutes,RtoMinutes,Details FROM dbo.RecoveryVerifications WHERE (@TenantId IS NULL OR TenantId=@TenantId) ORDER BY VerificationId DESC",new { q.TenantId },cancellationToken:ct))).ToArray();
        return Ok(ApiResponse<object>.Ok(new {
            totalPolicies, activePolicies, totalJobs, successfulBackups, failedBackups, runningBackups,
            lastSuccessfulBackupUtc, storageUsedBytes = (long?)null, recoveryVerificationStatus = "Unverified",
            restoreOperations, jobStatus, recentJobs,
            failedJobs, upcomingSchedules = Array.Empty<object>(),
            storageUsage = Array.Empty<object>(), tenantCoverage = Array.Empty<object>(),
            recentVerifications, recentRestores,
            systemHealth = new[] { new { component = "Backup worker", status = "Not configured", detail = "No execution provider is configured." } },
            alerts = Array.Empty<object>()
        }));
    }

    [HttpGet("policies"), MigrationAuthorization(BackupPermissions.View)]
    public async Task<IActionResult> Policies([FromQuery] BackupListQuery q, CancellationToken ct)
    {
        using var db = connections.CreatePlatformConnection();
        var where = "(@TenantId IS NULL OR TenantId=@TenantId) AND (@Search IS NULL OR PolicyName LIKE N'%' + @Search + N'%') AND (@BackupType IS NULL OR BackupType=@BackupType) AND (@StorageProvider IS NULL OR StorageProvider=@StorageProvider)";
        var page = Page(q); var size = Size(q);
        var args = new { q.TenantId, q.Search, q.BackupType, q.StorageProvider, Offset = (page-1)*size, Size = size };
        var total = await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.BackupPolicies WHERE {where}", args, cancellationToken: ct));
        var rows = (await db.QueryAsync<BackupPolicyRecord>(new CommandDefinition($"SELECT {PolicyColumns} FROM dbo.BackupPolicies WHERE {where} ORDER BY BackupPolicyId DESC OFFSET @Offset ROWS FETCH NEXT @Size ROWS ONLY", args, cancellationToken: ct))).ToList();
        return Ok(ApiResponse<PaginatedResult<BackupPolicyRecord>>.Ok(Paged(rows,total,page,size)));
    }

    [HttpGet("policies/{id:int}"), MigrationAuthorization(BackupPermissions.View)]
    public async Task<IActionResult> Policy(int id, CancellationToken ct)
    {
        using var db = connections.CreatePlatformConnection();
        var row = await db.QuerySingleOrDefaultAsync<BackupPolicyRecord>(new CommandDefinition($"SELECT {PolicyColumns} FROM dbo.BackupPolicies WHERE BackupPolicyId=@id",new { id },cancellationToken:ct));
        return row is null ? NotFound(ApiResponse.Fail("Policy was not found.")) : Ok(ApiResponse<BackupPolicyRecord>.Ok(row));
    }

    [HttpPost("policies"), MigrationAuthorization(BackupPermissions.PolicyManage)]
    public async Task<IActionResult> CreatePolicy(BackupPolicyInput input, CancellationToken ct)
    {
        var error = ValidatePolicy(input); if (error is not null) return BadRequest(ApiResponse.Fail(error));
        using var db = connections.CreatePlatformConnection();
        if (!await TenantExists(db,input.TenantId,ct)) return BadRequest(ApiResponse.Fail("Tenant was not found."));
        var id = await db.ExecuteScalarAsync<int>(new CommandDefinition(@"INSERT dbo.BackupPolicies
(TenantId,PolicyName,Description,BackupScope,DatabaseName,BackupType,ScheduleType,FrequencyCode,StartDate,StartTime,Timezone,RetentionDays,RetainedBackups,StorageProvider,StoragePath,EncryptionEnabled,CompressionEnabled,VerificationRequired,IsEnabled,UpdatedBy)
VALUES (@TenantId,@PolicyName,@Description,@BackupScope,@DatabaseName,@BackupType,@ScheduleType,@FrequencyCode,@StartDate,@StartTime,@Timezone,@RetentionDays,@RetainedBackups,@StorageProvider,@StoragePath,@EncryptionEnabled,@CompressionEnabled,@VerificationRequired,0,@Actor);
SELECT CONVERT(int,SCOPE_IDENTITY());", PolicyArgs(input,user.Username), cancellationToken:ct));
        await Audit(db,"PolicyCreated","BackupPolicy",id,input.TenantId,"Recorded",ct);
        return Ok(ApiResponse<object>.Ok(new { backupPolicyId=id },"Policy saved disabled. Enable only after an execution provider and storage are verified."));
    }

    [HttpPut("policies/{id:int}"), MigrationAuthorization(BackupPermissions.PolicyManage)]
    public async Task<IActionResult> UpdatePolicy(int id, BackupPolicyInput input, CancellationToken ct)
    {
        var error = ValidatePolicy(input); if (error is not null) return BadRequest(ApiResponse.Fail(error));
        using var db = connections.CreatePlatformConnection();
        if (!await TenantExists(db,input.TenantId,ct)) return BadRequest(ApiResponse.Fail("Tenant was not found."));
        var count = await db.ExecuteAsync(new CommandDefinition(@"UPDATE dbo.BackupPolicies SET TenantId=@TenantId,PolicyName=@PolicyName,Description=@Description,BackupScope=@BackupScope,DatabaseName=@DatabaseName,BackupType=@BackupType,ScheduleType=@ScheduleType,FrequencyCode=@FrequencyCode,StartDate=@StartDate,StartTime=@StartTime,Timezone=@Timezone,RetentionDays=@RetentionDays,RetainedBackups=@RetainedBackups,StorageProvider=@StorageProvider,StoragePath=@StoragePath,EncryptionEnabled=@EncryptionEnabled,CompressionEnabled=@CompressionEnabled,VerificationRequired=@VerificationRequired,IsEnabled=0,UpdatedBy=@Actor,UpdatedAt=SYSUTCDATETIME() WHERE BackupPolicyId=@Id",PolicyArgs(input,user.Username,id),cancellationToken:ct));
        if (count==0) return NotFound(ApiResponse.Fail("Policy was not found."));
        await Audit(db,"PolicyUpdated","BackupPolicy",id,input.TenantId,"Recorded",ct);
        return Ok(ApiResponse<object>.Ok(new { backupPolicyId=id },"Policy updated and disabled pending provider validation."));
    }

    [HttpPost("policies/{id:int}/enable"), MigrationAuthorization(BackupPermissions.PolicyManage)]
    public IActionResult EnablePolicy(int id) => Conflict(ApiResponse.Fail("Policy enabling is blocked: no verified backup execution provider is configured."));

    [HttpPost("policies/{id:int}/disable"), MigrationAuthorization(BackupPermissions.PolicyManage)]
    public async Task<IActionResult> DisablePolicy(int id, CancellationToken ct)
    {
        using var db = connections.CreatePlatformConnection();
        var count = await db.ExecuteAsync(new CommandDefinition("UPDATE dbo.BackupPolicies SET IsEnabled=0,UpdatedBy=@Actor,UpdatedAt=SYSUTCDATETIME() WHERE BackupPolicyId=@id",new { id, Actor=user.Username },cancellationToken:ct));
        if (count==0) return NotFound(ApiResponse.Fail("Policy was not found."));
        await Audit(db,"PolicyDisabled","BackupPolicy",id,null,"Recorded",ct);
        return Ok(ApiResponse.Ok("Policy disabled."));
    }

    [HttpGet("jobs"), MigrationAuthorization(BackupPermissions.View)]
    public Task<IActionResult> Jobs([FromQuery] BackupListQuery q, CancellationToken ct) => ListJobs(q,ct);
    [HttpGet("jobs/{id:long}"), MigrationAuthorization(BackupPermissions.View)]
    public async Task<IActionResult> Job(long id, CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection();
        var row=await db.QuerySingleOrDefaultAsync<BackupJobRecord>(new CommandDefinition(JobSelect+" WHERE j.JobId=@id",new { id },cancellationToken:ct));
        return row is null ? NotFound(ApiResponse.Fail("Job was not found.")) : Ok(ApiResponse<BackupJobRecord>.Ok(row));
    }
    [HttpPost("jobs"), MigrationAuthorization(BackupPermissions.Execute)]
    public IActionResult StartJob(PolicyIdInput input) => Conflict(ApiResponse.Fail("Backup execution is blocked: no verified SQL Server backup worker or storage provider is configured. No job was queued."));
    [HttpPost("jobs/{id:long}/retry"), MigrationAuthorization(BackupPermissions.Execute)]
    public IActionResult RetryJob(long id) => Conflict(ApiResponse.Fail("Backup retry is blocked: no verified backup worker is configured."));
    [HttpPost("jobs/{id:long}/cancel"), MigrationAuthorization(BackupPermissions.Execute)]
    public IActionResult CancelJob(long id) => Conflict(ApiResponse.Fail("Backup cancellation is unavailable without a running backup worker."));

    [HttpGet("restores"), MigrationAuthorization(BackupPermissions.View)]
    public async Task<IActionResult> Restores([FromQuery] BackupListQuery q, CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection(); var page=Page(q);var size=Size(q);
        const string where="(@TenantId IS NULL OR r.TenantId=@TenantId) AND (@Status IS NULL OR r.Status=@Status)";
        var args=new { q.TenantId,q.Status,Offset=(page-1)*size,Size=size };
        var total=await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.RestoreRequests r WHERE {where}",args,cancellationToken:ct));
        var rows=(await db.QueryAsync<RestoreRecord>(new CommandDefinition($"SELECT r.RestoreRequestId,r.SourceBackupId,r.TenantId,t.TenantName,r.SourceDatabase,r.TargetDatabase,r.RestoreType,r.RequestedBy,r.ApprovedBy,r.StartedAtUtc,r.CompletedAtUtc,r.Status FROM dbo.RestoreRequests r LEFT JOIN dbo.Tenants t ON t.TenantId=r.TenantId WHERE {where} ORDER BY r.RestoreRequestId DESC OFFSET @Offset ROWS FETCH NEXT @Size ROWS ONLY",args,cancellationToken:ct))).ToList();
        return Ok(ApiResponse<PaginatedResult<RestoreRecord>>.Ok(Paged(rows,total,page,size)));
    }
    [HttpGet("restores/{id:long}"), MigrationAuthorization(BackupPermissions.View)]
    public async Task<IActionResult> Restore(long id,CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection();
        var row=await db.QuerySingleOrDefaultAsync<RestoreRecord>(new CommandDefinition("SELECT RestoreRequestId,SourceBackupId,TenantId,SourceDatabase,TargetDatabase,RestoreType,RequestedBy,ApprovedBy,StartedAtUtc,CompletedAtUtc,Status FROM dbo.RestoreRequests WHERE RestoreRequestId=@id",new { id },cancellationToken:ct));
        return row is null ? NotFound(ApiResponse.Fail("Restore request was not found.")) : Ok(ApiResponse<RestoreRecord>.Ok(row));
    }
    [HttpPost("restores"), MigrationAuthorization(BackupPermissions.RestoreRequest)]
    public async Task<IActionResult> CreateRestore(RestoreInput input,CancellationToken ct)
    {
        if (input.SourceBackupId<1 || string.IsNullOrWhiteSpace(input.TargetDatabase) || input.TargetDatabase.Length>128 || string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length>1000 || input.RestoreType is not("Test/Isolated Restore" or "Full Database Restore" or "Tenant Database Restore" or "Point-in-Time Restore"))
            return BadRequest(ApiResponse.Fail("Valid source backup, target database, restore type and reason are required."));
        using var db=connections.CreatePlatformConnection();
        var source=await db.QuerySingleOrDefaultAsync<BackupJobRecord>(new CommandDefinition("SELECT j.TenantId,j.DatabaseName,j.Status FROM dbo.BackupJobs j WHERE j.JobId=@id AND EXISTS (SELECT 1 FROM dbo.BackupArtifacts a WHERE a.JobId=j.JobId AND a.IsVerified=1)",new { id=input.SourceBackupId },cancellationToken:ct));
        if (source?.Status!="Completed" || string.IsNullOrWhiteSpace(source.DatabaseName)) return Conflict(ApiResponse.Fail("A completed backup with a verified artifact and known source database is required."));
        if (string.Equals(source.DatabaseName,input.TargetDatabase,StringComparison.OrdinalIgnoreCase)) return Conflict(ApiResponse.Fail("A production database cannot be overwritten through this workflow."));
        var id=await db.ExecuteScalarAsync<long>(new CommandDefinition(@"INSERT dbo.RestoreRequests(SourceBackupId,TenantId,SourceDatabase,TargetDatabase,RestoreType,Reason,RequestedBy) VALUES (@SourceBackupId,@TenantId,@SourceDatabase,@TargetDatabase,@RestoreType,@Reason,@RequestedBy); SELECT CONVERT(bigint,SCOPE_IDENTITY());",new { input.SourceBackupId,source.TenantId,SourceDatabase=source.DatabaseName,TargetDatabase=input.TargetDatabase.Trim(),input.RestoreType,input.Reason,RequestedBy=user.UserId },cancellationToken:ct));
        await Audit(db,"RestoreRequested","RestoreRequest",id,source.TenantId,"Recorded",ct);
        return Ok(ApiResponse<object>.Ok(new { restoreRequestId=id, input.SourceBackupId, source.TenantId, sourceDatabase=source.DatabaseName, input.TargetDatabase, input.RestoreType, status="PendingApproval" },"Restore request recorded. No restore was executed."));
    }
    [HttpPost("restores/{id:long}/preview"), MigrationAuthorization(BackupPermissions.RestoreRequest)]
    public async Task<IActionResult> PreviewRestore(long id,CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection();
        var row=await db.QuerySingleOrDefaultAsync<RestoreRecord>(new CommandDefinition("SELECT RestoreRequestId,SourceBackupId,TenantId,SourceDatabase,TargetDatabase,RestoreType,Status FROM dbo.RestoreRequests WHERE RestoreRequestId=@id",new { id },cancellationToken:ct));
        if (row is null) return NotFound(ApiResponse.Fail("Restore request was not found."));
        return Ok(ApiResponse<object>.Ok(new { valid=false, errors=new[] { "Restore and backup-chain validation provider is not configured." }, warnings=Array.Empty<string>(), row.SourceDatabase,row.TargetDatabase,environment="Unknown",row.TenantId,impact="Not assessed",approvalRequired=true,preRestoreBackupRequired=true }));
    }
    [HttpPost("restores/{id:long}/approve"), MigrationAuthorization(BackupPermissions.RestoreApprove)]
    public IActionResult ApproveRestore(long id) => Conflict(ApiResponse.Fail("Restore approval is blocked until source backup, target ownership, chain and impact validation are implemented."));
    [HttpPost("restores/{id:long}/reject"), MigrationAuthorization(BackupPermissions.RestoreApprove)]
    public async Task<IActionResult> RejectRestore(long id,CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection();
        var count=await db.ExecuteAsync(new CommandDefinition("UPDATE dbo.RestoreRequests SET Status=N'Rejected',ApprovedBy=@Actor,ApprovedAtUtc=SYSUTCDATETIME() WHERE RestoreRequestId=@id AND Status=N'PendingApproval'",new { id,Actor=user.UserId },cancellationToken:ct));
        if (count==0) return Conflict(ApiResponse.Fail("Only a pending restore request can be rejected."));
        await Audit(db,"RestoreRejected","RestoreRequest",id,null,"Recorded",ct);
        return Ok(ApiResponse.Ok("Restore request rejected."));
    }
    [HttpPost("restores/{id:long}/execute"), MigrationAuthorization(BackupPermissions.RestoreExecute)]
    public IActionResult ExecuteRestore(long id,RestoreExecuteInput input) => Conflict(ApiResponse.Fail("Restore execution is blocked: no validated restore worker or approval workflow is configured."));

    [HttpGet("recovery-verifications"), MigrationAuthorization(BackupPermissions.View)]
    public async Task<IActionResult> Verifications([FromQuery] BackupListQuery q,CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection();var page=Page(q);var size=Size(q);
        var args=new { q.TenantId,Offset=(page-1)*size,Size=size };
        const string where="(@TenantId IS NULL OR TenantId=@TenantId)";
        var total=await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.RecoveryVerifications WHERE {where}",args,cancellationToken:ct));
        var rows=(await db.QueryAsync<object>(new CommandDefinition($"SELECT VerificationId,BackupId,Status,IntegrityStatus,TestRestoreStatus,LastTestUtc,DurationSeconds,RpoMinutes,RtoMinutes,Details FROM dbo.RecoveryVerifications WHERE {where} ORDER BY VerificationId DESC OFFSET @Offset ROWS FETCH NEXT @Size ROWS ONLY",args,cancellationToken:ct))).ToList();
        return Ok(ApiResponse<PaginatedResult<object>>.Ok(Paged(rows,total,page,size)));
    }
    [HttpPost("recovery-verifications"), MigrationAuthorization(BackupPermissions.Verify)]
    public IActionResult Verify(BackupIdInput input) => Conflict(ApiResponse.Fail("Recovery verification is blocked: no SQL verification or isolated test-restore worker is configured."));

    [HttpGet("audit-history"), MigrationAuthorization(BackupPermissions.AuditView)]
    public async Task<IActionResult> AuditHistory([FromQuery] BackupListQuery q,CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection();var page=Page(q);var size=Size(q);
        var args=new { q.TenantId,q.FromUtc,q.ToUtc,Offset=(page-1)*size,Size=size };
        const string where="(@TenantId IS NULL OR TenantId=@TenantId) AND (@FromUtc IS NULL OR TimestampUtc>=@FromUtc) AND (@ToUtc IS NULL OR TimestampUtc<DATEADD(day,1,@ToUtc))";
        var total=await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.BackupAuditHistory WHERE {where}",args,cancellationToken:ct));
        var rows=(await db.QueryAsync<object>(new CommandDefinition($"SELECT AuditId,UserId,Action,Entity,TenantId AS TenantScope,TimestampUtc,Result,CorrelationId,Details FROM dbo.BackupAuditHistory WHERE {where} ORDER BY AuditId DESC OFFSET @Offset ROWS FETCH NEXT @Size ROWS ONLY",args,cancellationToken:ct))).ToList();
        return Ok(ApiResponse<PaginatedResult<object>>.Ok(Paged(rows,total,page,size)));
    }

    private const string JobSelect="SELECT j.JobId,j.BackupPolicyId,p.PolicyName,j.TenantId,t.TenantName,j.BackupType,j.StartedAtUtc,j.CompletedAtUtc,DATEDIFF(second,j.StartedAtUtc,j.CompletedAtUtc) AS DurationSeconds,j.SizeBytes,j.StorageLocation,j.Status,j.ErrorDetails FROM dbo.BackupJobs j JOIN dbo.BackupPolicies p ON p.BackupPolicyId=j.BackupPolicyId LEFT JOIN dbo.Tenants t ON t.TenantId=j.TenantId";
    private async Task<IActionResult> ListJobs(BackupListQuery q,CancellationToken ct)
    {
        using var db=connections.CreatePlatformConnection();var page=Page(q);var size=Size(q);
        const string where="(@TenantId IS NULL OR j.TenantId=@TenantId) AND (@Status IS NULL OR j.Status=@Status) AND (@BackupType IS NULL OR j.BackupType=@BackupType) AND (@FromUtc IS NULL OR j.RequestedAtUtc>=@FromUtc) AND (@ToUtc IS NULL OR j.RequestedAtUtc<DATEADD(day,1,@ToUtc))";
        var args=new { q.TenantId,q.Status,q.BackupType,q.FromUtc,q.ToUtc,Offset=(page-1)*size,Size=size };
        var total=await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.BackupJobs j WHERE {where}",args,cancellationToken:ct));
        var rows=(await db.QueryAsync<BackupJobRecord>(new CommandDefinition(JobSelect+$" WHERE {where} ORDER BY j.JobId DESC OFFSET @Offset ROWS FETCH NEXT @Size ROWS ONLY",args,cancellationToken:ct))).ToList();
        return Ok(ApiResponse<PaginatedResult<BackupJobRecord>>.Ok(Paged(rows,total,page,size)));
    }
    private static int Page(BackupListQuery q)=>Math.Max(1,q.Page);
    private static int Size(BackupListQuery q)=>Math.Clamp(q.PageSize,1,100);
    private static PaginatedResult<T> Paged<T>(List<T> rows,int total,int page,int size)=>new(){Items=rows,TotalCount=total,PageNumber=page,PageSize=size};
    private static string? ValidatePolicy(BackupPolicyInput x)
    {
        if (string.IsNullOrWhiteSpace(x.PolicyName)||x.PolicyName.Length>150||x.Description?.Length>500||x.DatabaseName?.Length>128||x.StoragePath?.Length>400||x.StorageProvider?.Length>50||x.FrequencyCode?.Length>30||x.Timezone?.Length>100) return "Policy fields exceed allowed lengths or name is missing.";
        if (x.BackupScope is not("Platform" or "Tenant" or "Platform Metadata" or "Object Storage") || x.BackupType is not("Full" or "Differential" or "Transaction Log") || x.ScheduleType is not("Manual" or "Recurring")) return "Unsupported scope, backup type or schedule type.";
        if (x.BackupScope=="Tenant" && x.TenantId is null) return "A tenant ID is required for tenant scope.";
        if (x.BackupScope!="Tenant" && x.TenantId is not null) return "Tenant ID is only allowed for tenant scope.";
        if (x.RetentionDays<1||x.RetainedBackups<1||string.IsNullOrWhiteSpace(x.StorageProvider)||string.IsNullOrWhiteSpace(x.StoragePath)) return "Positive retention and storage configuration are required.";
        if (x.ScheduleType=="Recurring" && (string.IsNullOrWhiteSpace(x.FrequencyCode)||x.StartTime is null||string.IsNullOrWhiteSpace(x.Timezone))) return "Recurring schedules need frequency, start time and timezone.";
        return null;
    }
    private static object PolicyArgs(BackupPolicyInput x,string actor,int? id=null)=>new { Id=id,x.PolicyName,x.Description,x.BackupScope,x.TenantId,x.DatabaseName,x.BackupType,x.ScheduleType,FrequencyCode=x.FrequencyCode??"Manual",x.StartDate,x.StartTime,x.Timezone,x.RetentionDays,x.RetainedBackups,x.StorageProvider,x.StoragePath,x.EncryptionEnabled,x.CompressionEnabled,x.VerificationRequired,Actor=actor };
    private static async Task<bool> TenantExists(System.Data.IDbConnection db,int? id,CancellationToken ct)=>id is null || await db.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.Tenants WHERE TenantId=@id AND IsDeleted=0",new { id },cancellationToken:ct))==1;
    private async Task Audit(System.Data.IDbConnection db,string action,string entity,long entityId,int? tenantId,string result,CancellationToken ct)
    {
        await db.ExecuteAsync(new CommandDefinition("INSERT dbo.BackupAuditHistory(UserId,Action,Entity,EntityId,TenantId,Result,CorrelationId) VALUES (@UserId,@Action,@Entity,@EntityId,@TenantId,@Result,@CorrelationId)",new { UserId=user.UserId,Action=action,Entity=entity,EntityId=entityId,TenantId=tenantId,Result=result,CorrelationId=Guid.NewGuid() },cancellationToken:ct));
    }
}
