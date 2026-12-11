using System.Data;
using System.Data.Common;
using Dapper;
using ONEERP.Platform.API.Data;
using ONEERP.Platform.API.DTOs;
using ONEERP.Platform.API.Models;
using ONEERP.Shared.Models;

namespace ONEERP.Platform.API.Repositories;

public interface IVersionControlRepository
{
    Task<PaginatedResult<PlatformRelease>> GetReleasesAsync(ReleaseListQuery query, CancellationToken ct = default);
    Task<PlatformRelease?> GetReleaseAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<PlatformReleaseMigration>> GetReleaseMigrationsAsync(long id, CancellationToken ct = default);
    Task<long> CreateReleaseAsync(PlatformRelease release, IReadOnlyList<ReleaseMigrationRequest> migrations, CancellationToken ct = default);
    Task<bool> UpdateDraftReleaseAsync(long id, PlatformRelease release, IReadOnlyList<ReleaseMigrationRequest> migrations, CancellationToken ct = default);
    Task<bool> SetReleaseValidationAsync(long id, bool valid, string warningsJson, CancellationToken ct = default);
    Task<bool> PublishReleaseAsync(long id, string actor, CancellationToken ct = default);
    Task<bool> DeprecateReleaseAsync(long id, string actor, CancellationToken ct = default);
    Task<IReadOnlyList<VersionTenantCandidate>> GetVersionCandidatesAsync(string environment, CancellationToken ct = default);
    Task<TenantVersionState> SaveTenantVersionReportAsync(TenantVersionReportRequest request, Guid correlationId, DateTime reportedAtUtc, CancellationToken ct = default);
    Task<PaginatedResult<PlatformDeployment>> GetDeploymentsAsync(DeploymentListQuery query, CancellationToken ct = default);
    Task<PlatformDeployment?> GetDeploymentAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<PlatformDeploymentTarget>> GetDeploymentTargetsAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<PlatformDeploymentHistory>> GetDeploymentHistoryAsync(long id, CancellationToken ct = default);
    Task<long> CreateDeploymentPlanAsync(PlatformDeployment deployment, IReadOnlyList<PlatformDeploymentTarget> targets, string actor, CancellationToken ct = default);
    Task<bool> ScheduleDeploymentAsync(long id, DateTime scheduledAtUtc, string? timeZone, string actor, CancellationToken ct = default);
    Task<bool> CancelDeploymentAsync(long id, string actor, string? reason, CancellationToken ct = default);
    Task<(long Total, long Published, long Stable)> GetReleaseCountsAsync(CancellationToken ct = default);
    Task<(int InProgress, int Failed)> GetDeploymentCountsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PlatformSchemaMigrationRun>> GetPlatformMigrationRunsAsync(CancellationToken ct = default);
}

public sealed class VersionControlRepository(IDbConnectionFactory connections) : IVersionControlRepository
{
    private const string ReleaseColumns = @"
        ReleaseId, VersionNumber, ReleaseName, Description, ReleaseType, ReleaseChannel, BuildNumber, ReleaseDateUtc,
        ArtifactName, ArtifactVersion, ArtifactReference, ArtifactChecksumSha256, ArtifactSizeBytes, BuildCommit,
        BuildPipelineId, BuildTimestampUtc, ArtifactVerificationStatus, MinimumTenantVersion, MaximumTenantVersion,
        MinimumSchemaVersion, MaximumSchemaVersion, TargetSchemaVersion, CompatibleTenantRuntime,
        IsBreakingChange, HasDatabaseMigration, MigrationBundleReference, MigrationOrder, BackupRequired,
        MigrationsReversible, MigrationTimeoutSeconds, ReleaseNotesJson, ReleaseStatus, ValidationStatus,
        ValidationWarningsJson, PublishedAtUtc, PublishedBy, CreatedBy, CreatedAtUtc, UpdatedBy, UpdatedAtUtc";

