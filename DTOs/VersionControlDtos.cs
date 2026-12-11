using ONEERP.Platform.API.Models;
using ONEERP.Shared.Models;

namespace ONEERP.Platform.API.DTOs;

public sealed class ReleaseNotesDto
{
    public string? NewFeatures { get; set; }
    public string? Improvements { get; set; }
    public string? BugFixes { get; set; }
    public string? SecurityFixes { get; set; }
    public string? BreakingChanges { get; set; }
    public string? KnownIssues { get; set; }
    public string? UpgradeInstructions { get; set; }
    public string? RollbackInstructions { get; set; }
}

public sealed class ReleaseMigrationRequest
{
    public string MigrationName { get; set; } = string.Empty;
    public int MigrationVersion { get; set; }
    public int? FromSchemaVersion { get; set; }
    public int ToSchemaVersion { get; set; }
    public string MigrationReference { get; set; } = string.Empty;
    public int ExecutionOrder { get; set; }
    public bool IsReversible { get; set; }
    public bool BackupRequired { get; set; } = true;
    public int? TimeoutSeconds { get; set; }
}

public sealed class CreateReleaseRequest
{
    public string VersionNumber { get; set; } = string.Empty;
    public string ReleaseName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string ReleaseType { get; set; } = "Patch";
    public string ReleaseChannel { get; set; } = "Stable";
    public string BuildNumber { get; set; } = string.Empty;
    public DateTime ReleaseDateUtc { get; set; }
    public string ArtifactName { get; set; } = string.Empty;
    public string ArtifactVersion { get; set; } = string.Empty;
    public string ArtifactReference { get; set; } = string.Empty;
    public string ArtifactChecksumSha256 { get; set; } = string.Empty;
    public long? ArtifactSizeBytes { get; set; }
    public string BuildCommit { get; set; } = string.Empty;
    public string? BuildPipelineId { get; set; }
    public DateTime? BuildTimestampUtc { get; set; }
    public string? MinimumTenantVersion { get; set; }
    public string? MaximumTenantVersion { get; set; }
    public int? MinimumSchemaVersion { get; set; }
    public int? MaximumSchemaVersion { get; set; }
    public int? TargetSchemaVersion { get; set; }
    public string? CompatibleTenantRuntime { get; set; }
    public bool IsBreakingChange { get; set; }
    public bool HasDatabaseMigration { get; set; }
    public string? MigrationBundleReference { get; set; }
    public int? MigrationOrder { get; set; }
    public bool BackupRequired { get; set; }
    public bool MigrationsReversible { get; set; }
    public int? MigrationTimeoutSeconds { get; set; }
    public ReleaseNotesDto? ReleaseNotes { get; set; }
    public List<ReleaseMigrationRequest> Migrations { get; set; } = [];
}

public sealed class ReleaseListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Search { get; set; }
    public string? ReleaseChannel { get; set; }
    public string? ReleaseType { get; set; }
    public string? Status { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public string? SortBy { get; set; }
    public string? SortDirection { get; set; }
}

