using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using ONEERP.Platform.API.DTOs;
using ONEERP.Platform.API.Models;
using ONEERP.Platform.API.Repositories;

namespace ONEERP.Platform.API.Services;

public sealed record OperationResult<T>(bool Success, string Message, T? Value = default);

public interface IVersionControlService
{
    Task<OperationResult<long>> CreateReleaseAsync(CreateReleaseRequest request, string actor, CancellationToken ct);
    Task<OperationResult<bool>> UpdateReleaseDraftAsync(long id, CreateReleaseRequest request, string actor, CancellationToken ct);
    Task<ReleaseValidationDto?> ValidateReleaseAsync(long id, CancellationToken ct);
    Task<VersionTargetPreviewDto?> PreviewTargetsAsync(VersionTargetPreviewRequest request, CancellationToken ct);
    Task<DeploymentValidationDto?> ValidateDeploymentAsync(long id, CancellationToken ct);
    Task<VersionDashboardDto> GetDashboardAsync(CancellationToken ct);
}

public sealed class VersionControlService(IVersionControlRepository repository, ITenantRepository tenants, IConfiguration configuration) : IVersionControlService
{
    private static readonly Regex SemVer = new(@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$", RegexOptions.Compiled);

    public async Task<OperationResult<long>> CreateReleaseAsync(CreateReleaseRequest request, string actor, CancellationToken ct)
    {
        var errors = ValidateReleaseFields(request);
        if (errors.Count != 0) return new(false, string.Join(" ", errors));
        var notes = request.ReleaseNotes is null ? null : JsonSerializer.Serialize(request.ReleaseNotes);
        try
        {
            var id = await repository.CreateReleaseAsync(VersionControlMapper.ToEntity(request, actor, notes), request.Migrations, ct);
            return new(true, "Release draft created.", id);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627) { return new(false, "A release with this version number already exists."); }
    }

    public async Task<OperationResult<bool>> UpdateReleaseDraftAsync(long id, CreateReleaseRequest request, string actor, CancellationToken ct)
    {
        var current = await repository.GetReleaseAsync(id, ct);
        if (current is null) return new(false, "Release was not found.");
        if (current.ReleaseStatus is not ("Draft" or "Validated")) return new(false, "Published release metadata is immutable.");
        var errors = ValidateReleaseFields(request);
        if (errors.Count != 0) return new(false, string.Join(" ", errors));
        try
        {
            var updated = await repository.UpdateDraftReleaseAsync(id, VersionControlMapper.ToEntity(request, actor,
                request.ReleaseNotes is null ? current.ReleaseNotesJson : JsonSerializer.Serialize(request.ReleaseNotes)), request.Migrations, ct);
            return updated ? new(true, "Draft updated.", true) : new(false, "Draft could not be updated.");
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627) { return new(false, "A release with this version number already exists."); }
    }

    public async Task<ReleaseValidationDto?> ValidateReleaseAsync(long id, CancellationToken ct)
    {
        var release = await repository.GetReleaseAsync(id, ct);
        if (release is null) return null;
        var migrations = await repository.GetReleaseMigrationsAsync(id, ct);
        var errors = new List<string>();
        var warnings = new List<string>();
        if (!SemVer.IsMatch(release.VersionNumber)) errors.Add("Version must use semantic version format, for example 2.4.1.");
        if (!Regex.IsMatch(release.ArtifactChecksumSha256, "^[a-fA-F0-9]{64}$")) errors.Add("Artifact SHA-256 checksum must contain 64 hexadecimal characters.");
        if (release.ArtifactReference.Length > 1000 || string.IsNullOrWhiteSpace(release.ArtifactReference)) errors.Add("Artifact reference is required and must be at most 1000 characters.");
        if (string.IsNullOrWhiteSpace(release.BuildNumber) || string.IsNullOrWhiteSpace(release.BuildCommit)) errors.Add("Build number and commit are required.");
        if (release.HasDatabaseMigration && (migrations.Count == 0 || release.TargetSchemaVersion is null)) errors.Add("Database releases require migration metadata and a target schema version.");
        if (!release.HasDatabaseMigration && migrations.Count > 0) errors.Add("Migration entries require the database migration option.");
        var ordered = migrations.OrderBy(m => m.ExecutionOrder).ToArray();
        if (ordered.Select(m => m.ExecutionOrder).Distinct().Count() != ordered.Length) errors.Add("Migration execution order values must be unique.");
        if (ordered.Any(m => string.IsNullOrWhiteSpace(m.MigrationReference) || m.ToSchemaVersion < 0)) errors.Add("Each migration needs a reference and a non-negative schema version.");
        if (ordered.Zip(ordered.Skip(1), (a,b) => b.ToSchemaVersion < a.ToSchemaVersion).Any(x => x)) errors.Add("Migration schema versions must move forward.");
        if (ordered.Zip(ordered.Skip(1), (a,b) => b.FromSchemaVersion.HasValue && b.FromSchemaVersion.Value != a.ToSchemaVersion).Any(x => x)) errors.Add("Migration schema ranges must form a continuous forward sequence.");
        if (ordered.Length>0 && release.TargetSchemaVersion.HasValue && ordered[^1].ToSchemaVersion != release.TargetSchemaVersion) errors.Add("The final migration schema version must match the release target schema version.");
        if (release.MinimumSchemaVersion.HasValue && release.MaximumSchemaVersion.HasValue && release.MinimumSchemaVersion > release.MaximumSchemaVersion) errors.Add("Minimum schema version cannot exceed maximum schema version.");
        if (release.TargetSchemaVersion.HasValue && ((release.MinimumSchemaVersion.HasValue && release.TargetSchemaVersion < release.MinimumSchemaVersion) || (release.MaximumSchemaVersion.HasValue && release.TargetSchemaVersion > release.MaximumSchemaVersion))) errors.Add("Target schema version must be inside the declared compatibility range.");
        warnings.Add("Artifact existence and checksum could not be verified because no artifact storage provider is configured.");
        if (release.HasDatabaseMigration) warnings.Add("Database rollback remains unavailable until backup and restore execution is verified.");
        var valid = errors.Count == 0;
        var warningsJson = JsonSerializer.Serialize(new { errors, warnings });
        await repository.SetReleaseValidationAsync(id, valid, warningsJson, ct);
        return new ReleaseValidationDto { ReleaseId=id, IsValid=valid, ValidationStatus=valid?"VALID":"INVALID", ArtifactVerificationStatus="NOT_CONFIGURED", Errors=errors, Warnings=warnings };
    }

    public async Task<VersionTargetPreviewDto?> PreviewTargetsAsync(VersionTargetPreviewRequest request, CancellationToken ct)
    {
        var release = await repository.GetReleaseAsync(request.ReleaseId, ct);
        if (release is null || release.ReleaseStatus != "Published") return null;
        var candidates = await repository.GetVersionCandidatesAsync(request.Environment, ct);
        var ids = request.TargetType switch
        {
            "AllEligibleTenants" => candidates.Select(t => t.TenantId).ToHashSet(),
            "PlanBasedTenants" => candidates.Where(t => request.PlanIds.Contains(t.PlanId ?? -1)).Select(t => t.TenantId).ToHashSet(),
            "SingleTenant" or "SelectedTenants" => request.TenantIds.ToHashSet(),
            _ => new HashSet<int>()
        };
        var targets = candidates.Where(t => ids.Contains(t.TenantId)).Select(t => EvaluateTarget(t, release)).ToList();
        var unresolved = request.TargetType is "SingleTenant" or "SelectedTenants" ? Math.Max(0, request.TenantIds.Distinct().Count()-targets.Count) : 0;
        return new VersionTargetPreviewDto { TargetType=request.TargetType, TotalCount=targets.Count, EligibleCount=targets.Count(t=>t.EligibilityStatus=="ELIGIBLE"), ExcludedCount=targets.Count(t=>t.EligibilityStatus!="ELIGIBLE"), UnresolvedTargetCount=unresolved, ExecutionProviderConfigured=false, Targets=targets };
    }

    public async Task<DeploymentValidationDto?> ValidateDeploymentAsync(long id, CancellationToken ct)
    {
        var deployment = await repository.GetDeploymentAsync(id, ct);
        if (deployment is null) return null;
        var snapshot = await repository.GetDeploymentTargetsAsync(id, ct);
        var current = await PreviewTargetsAsync(new VersionTargetPreviewRequest { ReleaseId=deployment.ReleaseId, Environment=deployment.Environment, TargetType="SelectedTenants", TenantIds=snapshot.Select(t=>t.TenantId).ToList() }, ct);
        var targets = current?.Targets ?? snapshot.ToList();
        return new DeploymentValidationDto { DeploymentId=id, TargetCount=targets.Count, EligibleCount=targets.Count(t=>t.EligibilityStatus=="ELIGIBLE"), ExcludedCount=targets.Count(t=>t.EligibilityStatus!="ELIGIBLE"), ExecutionProviderConfigured=false, CanExecute=false, DatabaseRollbackAvailable=false, Targets=targets };
    }

    public async Task<VersionDashboardDto> GetDashboardAsync(CancellationToken ct)
    {
        var releases = await repository.GetReleasesAsync(new ReleaseListQuery { Page=1, PageSize=100, SortBy="releasedateutc" }, ct);
        var counts = await repository.GetReleaseCountsAsync(ct);
        var deployments = await repository.GetDeploymentsAsync(new DeploymentListQuery { Page=1, PageSize=10 }, ct);
        var migrationRuns=await repository.GetPlatformMigrationRunsAsync(ct);
        var all = await tenants.GetActiveAsync();
        var states = await repository.GetVersionCandidatesAsync("Production", ct);
        var activeCount = all.Count();
        var published = releases.Items.Where(r=>r.ReleaseStatus=="Published" && r.ReleaseChannel=="Stable").OrderByDescending(r=>r.ReleaseDateUtc).ToArray();
        var latest = published.FirstOrDefault();
        var activeStates=states.Where(s=>string.Equals(s.TenantStatus,"Active",StringComparison.OrdinalIgnoreCase)).ToList();
        var groups = activeStates.Where(s=>!string.IsNullOrWhiteSpace(s.ApplicationVersion)).GroupBy(s=>s.ApplicationVersion!).Select(g=>new VersionDistributionDto { Version=g.Key,TenantCount=g.Count(),Percentage=activeCount==0?0:Math.Round(g.Count()*100m/activeCount,1),ReleaseChannel=published.FirstOrDefault(r=>r.VersionNumber==g.Key)?.ReleaseChannel,DeploymentStatus="Reported" }).ToList();
        var updateAvailable = latest is null ? 0 : activeStates.Count(s => !string.Equals(s.ApplicationVersion, latest.VersionNumber, StringComparison.OrdinalIgnoreCase) && EvaluateTarget(s,latest).EligibilityStatus=="ELIGIBLE");
        var attention=activeStates.Count(s=>string.IsNullOrWhiteSpace(s.ApplicationVersion)||s.DatabaseSchemaVersion is null||s.LastReportedAtUtc is null||s.LastReportedAtUtc<DateTime.UtcNow.AddDays(-30)||s.HealthStatus is "UNHEALTHY" or "UNKNOWN" or "WARNING");
        return new VersionDashboardDto { CurrentPlatformVersion=configuration["VersionControl:PlatformVersion"]??"Unregistered", BuildNumber=configuration["VersionControl:BuildNumber"]??"Unregistered", BuildCommit=configuration["VersionControl:BuildCommit"], DeploymentEnvironment=configuration["ASPNETCORE_ENVIRONMENT"]??"Unknown", ReleaseChannel="Unregistered", LatestStableVersion=latest?.VersionNumber, TotalReleases=counts.Total, ActiveTenants=activeCount, TenantsOnLatestVersion=latest is null?0:activeStates.Count(s=>s.ApplicationVersion==latest.VersionNumber), TenantsWithUpdatesAvailable=updateAvailable, DeploymentsInProgress=0, FailedDeployments=0, TenantsRequiringAttention=attention, DeploymentExecutionConfigured=false, BackupRestoreVerified=false, TenantDistribution=groups, RecentDeployments=deployments.Items, RecentPlatformMigrationRuns=migrationRuns.ToList() };
    }

    public static List<string> ValidateReleaseFields(CreateReleaseRequest r)
    {
        var errors = new List<string>();
        if (!SemVer.IsMatch(r.VersionNumber ?? "")) errors.Add("Version number must use semantic version format (x.y.z).");
        if (r.ReleaseType is not ("Major" or "Minor" or "Patch" or "Hotfix")) errors.Add("Release type must be Major, Minor, Patch or Hotfix.");
        if (r.ReleaseChannel is not ("Stable" or "Beta" or "Preview" or "Internal")) errors.Add("Release channel must be Stable, Beta, Preview or Internal.");
        if (string.IsNullOrWhiteSpace(r.ReleaseName) || r.ReleaseName.Length>200) errors.Add("Release name is required and must be at most 200 characters.");
        if (r.ReleaseDateUtc==default) errors.Add("Release date is required.");
        if (!Regex.IsMatch(r.ArtifactChecksumSha256??"", "^[a-fA-F0-9]{64}$")) errors.Add("Artifact SHA-256 checksum must contain 64 hexadecimal characters.");
        if (string.IsNullOrWhiteSpace(r.ArtifactReference) || r.ArtifactReference.Length>1000) errors.Add("Artifact reference is required and must be at most 1000 characters.");
        if (string.IsNullOrWhiteSpace(r.ArtifactName)||string.IsNullOrWhiteSpace(r.ArtifactVersion)||string.IsNullOrWhiteSpace(r.BuildNumber)||string.IsNullOrWhiteSpace(r.BuildCommit)) errors.Add("Artifact name, artifact version, build number and build commit are required.");
        if (r.ArtifactSizeBytes<0) errors.Add("Artifact size cannot be negative.");
        if (r.HasDatabaseMigration && (r.TargetSchemaVersion is null || r.Migrations.Count==0)) errors.Add("Database migration requires a target schema version and migration references.");
        if (r.MinimumTenantVersion is not null && !SemVer.IsMatch(r.MinimumTenantVersion) || r.MaximumTenantVersion is not null && !SemVer.IsMatch(r.MaximumTenantVersion)) errors.Add("Tenant compatibility versions must use semantic version format.");
        if (r.MinimumTenantVersion is not null && r.MaximumTenantVersion is not null && SemVer.IsMatch(r.MinimumTenantVersion) && SemVer.IsMatch(r.MaximumTenantVersion) && Compare(r.MinimumTenantVersion,r.MaximumTenantVersion)>0) errors.Add("Minimum tenant version cannot exceed the maximum tenant version.");
        if (r.MinimumSchemaVersion<0 || r.MaximumSchemaVersion<0 || r.TargetSchemaVersion<0 || r.Migrations.Any(m=>m.MigrationVersion<0||m.ToSchemaVersion<0||m.FromSchemaVersion<0)) errors.Add("Schema and migration versions cannot be negative.");
        if (r.Migrations.Any(m=>m.MigrationVersion<1||m.ExecutionOrder<1||(m.FromSchemaVersion.HasValue&&m.ToSchemaVersion<=m.FromSchemaVersion.Value))) errors.Add("Migration versions and execution order must be positive, with each schema migration moving forward.");
        if (r.Migrations.Any(m=>string.IsNullOrWhiteSpace(m.MigrationName)||string.IsNullOrWhiteSpace(m.MigrationReference))) errors.Add("Migration name and reference are required.");
        if (r.Migrations.Select(m=>m.ExecutionOrder).Distinct().Count()!=r.Migrations.Count) errors.Add("Migration execution order values must be unique.");
        return errors;
    }

    public static PlatformDeploymentTarget EvaluateTarget(VersionTenantCandidate t, PlatformRelease r, DateTime? evaluatedAtUtc = null)
    {
        var reasons = new List<string>();
        var compatible = true;
        var now = evaluatedAtUtc ?? DateTime.UtcNow;
        if (t.TenantStatus!="Active") reasons.Add("Tenant is not active.");
        if (!t.DatabaseProvisioned) reasons.Add("Tenant database is not provisioned.");
        if (string.IsNullOrWhiteSpace(t.ApplicationVersion) || t.DatabaseSchemaVersion is null) reasons.Add("Tenant version report is missing.");
        if (t.LastReportedAtUtc is null || t.LastReportedAtUtc < now.AddDays(-30)) reasons.Add("Tenant version report is stale.");
        if (t.HealthStatus!="HEALTHY") reasons.Add("Tenant health is not reported healthy.");
        if (t.ApplicationVersion is not null && Compare(t.ApplicationVersion,r.VersionNumber)>=0) { reasons.Add("Target release is not newer than the reported application version."); compatible=false; }
        if (t.ApplicationVersion is not null && r.MinimumTenantVersion is not null && Compare(t.ApplicationVersion,r.MinimumTenantVersion)<0) { reasons.Add("Application version is below the release minimum."); compatible=false; }
        if (t.ApplicationVersion is not null && r.MaximumTenantVersion is not null && Compare(t.ApplicationVersion,r.MaximumTenantVersion)>0) { reasons.Add("Application version exceeds the release maximum."); compatible=false; }
        if (t.DatabaseSchemaVersion is not null && r.MinimumSchemaVersion is not null && t.DatabaseSchemaVersion<r.MinimumSchemaVersion) { reasons.Add("Database schema is below the compatible minimum."); compatible=false; }
        if (t.DatabaseSchemaVersion is not null && r.MaximumSchemaVersion is not null && t.DatabaseSchemaVersion>r.MaximumSchemaVersion) { reasons.Add("Database schema exceeds the compatible maximum."); compatible=false; }
        if (r.TargetSchemaVersion is not null && t.DatabaseSchemaVersion is not null && r.TargetSchemaVersion<t.DatabaseSchemaVersion) { reasons.Add("Database schema cannot be downgraded by a release plan."); compatible=false; }
        var eligible = reasons.Count==0;
        return new PlatformDeploymentTarget { TenantId=t.TenantId,TenantCode=t.TenantCode,TenantName=t.TenantName,PlanName=t.PlanName,FromApplicationVersion=t.ApplicationVersion,ToApplicationVersion=r.VersionNumber,FromSchemaVersion=t.DatabaseSchemaVersion,ToSchemaVersion=r.TargetSchemaVersion??t.DatabaseSchemaVersion,CompatibilityStatus=compatible?"COMPATIBLE":"INCOMPATIBLE",EligibilityStatus=eligible?"ELIGIBLE":"INELIGIBLE",EligibilityReason=eligible?null:string.Join(" ",reasons),TargetStatus=eligible?"PLANNED":"EXCLUDED" };
    }
    private static int Compare(string a,string b)
    {
        if(!SemVer.IsMatch(a)||!SemVer.IsMatch(b)) return string.CompareOrdinal(a,b);
        static (int[] Core,string[]? Pre) Parse(string v){var withoutBuild=v.Split('+')[0];var parts=withoutBuild.Split('-',2);return(parts[0].Split('.').Select(int.Parse).ToArray(),parts.Length==2?parts[1].Split('.'):null);}
        var aa=Parse(a);var bb=Parse(b);
        for(var i=0;i<3;i++){var c=aa.Core[i].CompareTo(bb.Core[i]);if(c!=0)return c;}
        if(aa.Pre is null&&bb.Pre is null)return 0;if(aa.Pre is null)return 1;if(bb.Pre is null)return -1;
        for(var i=0;i<Math.Min(aa.Pre.Length,bb.Pre.Length);i++){
            var an=int.TryParse(aa.Pre[i],out var ai);var bn=int.TryParse(bb.Pre[i],out var bi);
            if(an&&bn){var c=ai.CompareTo(bi);if(c!=0)return c;}
            else if(an!=bn)return an?-1:1;
            else {var c=string.CompareOrdinal(aa.Pre[i],bb.Pre[i]);if(c!=0)return c;}
        }
        return aa.Pre.Length.CompareTo(bb.Pre.Length);
    }
}
