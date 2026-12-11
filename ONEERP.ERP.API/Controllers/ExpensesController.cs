using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.Repositories;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Models;
using System.Data;

namespace ONEERP.ERP.API.Controllers;

public record ExpenseCategoryInput(string Code, string Name, string? Description, bool IsActive = true);
public record ExpenseInput(DateTime ExpenseDate, long ExpenseCategoryId, string Description, string? Payee, decimal Amount, long? PaymentMethodId, string? ReferenceNo);
public record ExpenseDecision(string Action, string? Comment);
public record ExpensePaymentInput(long PaymentMethodId, string? ReferenceNo);
public record PettyCashAccountInput(string Name);
public record PettyCashMovementInput(long PettyCashAccountId, string Direction, decimal Amount, long? ExpenseId, string? Notes);
public record RecurringExpenseInput(long ExpenseCategoryId, string Description, string? Payee, decimal Amount, string Frequency, DateTime NextRunDate, bool IsActive = true);
public sealed class ExpenseApprovalState { public decimal Amount { get; set; } public string Status { get; set; } = ""; }
public sealed class DueRecurringExpense
{
    public long RecurringExpenseId { get; set; }
    public long ExpenseCategoryId { get; set; }
    public string Description { get; set; } = "";
    public string? Payee { get; set; }
    public decimal Amount { get; set; }
    public string Frequency { get; set; } = "";
    public DateTime NextRunDate { get; set; }
    public long CreatedByUserId { get; set; }
}

[Authorize]
[Route("api/expenses")]
public class ExpensesController : BaseController
{
    private readonly TenantAccessor _tenant;
    private readonly ICurrentUser _user;
    public ExpensesController(TenantAccessor tenant, ICurrentUser user) { _tenant = tenant; _user = user; }
    private IDbConnection Db() => _tenant.OpenTenantConnection();
    private object Scope => new { companyId = _user.CompanyId };

    [HttpGet("payment-methods")]
    [Permission("expenses.view")]
    public async Task<IActionResult> PaymentMethods()
    {
        using var db = Db();
        var rows = await db.QueryAsync("SELECT PaymentMethodId,Name FROM dbo.PaymentMethod WHERE IsActive=1 ORDER BY DisplayOrder,Name");
        return Ok(ApiResponse<object>.Ok(rows));
    }

    [HttpGet("categories")]
    [Permission("expenses.view")]
    public async Task<IActionResult> Categories([FromQuery] bool includeInactive = false)
    {
        using var db = Db();
        var rows = await db.QueryAsync("SELECT ExpenseCategoryId,Code,Name,Description,IsActive FROM dbo.ExpenseCategory WHERE CompanyId=@companyId AND (@includeInactive=1 OR IsActive=1) ORDER BY Name", new { companyId = _user.CompanyId, includeInactive });
        return Ok(ApiResponse<object>.Ok(rows));
    }

    [HttpPost("categories")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> CreateCategory(ExpenseCategoryInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Code) || input.Code.Length > 30 || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 120 || input.Description?.Length > 300)
            return BadRequest(ApiResponse.Fail("Code and name are required (maximum 30 and 120 characters)."));
        using var db = Db();
        if (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.ExpenseCategory WHERE CompanyId=@companyId AND Code=@code", new { companyId = _user.CompanyId, code = input.Code.Trim() }) > 0)
            return BadRequest(ApiResponse.Fail("Category code already exists."));
        var id = await db.ExecuteScalarAsync<long>("INSERT INTO dbo.ExpenseCategory(CompanyId,Code,Name,Description,IsActive) OUTPUT INSERTED.ExpenseCategoryId VALUES(@companyId,@code,@name,@description,@isActive)", new { companyId = _user.CompanyId, code = input.Code.Trim(), name = input.Name.Trim(), input.Description, input.IsActive });
        return Ok(ApiResponse<object>.Ok(new { expenseCategoryId = id }));
    }

