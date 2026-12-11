namespace ONEERP.Platform.API.Models;

public sealed class PlatformRelease
{
    public long ReleaseId { get; set; }
    public string VersionNumber { get; set; } = string.Empty;
    public string ReleaseName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string ReleaseType { get; set; } = string.Empty;
    public string ReleaseChannel { get; set; } = string.Empty;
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
    public string ArtifactVerificationStatus { get; set; } = "NOT_CONFIGURED";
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
    public string? ReleaseNotesJson { get; set; }
    public string ReleaseStatus { get; set; } = "Draft";
    public string ValidationStatus { get; set; } = "NOT_VALIDATED";
    public string? ValidationWarningsJson { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public string? PublishedBy { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class TenantVersionState
{
    public long TenantVersionStateId { get; set; }
    public int TenantId { get; set; }
    public string Environment { get; set; } = string.Empty;
    public string ApplicationVersion { get; set; } = string.Empty;
    public int DatabaseSchemaVersion { get; set; }
    public string HealthStatus { get; set; } = "UNKNOWN";
    public long? LastDeploymentId { get; set; }
    public DateTime? LastHealthCheckAtUtc { get; set; }
    public DateTime LastReportedAtUtc { get; set; }
}

public sealed class PlatformReleaseMigration
{
    public long ReleaseMigrationId { get; set; }
    public long ReleaseId { get; set; }
    public string MigrationName { get; set; } = string.Empty;
    public int MigrationVersion { get; set; }
    public int? FromSchemaVersion { get; set; }
    public int ToSchemaVersion { get; set; }
    public string MigrationReference { get; set; } = string.Empty;
    public int ExecutionOrder { get; set; }
    public bool IsReversible { get; set; }
    public bool BackupRequired { get; set; }
    public int? TimeoutSeconds { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class VersionTenantCandidate
{
    public int TenantId { get; set; }
    public string TenantCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public int? PlanId { get; set; }
    public string? PlanName { get; set; }
    public string TenantStatus { get; set; } = string.Empty;
    public bool IsDeleted { get; set; }
    public bool DatabaseProvisioned { get; set; }
    public string? ApplicationVersion { get; set; }
    public int? DatabaseSchemaVersion { get; set; }
    public string? HealthStatus { get; set; }
    public DateTime? LastReportedAtUtc { get; set; }
    public long? LastDeploymentId { get; set; }
}

public sealed class PlatformDeployment
{
    public long DeploymentId { get; set; }
    public string DeploymentCode { get; set; } = string.Empty;
    public long ReleaseId { get; set; }
    public string ReleaseVersion { get; set; } = string.Empty;
    public string ReleaseName { get; set; } = string.Empty;
    public string DeploymentType { get; set; } = string.Empty;
    public string DeploymentStrategy { get; set; } = string.Empty;
    public string Environment { get; set; } = string.Empty;
    public string DeploymentStatus { get; set; } = "Draft";
    public DateTime? ScheduledAtUtc { get; set; }
    public string? DeploymentTimeZone { get; set; }
    public int? BatchSize { get; set; }
    public int? DelayBetweenBatchesSeconds { get; set; }
    public int? MaximumConcurrentDeployments { get; set; }
    public int? FailureThreshold { get; set; }
    public bool StopOnFailure { get; set; }
    public string? MaintenanceWindowReference { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public int TargetCount { get; set; }
    public int EligibleCount { get; set; }
    public int ExcludedCount { get; set; }
}

public sealed class PlatformDeploymentTarget
{
    public long DeploymentTargetId { get; set; }
    public long DeploymentId { get; set; }
    public int TenantId { get; set; }
    public string TenantCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string? PlanName { get; set; }
    public string? FromApplicationVersion { get; set; }
    public string ToApplicationVersion { get; set; } = string.Empty;
    public int? FromSchemaVersion { get; set; }
    public int? ToSchemaVersion { get; set; }
    public string CompatibilityStatus { get; set; } = "UNKNOWN";
    public string EligibilityStatus { get; set; } = "UNKNOWN";
    public string? EligibilityReason { get; set; }
    public string TargetStatus { get; set; } = "PLANNED";
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class PlatformDeploymentHistory
{
    public long DeploymentHistoryId { get; set; }
    public long DeploymentId { get; set; }
    public int? TenantId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? OldStatus { get; set; }
    public string? NewStatus { get; set; }
    public string? Reason { get; set; }
    public string PerformedBy { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class PlatformSchemaMigrationRun
{
    public long MigrationRunId { get; set; }
    public string ScriptName { get; set; } = string.Empty;
    public string ScriptChecksumSha256 { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int BatchCount { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string PerformedBy { get; set; } = string.Empty;
    public string? ErrorType { get; set; }
    public string? ErrorMessage { get; set; }
}
