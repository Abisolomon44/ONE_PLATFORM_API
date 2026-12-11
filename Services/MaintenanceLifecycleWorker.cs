using Dapper;
using ONEERP.Platform.API.Data;

namespace ONEERP.Platform.API.Services;

/// <summary>Promotes scheduled maintenance windows in real time using UTC instants.</summary>
public sealed class MaintenanceLifecycleWorker(
    IDbConnectionFactory connections,
    ILogger<MaintenanceLifecycleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await TickAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex) { logger.LogError(ex, "Maintenance lifecycle tick failed."); }
        }
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        using var db = connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();

        await db.ExecuteAsync(new CommandDefinition(@"
            UPDATE dbo.MaintenanceWindows
            SET Status = 'InProgress'
            WHERE Status = 'Scheduled' AND StartsAt <= SYSUTCDATETIME()
              AND (EndsAt IS NULL OR EndsAt > SYSUTCDATETIME());", transaction: tx, cancellationToken: cancellationToken));

        await db.ExecuteAsync(new CommandDefinition(@"
            UPDATE dbo.MaintenanceWindows
            SET Status = 'Expired'
            WHERE Status IN ('Scheduled','InProgress','Active')
              AND EndsAt IS NOT NULL AND EndsAt <= SYSUTCDATETIME();", transaction: tx, cancellationToken: cancellationToken));

        await db.ExecuteAsync(new CommandDefinition(@"
            UPDATE dbo.Settings
            SET SettingValue = CASE WHEN EXISTS (
                SELECT 1 FROM dbo.MaintenanceWindows
                WHERE TenantId IS NULL AND Status = 'InProgress'
                  AND StartsAt <= SYSUTCDATETIME()
                  AND (EndsAt IS NULL OR EndsAt > SYSUTCDATETIME())
            ) OR EXISTS (
                SELECT 1 FROM dbo.Settings
                WHERE SettingKey = 'General.MaintenanceModeOverride' AND SettingValue = 'true'
            ) THEN 'true' ELSE 'false' END,
            UpdatedBy = 'system', UpdatedDate = SYSUTCDATETIME()
            WHERE SettingKey = 'General.MaintenanceMode';
            IF @@ROWCOUNT = 0
                INSERT dbo.Settings(SettingKey, SettingValue, [Description], UpdatedBy, UpdatedDate)
                VALUES ('General.MaintenanceMode', CASE WHEN EXISTS (SELECT 1 FROM dbo.MaintenanceWindows WHERE TenantId IS NULL AND Status = 'InProgress' AND StartsAt <= SYSUTCDATETIME() AND (EndsAt IS NULL OR EndsAt > SYSUTCDATETIME())) OR EXISTS (SELECT 1 FROM dbo.Settings WHERE SettingKey = 'General.MaintenanceModeOverride' AND SettingValue = 'true') THEN 'true' ELSE 'false' END, 'Platform maintenance mode', 'system', SYSUTCDATETIME());", transaction: tx, cancellationToken: cancellationToken));

        tx.Commit();
    }
}