    private const string DeploymentColumns = @"
        d.DeploymentId, d.DeploymentCode, d.ReleaseId, r.VersionNumber AS ReleaseVersion, r.ReleaseName,
        d.DeploymentType, d.DeploymentStrategy, d.Environment, d.DeploymentStatus, d.ScheduledAtUtc,
        d.DeploymentTimeZone, d.BatchSize, d.DelayBetweenBatchesSeconds, d.MaximumConcurrentDeployments,
        d.FailureThreshold, d.StopOnFailure, d.MaintenanceWindowReference, d.CreatedBy, d.CreatedAtUtc,
        d.UpdatedAtUtc,
        (SELECT COUNT(1) FROM dbo.PlatformDeploymentTargets t WHERE t.DeploymentId=d.DeploymentId) AS TargetCount,
        (SELECT COUNT(1) FROM dbo.PlatformDeploymentTargets t WHERE t.DeploymentId=d.DeploymentId AND t.EligibilityStatus=N'ELIGIBLE') AS EligibleCount,
        (SELECT COUNT(1) FROM dbo.PlatformDeploymentTargets t WHERE t.DeploymentId=d.DeploymentId AND t.EligibilityStatus<>N'ELIGIBLE') AS ExcludedCount";

    public async Task<PaginatedResult<PlatformRelease>> GetReleasesAsync(ReleaseListQuery query, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 100);
        var search = (query.Search ?? string.Empty).Trim();
        var sort = query.SortBy?.ToLowerInvariant() switch
        {
            "versionnumber" => "VersionNumber",
            "releasedateutc" => "ReleaseDateUtc",
            "status" => "ReleaseStatus",
            "channel" => "ReleaseChannel",
            _ => "CreatedAtUtc"
        };
        var direction = string.Equals(query.SortDirection, "asc", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";
        const string where = @"
            WHERE (@search=N'' OR VersionNumber LIKE N'%' + @search + N'%' OR ReleaseName LIKE N'%' + @search + N'%' OR BuildNumber LIKE N'%' + @search + N'%')
              AND (@channel IS NULL OR ReleaseChannel=@channel)
              AND (@type IS NULL OR ReleaseType=@type)
              AND (@status IS NULL OR ReleaseStatus=@status)
              AND (@fromUtc IS NULL OR ReleaseDateUtc>=@fromUtc)
              AND (@toUtc IS NULL OR ReleaseDateUtc<@toUtc)";
        using var db = connections.CreatePlatformConnection();
        var args = new { search, channel = EmptyToNull(query.ReleaseChannel), type = EmptyToNull(query.ReleaseType), status = EmptyToNull(query.Status), fromUtc = query.FromUtc, toUtc = query.ToUtc, offset = (page - 1) * size, size };
        var total = await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(1) FROM dbo.PlatformReleases {where};", args, cancellationToken: ct));
        var rows = await db.QueryAsync<PlatformRelease>(new CommandDefinition($"SELECT {ReleaseColumns} FROM dbo.PlatformReleases {where} ORDER BY {sort} {direction}, ReleaseId DESC OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;", args, cancellationToken: ct));
        return Page(rows.ToList(), total, page, size);
    }

