using Dapper;
using ONEERP.ERP.API.Models;

namespace ONEERP.ERP.API.Repositories;

public interface IStockRepository
{
    Task<(List<Stock> Items, int TotalCount)> GetPagedAsync(long companyId, int pageNumber, int pageSize, string search, long? warehouseId, long? productId);
    Task<(List<StockTransaction> Items, int TotalCount)> GetTransactionsAsync(long companyId, int pageNumber, int pageSize, long? productId, long? warehouseId);
    Task<Stock?> GetByKeyAsync(long companyId, long branchId, long warehouseId, long productId, long unitId);

    // Price Master: Get purchase products from stock (joined with product details)
    Task<(IEnumerable<Stock> Items, int TotalCount)> GetPriceMasterPurchaseProductsAsync(
        long companyId,
        long? branchId,
        long? warehouseId,
        string? search,
        long? categoryId,
        int pageNumber,
        int pageSize);
}

public class StockRepository : TenantRepositoryBase, IStockRepository
{
    public StockRepository(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<(List<Stock> Items, int TotalCount)> GetPagedAsync(long companyId, int pageNumber, int pageSize, string search, long? warehouseId, long? productId)
    {
        using var connection = OpenTenant();
        var sp = string.IsNullOrWhiteSpace(search) ? "%" : $"%{search}%";
        var offset = (pageNumber - 1) * pageSize;
        var total = await Sql.QuerySingleOrDefaultAsync<int>(connection,
            @"SELECT COUNT(*) FROM dbo.Stock s
              LEFT JOIN dbo.Products p ON p.Id = s.ProductId
              LEFT JOIN dbo.Warehouses w ON w.Id = s.WarehouseId
              WHERE s.CompanyId = @companyId AND (@warehouseId IS NULL OR s.WarehouseId = @warehouseId) AND (@productId IS NULL OR s.ProductId = @productId)
                AND (@search = '' OR p.ProductCode LIKE '%' + @search + '%' OR p.ProductName LIKE '%' + @search + '%' OR w.WarehouseName LIKE '%' + @search + '%')",
            new { companyId, warehouseId, productId, search = search ?? string.Empty });
        var items = await Sql.QueryAsync<Stock>(connection,
            @"SELECT * FROM (
                SELECT s.*, p.ProductCode, p.ProductName, p.ReorderLevel,
                       b.BranchName, w.WarehouseName, u.UnitName,
                       ROW_NUMBER() OVER (ORDER BY s.StockId DESC) AS _rn
                FROM dbo.Stock s
                LEFT JOIN dbo.Products p ON p.Id = s.ProductId
                LEFT JOIN dbo.Branches b ON b.Id = s.BranchId
                LEFT JOIN dbo.Warehouses w ON w.Id = s.WarehouseId
                LEFT JOIN dbo.Units u ON u.Id = s.UnitId
                WHERE s.CompanyId = @companyId AND (@warehouseId IS NULL OR s.WarehouseId = @warehouseId) AND (@productId IS NULL OR s.ProductId = @productId)
                  AND (@search = '' OR p.ProductCode LIKE '%' + @search + '%' OR p.ProductName LIKE '%' + @search + '%' OR w.WarehouseName LIKE '%' + @search + '%')
              ) t
              WHERE t._rn > @offset AND t._rn <= @offset + @pageSize",
            new { companyId, warehouseId, productId, search = search ?? string.Empty, offset, pageSize });
        return (items.ToList(), total);
    }