    [HttpPut("categories/{id:long}")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> UpdateCategory(long id, ExpenseCategoryInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Code) || input.Code.Length > 30 || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 120 || input.Description?.Length > 300)
            return BadRequest(ApiResponse.Fail("Code and name are required (maximum 30 and 120 characters)."));
        using var db = Db();
        if (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.ExpenseCategory WHERE CompanyId=@companyId AND Code=@code AND ExpenseCategoryId<>@id", new { companyId = _user.CompanyId, id, code = input.Code.Trim() }) > 0)
            return BadRequest(ApiResponse.Fail("Category code already exists."));
        var changed = await db.ExecuteAsync("UPDATE dbo.ExpenseCategory SET Code=@code,Name=@name,Description=@description,IsActive=@isActive WHERE CompanyId=@companyId AND ExpenseCategoryId=@id", new { companyId = _user.CompanyId, id, code = input.Code.Trim(), name = input.Name.Trim(), input.Description, input.IsActive });
        return changed == 0 ? NotFound() : Ok(ApiResponse.Ok("Category updated"));
    }

    [HttpDelete("categories/{id:long}")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> DeleteCategory(long id)
    {
        using var db = Db();
        var changed = await db.ExecuteAsync("UPDATE dbo.ExpenseCategory SET IsActive=0 WHERE CompanyId=@companyId AND ExpenseCategoryId=@id", new { companyId = _user.CompanyId, id });
        return changed == 0 ? NotFound() : Ok(ApiResponse.Ok("Category deactivated"));
    }

    [HttpGet]
    [Permission("expenses.view")]
    public async Task<IActionResult> List([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string? status = null, [FromQuery] long? categoryId = null, [FromQuery] string? search = null, [FromQuery] int page = 1, [FromQuery] int size = 25)
    {
        if (from > to) return BadRequest(ApiResponse.Fail("From date must be before To date."));
        using var db = Db();
        page = Math.Max(page, 1); size = Math.Clamp(size, 1, 100);
        const string where = @"FROM dbo.Expense e JOIN dbo.ExpenseCategory c ON c.ExpenseCategoryId=e.ExpenseCategoryId
WHERE e.CompanyId=@companyId AND (@from IS NULL OR e.ExpenseDate>=@from) AND (@to IS NULL OR e.ExpenseDate<=@to)
AND (@status IS NULL OR e.Status=@status) AND (@categoryId IS NULL OR e.ExpenseCategoryId=@categoryId)
AND (@search IS NULL OR e.ExpenseNo LIKE @term OR e.Description LIKE @term OR e.Payee LIKE @term)";
        var args = new { companyId = _user.CompanyId, from, to, status, categoryId, search, term = $"%{search?.Trim()}%", offset = (page - 1) * size, size };
        var total = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) " + where, args);
        var rows = await db.QueryAsync(@"SELECT e.*, c.Name CategoryName FROM dbo.Expense e
JOIN dbo.ExpenseCategory c ON c.ExpenseCategoryId=e.ExpenseCategoryId
WHERE e.CompanyId=@companyId AND (@from IS NULL OR e.ExpenseDate>=@from) AND (@to IS NULL OR e.ExpenseDate<=@to)
AND (@status IS NULL OR e.Status=@status) AND (@categoryId IS NULL OR e.ExpenseCategoryId=@categoryId)
AND (@search IS NULL OR e.ExpenseNo LIKE @term OR e.Description LIKE @term OR e.Payee LIKE @term)
ORDER BY e.ExpenseDate DESC,e.ExpenseId DESC OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY", args);
        return Ok(ApiResponse<object>.Ok(new { items = rows, totalCount = total, page, size }));
    }

    [HttpGet("{id:long}")]
    [Permission("expenses.view")]
    public async Task<IActionResult> Get(long id)
    {
        using var db = Db();
        var row = await db.QuerySingleOrDefaultAsync("SELECT e.*,c.Name CategoryName FROM dbo.Expense e JOIN dbo.ExpenseCategory c ON c.ExpenseCategoryId=e.ExpenseCategoryId WHERE e.CompanyId=@companyId AND e.ExpenseId=@id", new { companyId = _user.CompanyId, id });
        return row == null ? NotFound() : Ok(ApiResponse<object>.Ok(row));
    }

    [HttpPost]
    [Permission("expenses.create")]
    public async Task<IActionResult> Create(ExpenseInput input)
    {
        var error = ValidateExpense(input);
        if (error != null) return BadRequest(ApiResponse.Fail(error));
        using var db = Db(); using var tx = db.BeginTransaction();
        if (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.ExpenseCategory WHERE CompanyId=@companyId AND ExpenseCategoryId=@id AND IsActive=1", new { companyId = _user.CompanyId, id = input.ExpenseCategoryId }, tx) == 0)
            return BadRequest(ApiResponse.Fail("Select an active expense category."));
        var id = await db.ExecuteScalarAsync<long>(@"INSERT INTO dbo.Expense(CompanyId,ExpenseDate,ExpenseCategoryId,Description,Payee,Amount,PaymentMethodId,ReferenceNo,CreatedByUserId)
OUTPUT INSERTED.ExpenseId VALUES(@companyId,@expenseDate,@expenseCategoryId,@description,@payee,@amount,@paymentMethodId,@referenceNo,@userId)", Params(input), tx);
        await db.ExecuteAsync("UPDATE dbo.Expense SET ExpenseNo=CONCAT('EXP-',RIGHT(CONCAT('00000000',ExpenseId),8)) WHERE ExpenseId=@id", new { id }, tx);
        tx.Commit(); return Ok(ApiResponse<object>.Ok(new { expenseId = id }));
    }

    [HttpPut("{id:long}")]
    [Permission("expenses.edit")]
    public async Task<IActionResult> Update(long id, ExpenseInput input)
    {
        var error = ValidateExpense(input); if (error != null) return BadRequest(ApiResponse.Fail(error));
        using var db = Db();
        var changed = await db.ExecuteAsync(@"UPDATE e SET ExpenseDate=@expenseDate,ExpenseCategoryId=@expenseCategoryId,Description=@description,Payee=@payee,Amount=@amount,
PaymentMethodId=@paymentMethodId,ReferenceNo=@referenceNo,UpdatedAt=SYSUTCDATETIME() FROM dbo.Expense e
WHERE e.CompanyId=@companyId AND e.ExpenseId=@id AND e.Status IN ('DRAFT','REJECTED')
AND EXISTS(SELECT 1 FROM dbo.ExpenseCategory c WHERE c.CompanyId=@companyId AND c.ExpenseCategoryId=@expenseCategoryId AND c.IsActive=1)", Params(input, id));
        return changed == 0 ? BadRequest(ApiResponse.Fail("Only draft or rejected expenses can be edited, and category must be active.")) : Ok(ApiResponse.Ok("Expense updated"));
    }

    [HttpPost("{id:long}/submit")]
    [Permission("expenses.create")]
    public async Task<IActionResult> Submit(long id)
    {
        using var db = Db(); using var tx = db.BeginTransaction();
        var changed = await db.ExecuteAsync("UPDATE dbo.Expense SET Status='SUBMITTED',SubmittedAt=SYSUTCDATETIME() WHERE CompanyId=@companyId AND ExpenseId=@id AND Status IN ('DRAFT','REJECTED')", new { companyId = _user.CompanyId, id }, tx);
        if (changed == 0) return BadRequest(ApiResponse.Fail("Only draft or rejected expenses can be submitted."));
        await db.ExecuteAsync("INSERT INTO dbo.ExpenseApprovalHistory(ExpenseId,CompanyId,Action,ActionByUserId) VALUES(@id,@companyId,'SUBMIT',@userId)", new { id, companyId = _user.CompanyId, userId = _user.UserId }, tx);
        tx.Commit(); return Ok(ApiResponse.Ok("Expense submitted"));
    }

    [HttpPost("{id:long}/decision")]
    [Permission("expenses.approve")]
    public async Task<IActionResult> Decide(long id, ExpenseDecision input)
    {
        var action = input.Action?.ToUpperInvariant();
        if (action is not ("APPROVE" or "REJECT") || (action == "REJECT" && string.IsNullOrWhiteSpace(input.Comment)))
            return BadRequest(ApiResponse.Fail("Choose approve or reject; rejection needs a comment."));
        using var db = Db(); using var tx = db.BeginTransaction();
        var changed = await db.ExecuteAsync(@"UPDATE dbo.Expense SET Status=@status,ApprovedAt=CASE WHEN @status='APPROVED' THEN SYSUTCDATETIME() ELSE NULL END
WHERE CompanyId=@companyId AND ExpenseId=@id AND Status='SUBMITTED' AND CreatedByUserId<>@userId", new { companyId = _user.CompanyId, id, userId = _user.UserId, status = action == "APPROVE" ? "APPROVED" : "REJECTED" }, tx);
        if (changed == 0) return BadRequest(ApiResponse.Fail("Expense is not pending, or self-approval is not allowed."));
        await db.ExecuteAsync("INSERT INTO dbo.ExpenseApprovalHistory(ExpenseId,CompanyId,Action,Comment,ActionByUserId) VALUES(@id,@companyId,@action,@comment,@userId)", new { id, companyId = _user.CompanyId, action, input.Comment, userId = _user.UserId }, tx);
        tx.Commit(); return Ok(ApiResponse.Ok("Decision recorded"));
    }

    [HttpGet("{id:long}/history")]
    [Permission("expenses.view")]
    public async Task<IActionResult> History(long id)
    {
        using var db = Db();
        var rows = await db.QueryAsync("SELECT h.* FROM dbo.ExpenseApprovalHistory h JOIN dbo.Expense e ON e.ExpenseId=h.ExpenseId AND e.CompanyId=h.CompanyId WHERE h.CompanyId=@companyId AND h.ExpenseId=@id ORDER BY h.ActionAt", new { companyId = _user.CompanyId, id });
        return Ok(ApiResponse<object>.Ok(rows));
    }

    [HttpPost("{id:long}/record-payment")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> RecordPayment(long id, ExpensePaymentInput input)
    {
        if (input.PaymentMethodId <= 0) return BadRequest(ApiResponse.Fail("Select a payment method."));
        using var db = Db(); using var tx = db.BeginTransaction();
        var method = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.PaymentMethod WHERE PaymentMethodId=@methodId AND IsActive=1", new { methodId = input.PaymentMethodId }, tx);
        if (method == 0) return BadRequest(ApiResponse.Fail("Payment method is inactive or missing."));
        var changed = await db.ExecuteAsync(@"UPDATE dbo.Expense SET Status='PAID',PaymentMethodId=@methodId,ReferenceNo=@referenceNo,UpdatedAt=SYSUTCDATETIME()
WHERE CompanyId=@companyId AND ExpenseId=@id AND Status='APPROVED'", new { companyId = _user.CompanyId, id, methodId = input.PaymentMethodId, referenceNo = input.ReferenceNo?.Trim() }, tx);
        if (changed == 0) return BadRequest(ApiResponse.Fail("Only approved expenses can be recorded as paid."));
        await db.ExecuteAsync("INSERT INTO dbo.ExpenseApprovalHistory(ExpenseId,CompanyId,Action,Comment,ActionByUserId) VALUES(@id,@companyId,'PAID',@comment,@userId)", new { id, companyId = _user.CompanyId, comment = input.ReferenceNo?.Trim(), userId = _user.UserId }, tx);
        tx.Commit(); return Ok(ApiResponse.Ok("External payment recorded"));
    }

    [HttpGet("dashboard")]
    [Permission("expenses.view")]
    public async Task<IActionResult> Dashboard([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        using var db = Db();
        var summary = await db.QuerySingleAsync(@"SELECT COUNT(*) TotalCount, COALESCE(SUM(CASE WHEN Status IN ('APPROVED','PAID') THEN Amount ELSE 0 END),0) ApprovedTotal,
SUM(CASE WHEN Status='SUBMITTED' THEN 1 ELSE 0 END) PendingCount, COALESCE(SUM(CASE WHEN Status='SUBMITTED' THEN Amount ELSE 0 END),0) PendingTotal
FROM dbo.Expense WHERE CompanyId=@companyId AND (@from IS NULL OR ExpenseDate>=@from) AND (@to IS NULL OR ExpenseDate<=@to)", new { companyId = _user.CompanyId, from, to });
        return Ok(ApiResponse<object>.Ok(summary));
    }

    [HttpGet("reports")]
    [Permission("expenses.view")]
    public async Task<IActionResult> Reports([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        if (from > to) return BadRequest(ApiResponse.Fail("From date must be before To date."));
        using var db = Db();
        var rows = await db.QueryAsync(@"SELECT c.Name CategoryName,e.Status,COUNT(*) ExpenseCount,SUM(e.Amount) TotalAmount
FROM dbo.Expense e JOIN dbo.ExpenseCategory c ON c.ExpenseCategoryId=e.ExpenseCategoryId
WHERE e.CompanyId=@companyId AND (@from IS NULL OR e.ExpenseDate>=@from) AND (@to IS NULL OR e.ExpenseDate<=@to)
GROUP BY c.Name,e.Status ORDER BY c.Name,e.Status", new { companyId = _user.CompanyId, from, to });
        return Ok(ApiResponse<object>.Ok(rows));
    }

    [HttpGet("petty-cash/accounts")]
    [Permission("expenses.view")]
    public async Task<IActionResult> PettyAccounts()
    {
        using var db = Db();
        var rows = await db.QueryAsync(@"SELECT a.PettyCashAccountId,a.Name,a.IsActive,
COALESCE(SUM(CASE WHEN t.Direction='IN' THEN t.Amount WHEN t.Direction='OUT' THEN -t.Amount ELSE 0 END),0) Balance
FROM dbo.PettyCashAccount a LEFT JOIN dbo.PettyCashTransaction t ON t.PettyCashAccountId=a.PettyCashAccountId AND t.CompanyId=a.CompanyId
WHERE a.CompanyId=@companyId GROUP BY a.PettyCashAccountId,a.Name,a.IsActive ORDER BY a.Name", Scope);
        return Ok(ApiResponse<object>.Ok(rows));
    }

    [HttpPost("petty-cash/accounts")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> CreatePettyAccount(PettyCashAccountInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 120) return BadRequest(ApiResponse.Fail("Account name is required."));
        using var db = Db();
        var id = await db.ExecuteScalarAsync<long>("INSERT INTO dbo.PettyCashAccount(CompanyId,Name) OUTPUT INSERTED.PettyCashAccountId VALUES(@companyId,@name)", new { companyId = _user.CompanyId, name = input.Name.Trim() });
        return Ok(ApiResponse<object>.Ok(new { pettyCashAccountId = id }));
    }

    [HttpGet("petty-cash/transactions")]
    [Permission("expenses.view")]
    public async Task<IActionResult> PettyTransactions([FromQuery] long? accountId = null)
    {
        using var db = Db();
        var rows = await db.QueryAsync("SELECT TOP (500) t.*,a.Name AccountName,e.ExpenseNo FROM dbo.PettyCashTransaction t JOIN dbo.PettyCashAccount a ON a.PettyCashAccountId=t.PettyCashAccountId LEFT JOIN dbo.Expense e ON e.ExpenseId=t.ExpenseId WHERE t.CompanyId=@companyId AND (@accountId IS NULL OR t.PettyCashAccountId=@accountId) ORDER BY t.PettyCashTransactionId DESC", new { companyId = _user.CompanyId, accountId });
        return Ok(ApiResponse<object>.Ok(rows));
    }

    [HttpPost("petty-cash/transactions")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> PettyMovement(PettyCashMovementInput input)
    {
        if (input.Amount <= 0 || input.Direction is not ("IN" or "OUT") || (input.Direction == "OUT" && input.ExpenseId == null) || (input.Direction == "IN" && input.ExpenseId != null))
            return BadRequest(ApiResponse.Fail("Funding needs IN; spending needs OUT and an approved expense."));
        using var db = Db(); using var tx = db.BeginTransaction(IsolationLevel.Serializable);
        var balance = await db.ExecuteScalarAsync<decimal?>(@"SELECT SUM(CASE WHEN Direction='IN' THEN Amount ELSE -Amount END) FROM dbo.PettyCashTransaction WITH (UPDLOCK,HOLDLOCK)
WHERE CompanyId=@companyId AND PettyCashAccountId=@accountId", new { companyId = _user.CompanyId, accountId = input.PettyCashAccountId }, tx) ?? 0;
        var account = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.PettyCashAccount WHERE CompanyId=@companyId AND PettyCashAccountId=@accountId AND IsActive=1", new { companyId = _user.CompanyId, accountId = input.PettyCashAccountId }, tx);
        if (account == 0 || (input.Direction == "OUT" && balance < input.Amount)) return BadRequest(ApiResponse.Fail("Account missing or petty cash balance is insufficient."));
        if (input.ExpenseId != null)
        {
            var expense = await db.QuerySingleOrDefaultAsync<ExpenseApprovalState>("SELECT Amount,Status FROM dbo.Expense WHERE CompanyId=@companyId AND ExpenseId=@expenseId", new { companyId = _user.CompanyId, expenseId = input.ExpenseId }, tx);
            if (expense?.Status != "APPROVED" || expense.Amount != input.Amount) return BadRequest(ApiResponse.Fail("Select an approved expense with the same amount."));
        }
        await db.ExecuteAsync("INSERT INTO dbo.PettyCashTransaction(CompanyId,PettyCashAccountId,ExpenseId,Direction,Amount,Notes,CreatedByUserId) VALUES(@companyId,@pettyCashAccountId,@expenseId,@direction,@amount,@notes,@userId)", new { companyId = _user.CompanyId, input.PettyCashAccountId, input.ExpenseId, input.Direction, input.Amount, input.Notes, userId = _user.UserId }, tx);
        if (input.ExpenseId != null)
        {
            await db.ExecuteAsync("UPDATE dbo.Expense SET Status='PAID',UpdatedAt=SYSUTCDATETIME() WHERE CompanyId=@companyId AND ExpenseId=@expenseId AND Status='APPROVED'", new { companyId = _user.CompanyId, expenseId = input.ExpenseId }, tx);
            await db.ExecuteAsync("INSERT INTO dbo.ExpenseApprovalHistory(ExpenseId,CompanyId,Action,Comment,ActionByUserId) VALUES(@expenseId,@companyId,'PAID',@comment,@userId)", new { expenseId = input.ExpenseId, companyId = _user.CompanyId, comment = $"Petty cash account #{input.PettyCashAccountId}", userId = _user.UserId }, tx);
        }
        tx.Commit(); return Ok(ApiResponse.Ok("Petty cash movement recorded"));
    }

    [HttpGet("recurring")]
    [Permission("expenses.view")]
    public async Task<IActionResult> Recurring()
    {
        using var db = Db();
        var rows = await db.QueryAsync("SELECT r.*,c.Name CategoryName FROM dbo.RecurringExpense r JOIN dbo.ExpenseCategory c ON c.ExpenseCategoryId=r.ExpenseCategoryId WHERE r.CompanyId=@companyId ORDER BY r.NextRunDate", Scope);
        return Ok(ApiResponse<object>.Ok(rows));
    }

    [HttpPost("recurring")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> CreateRecurring(RecurringExpenseInput input)
    {
        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount || string.IsNullOrWhiteSpace(input.Description) || input.Description.Length > 500 || input.Payee?.Length > 200 || input.Frequency is not ("WEEKLY" or "MONTHLY") || input.NextRunDate.Year < 2000) return BadRequest(ApiResponse.Fail("Enter valid amount, description, frequency and next run date."));
        using var db = Db();
        var id = await db.ExecuteScalarAsync<long>(@"INSERT INTO dbo.RecurringExpense(CompanyId,ExpenseCategoryId,Description,Payee,Amount,Frequency,NextRunDate,IsActive,CreatedByUserId)
OUTPUT INSERTED.RecurringExpenseId SELECT @companyId,@expenseCategoryId,@description,@payee,@amount,@frequency,@nextRunDate,@isActive,@userId
WHERE EXISTS(SELECT 1 FROM dbo.ExpenseCategory WHERE CompanyId=@companyId AND ExpenseCategoryId=@expenseCategoryId AND IsActive=1)", new { companyId = _user.CompanyId, input.ExpenseCategoryId, input.Description, input.Payee, input.Amount, input.Frequency, input.NextRunDate, input.IsActive, userId = _user.UserId });
        return id == 0 ? BadRequest(ApiResponse.Fail("Select an active category.")) : Ok(ApiResponse<object>.Ok(new { recurringExpenseId = id }));
    }

    [HttpPut("recurring/{id:long}")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> UpdateRecurring(long id, RecurringExpenseInput input)
    {
        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount || string.IsNullOrWhiteSpace(input.Description) || input.Description.Length > 500 || input.Payee?.Length > 200 || input.Frequency is not ("WEEKLY" or "MONTHLY") || input.NextRunDate.Year < 2000) return BadRequest(ApiResponse.Fail("Invalid recurring expense."));
        using var db = Db();
        var changed = await db.ExecuteAsync(@"UPDATE dbo.RecurringExpense SET ExpenseCategoryId=@expenseCategoryId,Description=@description,Payee=@payee,Amount=@amount,Frequency=@frequency,NextRunDate=@nextRunDate,IsActive=@isActive
WHERE CompanyId=@companyId AND RecurringExpenseId=@id AND EXISTS(SELECT 1 FROM dbo.ExpenseCategory WHERE CompanyId=@companyId AND ExpenseCategoryId=@expenseCategoryId AND IsActive=1)", new { companyId = _user.CompanyId, id, input.ExpenseCategoryId, input.Description, input.Payee, input.Amount, input.Frequency, input.NextRunDate, input.IsActive });
        return changed == 0 ? NotFound() : Ok(ApiResponse.Ok("Schedule updated"));
    }

    [HttpPost("recurring/run")]
    [Permission("expenses.manage")]
    public async Task<IActionResult> GenerateDue()
    {
        using var db = Db();
        var count = await RecurringExpenseGenerator.RunAsync(db, _user.CompanyId);
        return Ok(ApiResponse<object>.Ok(new { generated = count }));
    }

    private string? ValidateExpense(ExpenseInput x) => x.Amount <= 0 || decimal.Round(x.Amount, 2) != x.Amount ? "Amount must be greater than zero with at most two decimal places." :
        x.ExpenseCategoryId <= 0 ? "Category is required." :
        string.IsNullOrWhiteSpace(x.Description) || x.Description.Length > 500 ? "Description is required (maximum 500 characters)." :
        x.Payee?.Length > 200 || x.ReferenceNo?.Length > 100 ? "Payee or reference is too long." :
        x.ExpenseDate == default ? "Expense date is required." : null;
    private object Params(ExpenseInput x, long id = 0) => new { companyId = _user.CompanyId, userId = _user.UserId, id,
        expenseDate = x.ExpenseDate.Date, expenseCategoryId = x.ExpenseCategoryId, description = x.Description.Trim(),
        payee = x.Payee?.Trim(), amount = x.Amount, paymentMethodId = x.PaymentMethodId, referenceNo = x.ReferenceNo?.Trim() };
}