    public async Task<PlatformRelease?> GetReleaseAsync(long id, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        return await db.QuerySingleOrDefaultAsync<PlatformRelease>(new CommandDefinition($"SELECT {ReleaseColumns} FROM dbo.PlatformReleases WHERE ReleaseId=@id;", new { id }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<PlatformReleaseMigration>> GetReleaseMigrationsAsync(long id, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        var rows = await db.QueryAsync<PlatformReleaseMigration>(new CommandDefinition("SELECT * FROM dbo.PlatformReleaseMigrations WHERE ReleaseId=@id ORDER BY ExecutionOrder;", new { id }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<long> CreateReleaseAsync(PlatformRelease release, IReadOnlyList<ReleaseMigrationRequest> migrations, CancellationToken ct = default)
    {
        await using var db = (DbConnection)connections.CreatePlatformConnection();
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        try
        {
            var id = await db.ExecuteScalarAsync<long>(new CommandDefinition($@"
                INSERT dbo.PlatformReleases
                    (VersionNumber, ReleaseName, Description, ReleaseType, ReleaseChannel, BuildNumber, ReleaseDateUtc,
                     ArtifactName, ArtifactVersion, ArtifactReference, ArtifactChecksumSha256, ArtifactSizeBytes, BuildCommit,
                     BuildPipelineId, BuildTimestampUtc, MinimumTenantVersion, MaximumTenantVersion,
                     MinimumSchemaVersion, MaximumSchemaVersion, TargetSchemaVersion, CompatibleTenantRuntime, IsBreakingChange,
                     HasDatabaseMigration, MigrationBundleReference, MigrationOrder, BackupRequired, MigrationsReversible,
                     MigrationTimeoutSeconds, ReleaseNotesJson, ReleaseStatus, ValidationStatus, CreatedBy, UpdatedBy)
                OUTPUT INSERTED.ReleaseId
                VALUES
                    (@VersionNumber, @ReleaseName, @Description, @ReleaseType, @ReleaseChannel, @BuildNumber, @ReleaseDateUtc,
                     @ArtifactName, @ArtifactVersion, @ArtifactReference, @ArtifactChecksumSha256, @ArtifactSizeBytes, @BuildCommit,
                     @BuildPipelineId, @BuildTimestampUtc, @MinimumTenantVersion, @MaximumTenantVersion,
                     @MinimumSchemaVersion, @MaximumSchemaVersion, @TargetSchemaVersion, @CompatibleTenantRuntime, @IsBreakingChange,
                     @HasDatabaseMigration, @MigrationBundleReference, @MigrationOrder, @BackupRequired, @MigrationsReversible,
                     @MigrationTimeoutSeconds, @ReleaseNotesJson, N'Draft', N'NOT_VALIDATED', @CreatedBy, @UpdatedBy);",
                release, tx, cancellationToken: ct));
            await ReplaceReleaseMigrationsAsync(db, tx, id, migrations, ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch { await tx.RollbackAsync(ct); throw; }
    }

    public async Task<bool> UpdateDraftReleaseAsync(long id, PlatformRelease release, IReadOnlyList<ReleaseMigrationRequest> migrations, CancellationToken ct = default)
    {
        await using var db = (DbConnection)connections.CreatePlatformConnection();
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        try
        {
            var updated = await db.ExecuteAsync(new CommandDefinition(@"
                UPDATE dbo.PlatformReleases SET
                    VersionNumber=@VersionNumber, ReleaseName=@ReleaseName, Description=@Description,
                    ReleaseType=@ReleaseType, ReleaseChannel=@ReleaseChannel, BuildNumber=@BuildNumber,
                    ReleaseDateUtc=@ReleaseDateUtc, ArtifactName=@ArtifactName, ArtifactVersion=@ArtifactVersion,
                    ArtifactReference=@ArtifactReference, ArtifactChecksumSha256=@ArtifactChecksumSha256,
                    ArtifactSizeBytes=@ArtifactSizeBytes, BuildCommit=@BuildCommit, BuildPipelineId=@BuildPipelineId,
                    BuildTimestampUtc=@BuildTimestampUtc, MinimumTenantVersion=@MinimumTenantVersion,
                    MaximumTenantVersion=@MaximumTenantVersion,
                    MinimumSchemaVersion=@MinimumSchemaVersion, MaximumSchemaVersion=@MaximumSchemaVersion,
                    TargetSchemaVersion=@TargetSchemaVersion, CompatibleTenantRuntime=@CompatibleTenantRuntime,
                    IsBreakingChange=@IsBreakingChange, HasDatabaseMigration=@HasDatabaseMigration,
                    MigrationBundleReference=@MigrationBundleReference, MigrationOrder=@MigrationOrder,
                    BackupRequired=@BackupRequired, MigrationsReversible=@MigrationsReversible,
                    MigrationTimeoutSeconds=@MigrationTimeoutSeconds, ReleaseNotesJson=@ReleaseNotesJson,
                    ReleaseStatus=N'Draft', ValidationStatus=N'NOT_VALIDATED', ValidationWarningsJson=NULL,
                    UpdatedBy=@UpdatedBy, UpdatedAtUtc=SYSUTCDATETIME()
                WHERE ReleaseId=@id AND ReleaseStatus IN (N'Draft',N'Validated');",
                new { id, release.VersionNumber, release.ReleaseName, release.Description, release.ReleaseType, release.ReleaseChannel,
                    release.BuildNumber, release.ReleaseDateUtc, release.ArtifactName, release.ArtifactVersion,
                    release.ArtifactReference, release.ArtifactChecksumSha256, release.ArtifactSizeBytes, release.BuildCommit,
                    release.BuildPipelineId, release.BuildTimestampUtc, release.MinimumTenantVersion, release.MaximumTenantVersion,
                    release.MinimumSchemaVersion, release.MaximumSchemaVersion, release.TargetSchemaVersion,
                    release.CompatibleTenantRuntime, release.IsBreakingChange, release.HasDatabaseMigration, release.MigrationBundleReference,
                    release.MigrationOrder, release.BackupRequired, release.MigrationsReversible, release.MigrationTimeoutSeconds,
                    release.ReleaseNotesJson, release.UpdatedBy }, tx, cancellationToken: ct));
            if (updated == 0) { await tx.RollbackAsync(ct); return false; }
            await ReplaceReleaseMigrationsAsync(db, tx, id, migrations, ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch { await tx.RollbackAsync(ct); throw; }
    }

    public async Task<bool> SetReleaseValidationAsync(long id, bool valid, string warningsJson, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        return await db.ExecuteAsync(new CommandDefinition(@"
            UPDATE dbo.PlatformReleases SET ReleaseStatus=CASE WHEN @valid=1 THEN N'Validated' ELSE N'Draft' END,
                ValidationStatus=CASE WHEN @valid=1 THEN N'VALID' ELSE N'INVALID' END,
                ValidationWarningsJson=@warningsJson, ArtifactVerificationStatus=N'NOT_CONFIGURED', UpdatedAtUtc=SYSUTCDATETIME()
            WHERE ReleaseId=@id AND ReleaseStatus IN (N'Draft',N'Validated');", new { id, valid, warningsJson }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> PublishReleaseAsync(long id, string actor, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        return await db.ExecuteAsync(new CommandDefinition(@"
            UPDATE dbo.PlatformReleases SET ReleaseStatus=N'Published', PublishedAtUtc=SYSUTCDATETIME(),
                PublishedBy=@actor, UpdatedBy=@actor, UpdatedAtUtc=SYSUTCDATETIME()
            WHERE ReleaseId=@id AND ReleaseStatus=N'Validated' AND ValidationStatus=N'VALID';", new { id, actor }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> DeprecateReleaseAsync(long id, string actor, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        return await db.ExecuteAsync(new CommandDefinition(@"
            UPDATE dbo.PlatformReleases SET ReleaseStatus=N'Deprecated', UpdatedBy=@actor, UpdatedAtUtc=SYSUTCDATETIME()
            WHERE ReleaseId=@id AND ReleaseStatus=N'Published';", new { id, actor }, cancellationToken: ct)) > 0;
    }

    public async Task<IReadOnlyList<VersionTenantCandidate>> GetVersionCandidatesAsync(string environment, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        var rows = await db.QueryAsync<VersionTenantCandidate>(new CommandDefinition(@"
            SELECT t.TenantId, t.TenantCode, t.TenantName, t.PlanId, p.PlanName, t.Status AS TenantStatus,
                   t.IsDeleted,
                   CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.TenantConnections tc WHERE tc.TenantId=t.TenantId AND tc.IsActive=1) THEN 1 ELSE 0 END AS bit) AS DatabaseProvisioned,
                   v.ApplicationVersion, v.DatabaseSchemaVersion, v.HealthStatus, v.LastReportedAtUtc, v.LastDeploymentId
            FROM dbo.Tenants t
            LEFT JOIN dbo.Plans p ON p.PlanId=t.PlanId
            LEFT JOIN dbo.TenantVersionStates v ON v.TenantId=t.TenantId AND v.Environment=@environment
            WHERE t.IsDeleted=0
            ORDER BY t.TenantName, t.TenantId;", new { environment }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<TenantVersionState> SaveTenantVersionReportAsync(TenantVersionReportRequest request, Guid correlationId, DateTime reportedAtUtc, CancellationToken ct = default)
    {
        await using var db = (DbConnection)connections.CreatePlatformConnection();
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        try
        {
            await db.ExecuteAsync(new CommandDefinition(@"
                MERGE dbo.TenantVersionStates AS target
                USING (SELECT @TenantId AS TenantId, @Environment AS Environment) AS source
                ON target.TenantId=source.TenantId AND target.Environment=source.Environment
                WHEN MATCHED THEN UPDATE SET ApplicationVersion=@ApplicationVersion, DatabaseSchemaVersion=@DatabaseSchemaVersion,
                    HealthStatus=@HealthStatus, LastHealthCheckAtUtc=@LastHealthCheckAtUtc, LastReportedAtUtc=@reportedAtUtc
                WHEN NOT MATCHED THEN INSERT (TenantId,Environment,ApplicationVersion,DatabaseSchemaVersion,HealthStatus,LastHealthCheckAtUtc,LastReportedAtUtc)
                    VALUES (@TenantId,@Environment,@ApplicationVersion,@DatabaseSchemaVersion,@HealthStatus,@LastHealthCheckAtUtc,@reportedAtUtc);",
                new { request.TenantId, request.Environment, request.ApplicationVersion, request.DatabaseSchemaVersion, request.HealthStatus, request.LastHealthCheckAtUtc, reportedAtUtc }, tx, cancellationToken: ct));
            await db.ExecuteAsync(new CommandDefinition(@"
                INSERT dbo.TenantVersionReportHistory(TenantId,Environment,ApplicationVersion,DatabaseSchemaVersion,HealthStatus,ReportedAtUtc,CorrelationId)
                VALUES (@TenantId,@Environment,@ApplicationVersion,@DatabaseSchemaVersion,@HealthStatus,@reportedAtUtc,@correlationId);",
                new { request.TenantId, request.Environment, request.ApplicationVersion, request.DatabaseSchemaVersion, request.HealthStatus, reportedAtUtc, correlationId }, tx, cancellationToken: ct));
            var state = await db.QuerySingleAsync<TenantVersionState>(new CommandDefinition(@"
                SELECT * FROM dbo.TenantVersionStates WHERE TenantId=@tenantId AND Environment=@environment;",
                new { tenantId = request.TenantId, environment = request.Environment }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return state;
        }
        catch { await tx.RollbackAsync(ct); throw; }
    }

    public async Task<PaginatedResult<PlatformDeployment>> GetDeploymentsAsync(DeploymentListQuery query, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 100);
        var search = (query.Search ?? string.Empty).Trim();
        const string where = @"
            WHERE (@search=N'' OR d.DeploymentCode LIKE N'%' + @search + N'%' OR r.VersionNumber LIKE N'%' + @search + N'%' OR r.ReleaseName LIKE N'%' + @search + N'%')
              AND (@status IS NULL OR d.DeploymentStatus=@status) AND (@environment IS NULL OR d.Environment=@environment)
              AND (@fromUtc IS NULL OR d.CreatedAtUtc>=@fromUtc) AND (@toUtc IS NULL OR d.CreatedAtUtc<@toUtc)";
        using var db = connections.CreatePlatformConnection();
        var args = new { search, status = EmptyToNull(query.Status), environment = EmptyToNull(query.Environment), fromUtc = query.FromUtc, toUtc = query.ToUtc, offset = (page - 1) * size, size };
        var total = await db.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(1) FROM dbo.PlatformDeployments d JOIN dbo.PlatformReleases r ON r.ReleaseId=d.ReleaseId {where};", args, cancellationToken: ct));
        var rows = await db.QueryAsync<PlatformDeployment>(new CommandDefinition($"SELECT {DeploymentColumns} FROM dbo.PlatformDeployments d JOIN dbo.PlatformReleases r ON r.ReleaseId=d.ReleaseId {where} ORDER BY COALESCE(d.ScheduledAtUtc,d.CreatedAtUtc) DESC,d.DeploymentId DESC OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;", args, cancellationToken: ct));
        return Page(rows.ToList(), total, page, size);
    }

    public async Task<PlatformDeployment?> GetDeploymentAsync(long id, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        return await db.QuerySingleOrDefaultAsync<PlatformDeployment>(new CommandDefinition($"SELECT {DeploymentColumns} FROM dbo.PlatformDeployments d JOIN dbo.PlatformReleases r ON r.ReleaseId=d.ReleaseId WHERE d.DeploymentId=@id;", new { id }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<PlatformDeploymentTarget>> GetDeploymentTargetsAsync(long id, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        var rows = await db.QueryAsync<PlatformDeploymentTarget>(new CommandDefinition(@"
            SELECT dt.*, t.TenantCode, t.TenantName, p.PlanName
            FROM dbo.PlatformDeploymentTargets dt JOIN dbo.Tenants t ON t.TenantId=dt.TenantId
            LEFT JOIN dbo.Plans p ON p.PlanId=t.PlanId WHERE dt.DeploymentId=@id
            ORDER BY t.TenantName,t.TenantId;", new { id }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<PlatformDeploymentHistory>> GetDeploymentHistoryAsync(long id, CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        var rows = await db.QueryAsync<PlatformDeploymentHistory>(new CommandDefinition("SELECT * FROM dbo.PlatformDeploymentHistory WHERE DeploymentId=@id ORDER BY CreatedAtUtc DESC,DeploymentHistoryId DESC;", new { id }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<long> CreateDeploymentPlanAsync(PlatformDeployment deployment, IReadOnlyList<PlatformDeploymentTarget> targets, string actor, CancellationToken ct = default)
    {
        await using var db = (DbConnection)connections.CreatePlatformConnection();
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            foreach (var tenantId in targets.Select(t => t.TenantId).Distinct().Order())
            {
                var lockResult = await db.ExecuteScalarAsync<int>(new CommandDefinition(@"
                    DECLARE @result int;
                    EXEC @result=sys.sp_getapplock @Resource=@resource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=0,@DbPrincipal='public';
                    SELECT @result;", new { resource = $"ONEERP:version-plan:{tenantId}:{deployment.Environment}" }, tx, cancellationToken: ct));
                if (lockResult < 0) throw new InvalidOperationException($"A deployment plan is being created for tenant {tenantId}. Retry shortly.");
                var duplicate = await db.ExecuteScalarAsync<int>(new CommandDefinition(@"
                    SELECT COUNT(1) FROM dbo.PlatformDeploymentTargets dt WITH (UPDLOCK,HOLDLOCK)
                    JOIN dbo.PlatformDeployments d ON d.DeploymentId=dt.DeploymentId
                    WHERE dt.TenantId=@tenantId AND d.Environment=@environment AND d.ReleaseId=@releaseId
                      AND d.DeploymentStatus IN (N'Draft',N'Scheduled');",
                    new { tenantId, environment = deployment.Environment, releaseId = deployment.ReleaseId }, tx, cancellationToken: ct));
                if (duplicate > 0) throw new InvalidOperationException($"Tenant {tenantId} already has an active plan for this release and environment.");
            }

            var code = $"DEP-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}"[..25].ToUpperInvariant();
            var id = await db.ExecuteScalarAsync<long>(new CommandDefinition(@"
                INSERT dbo.PlatformDeployments(DeploymentCode,ReleaseId,DeploymentType,DeploymentStrategy,Environment,DeploymentStatus,
                    ScheduledAtUtc,DeploymentTimeZone,BatchSize,DelayBetweenBatchesSeconds,MaximumConcurrentDeployments,FailureThreshold,
                    StopOnFailure,MaintenanceWindowReference,CreatedBy)
                OUTPUT INSERTED.DeploymentId
                VALUES(@code,@ReleaseId,@DeploymentType,@DeploymentStrategy,@Environment,@DeploymentStatus,@ScheduledAtUtc,
                    @DeploymentTimeZone,@BatchSize,@DelayBetweenBatchesSeconds,@MaximumConcurrentDeployments,@FailureThreshold,
                    @StopOnFailure,@MaintenanceWindowReference,@actor);",
                new { code, deployment.ReleaseId, deployment.DeploymentType, deployment.DeploymentStrategy, deployment.Environment,
                    deployment.DeploymentStatus, deployment.ScheduledAtUtc, deployment.DeploymentTimeZone, deployment.BatchSize,
                    deployment.DelayBetweenBatchesSeconds, deployment.MaximumConcurrentDeployments, deployment.FailureThreshold,
                    deployment.StopOnFailure, deployment.MaintenanceWindowReference, actor }, tx, cancellationToken: ct));

            foreach (var target in targets)
            {
                target.DeploymentId = id;
                await db.ExecuteAsync(new CommandDefinition(@"
                    INSERT dbo.PlatformDeploymentTargets(DeploymentId,TenantId,FromApplicationVersion,ToApplicationVersion,
                        FromSchemaVersion,ToSchemaVersion,CompatibilityStatus,EligibilityStatus,EligibilityReason,TargetStatus)
                    VALUES(@DeploymentId,@TenantId,@FromApplicationVersion,@ToApplicationVersion,@FromSchemaVersion,@ToSchemaVersion,
                        @CompatibilityStatus,@EligibilityStatus,@EligibilityReason,@TargetStatus);", target, tx, cancellationToken: ct));
            }
            await InsertDeploymentHistoryAsync(db, tx, id, "PlanCreated", null, deployment.DeploymentStatus, actor, "Deployment plan and target snapshot created.", ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch { await tx.RollbackAsync(ct); throw; }
    }

    public async Task<bool> ScheduleDeploymentAsync(long id, DateTime scheduledAtUtc, string? timeZone, string actor, CancellationToken ct = default)
    {
        await using var db = (DbConnection)connections.CreatePlatformConnection();
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        try
        {
            var updated = await db.ExecuteAsync(new CommandDefinition(@"
                UPDATE dbo.PlatformDeployments SET DeploymentType=N'Scheduled',DeploymentStatus=N'Scheduled',ScheduledAtUtc=@scheduledAtUtc,
                    DeploymentTimeZone=@timeZone,UpdatedAtUtc=SYSUTCDATETIME()
                WHERE DeploymentId=@id AND DeploymentStatus=N'Draft'
                  AND EXISTS(SELECT 1 FROM dbo.PlatformDeploymentTargets WHERE DeploymentId=@id AND EligibilityStatus=N'ELIGIBLE');",
                new { id, scheduledAtUtc, timeZone }, tx, cancellationToken: ct));
            if (updated == 0) { await tx.RollbackAsync(ct); return false; }
            await InsertDeploymentHistoryAsync(db, tx, id, "PlanScheduled", "Draft", "Scheduled", actor, null, ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch { await tx.RollbackAsync(ct); throw; }
    }

    public async Task<bool> CancelDeploymentAsync(long id, string actor, string? reason, CancellationToken ct = default)
    {
        await using var db = (DbConnection)connections.CreatePlatformConnection();
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        try
        {
            var oldStatus = await db.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT DeploymentStatus FROM dbo.PlatformDeployments WITH (UPDLOCK,HOLDLOCK) WHERE DeploymentId=@id;", new { id }, tx, cancellationToken: ct));
            if (oldStatus is not ("Draft" or "Scheduled")) { await tx.RollbackAsync(ct); return false; }
            await db.ExecuteAsync(new CommandDefinition("UPDATE dbo.PlatformDeployments SET DeploymentStatus=N'Cancelled',UpdatedAtUtc=SYSUTCDATETIME() WHERE DeploymentId=@id; UPDATE dbo.PlatformDeploymentTargets SET TargetStatus=N'CANCELLED' WHERE DeploymentId=@id AND TargetStatus=N'PLANNED';", new { id }, tx, cancellationToken: ct));
            await InsertDeploymentHistoryAsync(db, tx, id, "PlanCancelled", oldStatus, "Cancelled", actor, reason, ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch { await tx.RollbackAsync(ct); throw; }
    }

    public async Task<(long Total, long Published, long Stable)> GetReleaseCountsAsync(CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        return await db.QuerySingleAsync<(long Total, long Published, long Stable)>(new CommandDefinition(@"
            SELECT COUNT_BIG(1) AS Total,
                   COALESCE(SUM(CASE WHEN ReleaseStatus=N'Published' THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END),0) AS Published,
                   COALESCE(SUM(CASE WHEN ReleaseStatus=N'Published' AND ReleaseChannel=N'Stable' THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END),0) AS Stable
            FROM dbo.PlatformReleases;", cancellationToken: ct));
    }

    public async Task<(int InProgress, int Failed)> GetDeploymentCountsAsync(CancellationToken ct = default)
    {
        using var db = connections.CreatePlatformConnection();
        return await db.QuerySingleAsync<(int InProgress, int Failed)>(new CommandDefinition(@"
            SELECT COALESCE(SUM(CASE WHEN DeploymentStatus IN(N'Queued',N'InProgress',N'RollingBack') THEN 1 ELSE 0 END),0) AS InProgress,
                   COALESCE(SUM(CASE WHEN DeploymentStatus IN(N'Failed',N'PartiallySucceeded') THEN 1 ELSE 0 END),0) AS Failed
            FROM dbo.PlatformDeployments;", cancellationToken: ct));
    }

    public async Task<IReadOnlyList<PlatformSchemaMigrationRun>> GetPlatformMigrationRunsAsync(CancellationToken ct = default)
    {
        using var db=connections.CreatePlatformConnection();
        var rows=await db.QueryAsync<PlatformSchemaMigrationRun>(new CommandDefinition(@"
            SELECT TOP (50) MigrationRunId,ScriptName,ScriptChecksumSha256,Status,BatchCount,StartedAtUtc,CompletedAtUtc,
                   PerformedBy,ErrorType,ErrorMessage
            FROM dbo.PlatformSchemaMigrationRuns ORDER BY StartedAtUtc DESC,MigrationRunId DESC;",cancellationToken:ct));
        return rows.ToList();
    }

    private static async Task ReplaceReleaseMigrationsAsync(DbConnection db, DbTransaction tx, long id, IReadOnlyList<ReleaseMigrationRequest> migrations, CancellationToken ct)
    {
        await db.ExecuteAsync(new CommandDefinition("DELETE dbo.PlatformReleaseMigrations WHERE ReleaseId=@id;", new { id }, tx, cancellationToken: ct));
        foreach (var migration in migrations.OrderBy(m => m.ExecutionOrder))
            await db.ExecuteAsync(new CommandDefinition(@"
                INSERT dbo.PlatformReleaseMigrations(ReleaseId,MigrationName,MigrationVersion,FromSchemaVersion,ToSchemaVersion,
                    MigrationReference,ExecutionOrder,IsReversible,BackupRequired,TimeoutSeconds)
                VALUES(@id,@MigrationName,@MigrationVersion,@FromSchemaVersion,@ToSchemaVersion,@MigrationReference,
                    @ExecutionOrder,@IsReversible,@BackupRequired,@TimeoutSeconds);", new { id, migration.MigrationName, migration.MigrationVersion,
                    migration.FromSchemaVersion, migration.ToSchemaVersion, migration.MigrationReference, migration.ExecutionOrder,
                    migration.IsReversible, migration.BackupRequired, migration.TimeoutSeconds }, tx, cancellationToken: ct));
    }

    private static Task<int> InsertDeploymentHistoryAsync(DbConnection db, DbTransaction tx, long id, string action, string? oldStatus,
        string? newStatus, string actor, string? reason, CancellationToken ct)
        => db.ExecuteAsync(new CommandDefinition(@"
            INSERT dbo.PlatformDeploymentHistory(DeploymentId,Action,OldStatus,NewStatus,Reason,PerformedBy)
            VALUES(@id,@action,@oldStatus,@newStatus,@reason,@actor);", new { id, action, oldStatus, newStatus, reason, actor }, tx, cancellationToken: ct));

    private static PaginatedResult<T> Page<T>(List<T> items, int total, int page, int size) => new()
    {
        Items = items,
        TotalCount = total,
        PageNumber = page,
        PageSize = size
    };

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