    public async Task<(List<StockTransaction> Items, int TotalCount)> GetTransactionsAsync(long companyId, int pageNumber, int pageSize, long? productId, long? warehouseId)
    {
        using var connection = OpenTenant();

        // Build WHERE clause
        var where = "WHERE st.CompanyId = @companyId";
        if (productId.HasValue) where += " AND st.ProductId = @productId";
        if (warehouseId.HasValue) where += " AND st.WarehouseId = @warehouseId";

        // Get total count
        var total = await Sql.QuerySingleOrDefaultAsync<int>(connection,
            $"SELECT COUNT(*) FROM dbo.StockTransaction st {where}",
            new { companyId, productId, warehouseId });

        // Calculate running balance using window function (chronological ASC)
        // Then paginate and return in DESC order for display
        var sql = $@"
            WITH OrderedTx AS (
                SELECT
                    st.StockTransactionId,
                    st.CompanyId, st.BranchId, st.WarehouseId, st.ProductId, st.UnitId,
                    c.CompanyName, b.BranchName, w.WarehouseName,
                    p.ProductCode, p.ProductName, u.UnitName,
                    st.TransactionType, st.ReferenceType, st.ReferenceId,
                    st.QuantityIn, st.QuantityOut, st.Rate, st.TransactionDate, st.Remarks, st.CreatedByUserID, st.CreatedAt,
                    -- Running balance: SUM(QuantityIn - QuantityOut) OVER (PARTITION BY key ORDER BY date, id)
                    SUM(st.QuantityIn - st.QuantityOut) OVER (
                        PARTITION BY st.CompanyId, st.BranchId, st.WarehouseId, st.ProductId, st.UnitId
                        ORDER BY st.TransactionDate, st.StockTransactionId
                        ROWS UNBOUNDED PRECEDING
                    ) AS RunningBalance
                FROM dbo.StockTransaction st
                LEFT JOIN dbo.Companies c ON c.Id = st.CompanyId
                LEFT JOIN dbo.Branches b ON b.Id = st.BranchId
                LEFT JOIN dbo.Warehouses w ON w.Id = st.WarehouseId
                LEFT JOIN dbo.Products p ON p.Id = st.ProductId
                LEFT JOIN dbo.Units u ON u.Id = st.UnitId
                {where}
            ),
            Paged AS (
                SELECT *
                FROM (
                    SELECT *, ROW_NUMBER() OVER (ORDER BY TransactionDate DESC, StockTransactionId DESC) AS _rn
                    FROM OrderedTx
                ) t
                WHERE t._rn > @offset AND t._rn <= @offset + @pageSize
            )
            SELECT
                StockTransactionId, CompanyId, BranchId, WarehouseId, ProductId, UnitId,
                CompanyName, BranchName, WarehouseName, ProductCode, ProductName, UnitName,
                TransactionType, ReferenceType, ReferenceId,
                QuantityIn, QuantityOut, Rate,
                RunningBalance AS BalanceQuantity,
                TransactionDate, Remarks, CreatedByUserID, CreatedAt
            FROM Paged
            ORDER BY TransactionDate DESC, StockTransactionId DESC;";

        var offset = (pageNumber - 1) * pageSize;
        var items = await Sql.QueryAsync<StockTransaction>(connection, sql,
            new { companyId, productId, warehouseId, offset, pageSize });

        return (items.ToList(), total);
    }

    public async Task<Stock?> GetByKeyAsync(long companyId, long branchId, long warehouseId, long productId, long unitId)
    {
        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<Stock>(connection,
            "SELECT * FROM dbo.Stock WHERE CompanyId=@companyId AND BranchId=@branchId AND WarehouseId=@warehouseId AND ProductId=@productId AND UnitId=@unitId",
            new { companyId, branchId, warehouseId, productId, unitId });
    }

    public async Task<(IEnumerable<Stock> Items, int TotalCount)> GetPriceMasterPurchaseProductsAsync(
        long companyId,
        long? branchId,
        long? warehouseId,
        string? search,
        long? categoryId,
        int pageNumber,
        int pageSize)
    {
        using var connection = OpenTenant();
        var offset = (pageNumber - 1) * pageSize;

        var whereClause = new List<string> { "s.CompanyId = @companyId" };
        var parameters = new DynamicParameters();
        parameters.Add("companyId", companyId);
        parameters.Add("offset", (pageNumber - 1) * pageSize);
        parameters.Add("pageSize", pageSize);

        if (branchId.HasValue && branchId.Value > 0)
        {
            whereClause.Add("s.BranchId = @branchId");
            parameters.Add("branchId", branchId.Value);
        }

        if (warehouseId.HasValue && warehouseId.Value > 0)
        {
            whereClause.Add("s.WarehouseId = @warehouseId");
            parameters.Add("warehouseId", warehouseId.Value);
        }

        if (categoryId.HasValue && categoryId.Value > 0)
        {
            whereClause.Add("p.CategoryId = @categoryId");
            parameters.Add("categoryId", categoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            whereClause.Add("(p.ProductName LIKE '%' + @search + '%' OR p.ProductCode LIKE '%' + @search + '%' OR p.SKU LIKE '%' + @search + '%' OR p.Barcode LIKE '%' + @search + '%')");
            parameters.Add("search", search);
        }

        var whereSql = string.Join(" AND ", whereClause);

        // Total count
        var countSql = $@"
            SELECT COUNT(1)
            FROM dbo.Stock s
            INNER JOIN dbo.Products p ON p.Id = s.ProductId
            WHERE {whereSql}";
        var total = await Sql.ExecuteScalarAsync<int>(connection, countSql, parameters);

        // Paged items with product details
        var sql = $@"
            SELECT
                s.StockId, s.CompanyId, s.BranchId, s.WarehouseId, s.ProductId, s.UnitId,
                s.Quantity, s.ReservedQuantity, s.AvailableQuantity, s.AverageCost, s.LastPurchaseRate, s.UpdatedAt,
                p.ProductCode, p.ProductName, p.CategoryId,
                u.UnitName
            FROM dbo.Stock s
            INNER JOIN dbo.Products p ON p.Id = s.ProductId
            LEFT JOIN dbo.ProductUnits u ON u.Id = s.UnitId
            WHERE {whereSql}
            ORDER BY s.StockId DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY";

        parameters.Add("offset", (pageNumber - 1) * pageSize);
        parameters.Add("pageSize", pageSize);

        var items = await Sql.QueryAsync<Stock>(connection, sql, parameters);

        return (items, total);
    }
}