public sealed class ReleaseValidationDto
{
    public long ReleaseId { get; set; }
    public bool IsValid { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;
    public string ArtifactVerificationStatus { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}

public sealed class TenantVersionReportRequest
{
    public int TenantId { get; set; }
    public string TenantCode { get; set; } = string.Empty;
    public string Environment { get; set; } = string.Empty;
    public string ApplicationVersion { get; set; } = string.Empty;
    public int DatabaseSchemaVersion { get; set; }
    public string HealthStatus { get; set; } = "UNKNOWN";
    public DateTime? LastHealthCheckAtUtc { get; set; }
    public Guid? CorrelationId { get; set; }
}

public sealed class TenantVersionReportDto
{
    public int TenantId { get; set; }
    public string TenantCode { get; set; } = string.Empty;
    public string Environment { get; set; } = string.Empty;
    public string ApplicationVersion { get; set; } = string.Empty;
    public int DatabaseSchemaVersion { get; set; }
    public string HealthStatus { get; set; } = string.Empty;
    public DateTime ReportedAtUtc { get; set; }
    public Guid CorrelationId { get; set; }
}

public class VersionTargetPreviewRequest
{
    public long ReleaseId { get; set; }
    public string Environment { get; set; } = string.Empty;
    public string TargetType { get; set; } = "SelectedTenants";
    public List<int> TenantIds { get; set; } = [];
    public List<int> PlanIds { get; set; } = [];
}

public sealed class VersionTargetPreviewDto
{
    public string TargetType { get; set; } = string.Empty;
    public int TotalCount { get; set; }
    public int EligibleCount { get; set; }
    public int ExcludedCount { get; set; }
    public int UnresolvedTargetCount { get; set; }
    public bool ExecutionProviderConfigured { get; set; }
    public List<PlatformDeploymentTarget> Targets { get; set; } = [];
}

public sealed class CreateDeploymentRequest : VersionTargetPreviewRequest
{
    public string DeploymentType { get; set; } = "Immediate";
    public string DeploymentStrategy { get; set; } = "Sequential";
    public DateTime? ScheduledAtUtc { get; set; }
    public string? DeploymentTimeZone { get; set; }
    public int? BatchSize { get; set; }
    public int? DelayBetweenBatchesSeconds { get; set; }
    public int? MaximumConcurrentDeployments { get; set; }
    public int? FailureThreshold { get; set; }
    public bool StopOnFailure { get; set; } = true;
    public string? MaintenanceWindowReference { get; set; }
}

public sealed class DeploymentListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? Environment { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
}

public sealed class DeploymentValidationDto
{
    public long DeploymentId { get; set; }
    public int TargetCount { get; set; }
    public int EligibleCount { get; set; }
    public int ExcludedCount { get; set; }
    public bool ExecutionProviderConfigured { get; set; }
    public bool CanExecute { get; set; }
    public bool DatabaseRollbackAvailable { get; set; }
    public List<PlatformDeploymentTarget> Targets { get; set; } = [];
}

public sealed class VersionDashboardDto
{
    public string PlatformName { get; set; } = "ONE ERP";
    public string CurrentPlatformVersion { get; set; } = string.Empty;
    public string BuildNumber { get; set; } = string.Empty;
    public string? BuildCommit { get; set; }
    public string DeploymentEnvironment { get; set; } = string.Empty;
    public string ReleaseChannel { get; set; } = "Unregistered";
    public string? LatestStableVersion { get; set; }
    public long TotalReleases { get; set; }
    public int ActiveTenants { get; set; }
    public int TenantsOnLatestVersion { get; set; }
    public int TenantsWithUpdatesAvailable { get; set; }
    public int DeploymentsInProgress { get; set; }
    public int FailedDeployments { get; set; }
    public int? PendingMigrations { get; set; }
    public int TenantsRequiringAttention { get; set; }
    public bool DeploymentExecutionConfigured { get; set; }
    public bool BackupRestoreVerified { get; set; }
    public List<VersionDistributionDto> TenantDistribution { get; set; } = [];
    public List<VersionTenantSummaryDto> UpdateAvailability { get; set; } = [];
    public List<PlatformDeployment> RecentDeployments { get; set; } = [];
    public List<PlatformSchemaMigrationRun> RecentPlatformMigrationRuns { get; set; } = [];
}

public sealed class VersionDistributionDto
{
    public string Version { get; set; } = string.Empty;
    public int TenantCount { get; set; }
    public decimal Percentage { get; set; }
    public string? ReleaseChannel { get; set; }
    public string DeploymentStatus { get; set; } = string.Empty;
}

public sealed class VersionTenantSummaryDto
{
    public int TenantId { get; set; }
    public string TenantCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string CurrentVersion { get; set; } = string.Empty;
    public string? LatestCompatibleVersion { get; set; }
    public string UpdateStatus { get; set; } = string.Empty;
    public long? LastDeploymentId { get; set; }
    public string Environment { get; set; } = string.Empty;
}

public sealed class VersionControlDashboardDto
{
    public VersionDashboardDto Dashboard { get; set; } = new();
}

public static class VersionControlMapper
{
    public static PlatformRelease ToEntity(CreateReleaseRequest r, string actor, string? releaseNotesJson) => new()
    {
        VersionNumber = r.VersionNumber.Trim(), ReleaseName = r.ReleaseName.Trim(), Description = Clean(r.Description),
        ReleaseType = r.ReleaseType.Trim(), ReleaseChannel = r.ReleaseChannel.Trim(), BuildNumber = r.BuildNumber.Trim(),
        ReleaseDateUtc = NormalizeUtc(r.ReleaseDateUtc), ArtifactName = r.ArtifactName.Trim(), ArtifactVersion = r.ArtifactVersion.Trim(),
        ArtifactReference = r.ArtifactReference.Trim(), ArtifactChecksumSha256 = r.ArtifactChecksumSha256.Trim().ToLowerInvariant(),
        ArtifactSizeBytes = r.ArtifactSizeBytes, BuildCommit = r.BuildCommit.Trim(), BuildPipelineId = Clean(r.BuildPipelineId),
        BuildTimestampUtc = r.BuildTimestampUtc is null ? null : NormalizeUtc(r.BuildTimestampUtc.Value),
        MinimumTenantVersion = Clean(r.MinimumTenantVersion), MaximumTenantVersion = Clean(r.MaximumTenantVersion),
        MinimumSchemaVersion = r.MinimumSchemaVersion,
        MaximumSchemaVersion = r.MaximumSchemaVersion, TargetSchemaVersion = r.TargetSchemaVersion,
        CompatibleTenantRuntime = Clean(r.CompatibleTenantRuntime), IsBreakingChange = r.IsBreakingChange,
        HasDatabaseMigration = r.HasDatabaseMigration, MigrationBundleReference = Clean(r.MigrationBundleReference),
        MigrationOrder = r.MigrationOrder, BackupRequired = r.BackupRequired, MigrationsReversible = r.MigrationsReversible,
        MigrationTimeoutSeconds = r.MigrationTimeoutSeconds, ReleaseNotesJson = releaseNotesJson,
        CreatedBy = actor, UpdatedBy = actor
    };

    public static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
