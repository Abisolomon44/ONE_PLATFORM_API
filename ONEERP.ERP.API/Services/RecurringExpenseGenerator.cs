using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using ONEERP.ERP.API.Controllers;

namespace ONEERP.ERP.API.Services;

/// <summary>Runs one company's due schedules in a serializable transaction.</summary>
public static class RecurringExpenseGenerator
{
    public static async Task<int> RunAsync(IDbConnection db, long companyId)
    {
        using var tx = db.BeginTransaction(IsolationLevel.Serializable);
        var due = (await db.QueryAsync<DueRecurringExpense>(
            "SELECT RecurringExpenseId,ExpenseCategoryId,Description,Payee,Amount,Frequency,NextRunDate,CreatedByUserId FROM dbo.RecurringExpense WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId=@companyId AND IsActive=1 AND NextRunDate<=CONVERT(date,SYSUTCDATETIME())", new { companyId }, tx)).ToList();
        var count = 0;
        foreach (var r in due)
        {
            var date = r.NextRunDate.Date;
            while (date <= DateTime.UtcNow.Date && count < 500)
            {
                if (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.RecurringExpenseRun WHERE RecurringExpenseId=@id AND DueDate=@date", new { id = r.RecurringExpenseId, date }, tx) == 0)
                {
                    var id = await db.ExecuteScalarAsync<long>(@"INSERT INTO dbo.Expense(CompanyId,ExpenseDate,ExpenseCategoryId,Description,Payee,Amount,CreatedByUserId)
OUTPUT INSERTED.ExpenseId VALUES(@companyId,@date,@categoryId,@description,@payee,@amount,@userId)", new { companyId, date, categoryId = r.ExpenseCategoryId, r.Description, r.Payee, r.Amount, userId = r.CreatedByUserId }, tx);
                    await db.ExecuteAsync("UPDATE dbo.Expense SET ExpenseNo=CONCAT('EXP-',RIGHT(CONCAT('00000000',ExpenseId),8)) WHERE ExpenseId=@id", new { id }, tx);
                    await db.ExecuteAsync("INSERT INTO dbo.RecurringExpenseRun(RecurringExpenseId,DueDate,ExpenseId) VALUES(@recurringId,@date,@id)", new { recurringId = r.RecurringExpenseId, date, id }, tx);
                    count++;
                }
                date = r.Frequency == "WEEKLY" ? date.AddDays(7) : date.AddMonths(1);
            }
            await db.ExecuteAsync("UPDATE dbo.RecurringExpense SET NextRunDate=@date WHERE CompanyId=@companyId AND RecurringExpenseId=@id", new { date, companyId, id = r.RecurringExpenseId }, tx);
        }
        tx.Commit();
        return count;
    }
}

/// <summary>Generates due expenses hourly for active tenants, including when no UI is open.</summary>
public sealed class RecurringExpenseWorker : BackgroundService
{
    private readonly IPlatformDbConnectionFactory _platform;
    private readonly ILogger<RecurringExpenseWorker> _log;
    public RecurringExpenseWorker(IPlatformDbConnectionFactory platform, ILogger<RecurringExpenseWorker> log)
    {
        _platform = platform; _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Startup pass catches up schedules missed while the API was offline.
        await RunOnceAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken)) await RunOnceAsync(stoppingToken);
    }

    private async Task RunOnceAsync(CancellationToken token)
    {
        try
        {
            using var platform = _platform.CreatePlatformConnection();
            var tenants = await platform.QueryAsync<TenantConnection>(@"SELECT t.TenantCode,tc.ConnectionString FROM dbo.Tenants t
JOIN dbo.TenantConnections tc ON tc.TenantId=t.TenantId AND tc.IsActive=1
WHERE t.IsDeleted=0 AND t.Status='Active'");
            foreach (var tenant in tenants)
            {
                if (token.IsCancellationRequested) return;
                try
                {
                    using var db = new SqlConnection(tenant.ConnectionString);
                    await db.OpenAsync(token);
                    if (await db.ExecuteScalarAsync<int>("SELECT CASE WHEN OBJECT_ID('dbo.RecurringExpense','U') IS NULL OR OBJECT_ID('dbo.RecurringExpenseRun','U') IS NULL THEN 0 ELSE 1 END") == 0) continue;
                    var companies = await db.QueryAsync<long>("SELECT DISTINCT CompanyId FROM dbo.RecurringExpense WHERE IsActive=1 AND NextRunDate<=CONVERT(date,SYSUTCDATETIME())");
                    foreach (var companyId in companies)
                    {
                        if (token.IsCancellationRequested) return;
                        var generated = await RecurringExpenseGenerator.RunAsync(db, companyId);
                        if (generated > 0) _log.LogInformation("Generated {Count} recurring expenses for tenant {Tenant} company {Company}", generated, tenant.TenantCode, companyId);
                    }
                }
                catch (Exception ex) { _log.LogWarning(ex, "Recurring expense generation failed for tenant {Tenant}", tenant.TenantCode); }
            }
        }
        catch (Exception ex) { _log.LogWarning(ex, "Recurring expense generation could not query tenants"); }
    }

    private sealed class TenantConnection
    {
        public string TenantCode { get; set; } = "";
        public string ConnectionString { get; set; } = "";
    }
}
