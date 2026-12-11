using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;

namespace ONEERP.ERP.API.Services;

public static class SaleEntryContextRules
{
    public static CounterAssignment? FindActiveAssignment(
        IEnumerable<CounterAssignment> assignments,
        SaleEntryContextValidateRequest request,
        DateTime utcNow)
        => assignments.FirstOrDefault(a =>
            a.AssignmentId == request.AssignmentId &&
            a.CounterId == request.CounterId &&
            a.OperatorId == request.OperatorId &&
            a.CompanyId == request.CompanyId &&
            a.StoreId == request.StoreId &&
            (!a.BranchId.HasValue || a.BranchId.Value == request.BranchId) &&
            a.IsActive && !a.IsDeleted &&
            (a.ValidFrom == null || a.ValidFrom <= utcNow) &&
            (a.ValidTo == null || a.ValidTo >= utcNow));

    public static bool SessionMatchesContext(POSSession session, SaleEntryContextValidateRequest request)
        => session.Status == 1 &&
            session.CompanyId == request.CompanyId &&
            session.BranchId == request.BranchId &&
            session.StoreId == request.StoreId &&
            session.CounterId == request.CounterId &&
            session.OperatorId == request.OperatorId &&
            session.CounterAssignmentId == request.AssignmentId;

    public static bool IsContextTokenValid(
        string? token,
        SaleEntryContextValidateRequest request,
        IDataProtector protector,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        try
        {
            var fields = protector.Unprotect(token).Split('|');
            if (fields.Length != 9) return false;
            var expected = new[]
            {
                request.CompanyId.ToString(CultureInfo.InvariantCulture),
                request.BranchId.ToString(CultureInfo.InvariantCulture),
                request.StoreId.ToString(CultureInfo.InvariantCulture),
                request.CounterId.ToString(CultureInfo.InvariantCulture),
                request.OperatorId.ToString(CultureInfo.InvariantCulture),
                request.PosSessionId.ToString(CultureInfo.InvariantCulture),
                request.AssignmentId.ToString(CultureInfo.InvariantCulture),
                (request.WarehouseId ?? 0).ToString(CultureInfo.InvariantCulture)
            };
            for (var i = 0; i < expected.Length; i++)
                if (!string.Equals(fields[i], expected[i], StringComparison.Ordinal)) return false;
            if (!long.TryParse(fields[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out var issuedAt)) return false;
            var ageSeconds = now.ToUnixTimeSeconds() - issuedAt;
            return ageSeconds >= 0 && ageSeconds <= 600;
        }
        catch
        {
            return false;
        }
    }

    public static bool HasCompletePosCheckoutContext(CreateSalesRequest request)
        => request.POSSessionId is > 0 && request.CounterId is > 0 && request.OperatorId is > 0 &&
            request.CounterAssignmentId is > 0 && request.ContextWarehouseId is > 0 &&
            request.StoreId is > 0 && request.WarehouseId == request.ContextWarehouseId &&
            !string.IsNullOrWhiteSpace(request.ContextToken);
}
