namespace ONEERP.ERP.API.DTOs;

public record CreateProductVariantRequest(long ProductId, string VariantCode, string VariantName, string? SKU = null);
public record UpdateProductVariantRequest(long ProductId, string VariantCode, string VariantName, string? SKU, bool IsActive);
public record CreateProductModelRequest(long? ProductId, string ModelCode, string ModelName, string? Description = null);
public record UpdateProductModelRequest(long? ProductId, string ModelCode, string ModelName, string? Description, bool IsActive);
public record CreateProductSpecificationRequest(long? ProductId, long? VariantId, string SpecificationName, string SpecificationValue);
public record UpdateProductSpecificationRequest(long? ProductId, long? VariantId, string SpecificationName, string SpecificationValue, bool IsActive);
public record CreateProductUnitMappingRequest(long ProductId, long UnitId, decimal ConversionFactor = 1, bool IsDefault = false);
public record UpdateProductUnitMappingRequest(long ProductId, long UnitId, decimal ConversionFactor, bool IsDefault, bool IsActive);
public record CreateProductSerialRequest(long ProductId, string SerialNumber, string? IMEI = null, string Status = "AVAILABLE", long? BranchId = null, long? WarehouseId = null);
public record UpdateProductSerialRequest(long ProductId, string SerialNumber, string? IMEI, string Status, long? BranchId, long? WarehouseId);
public record CreateProductBatchRequest(long ProductId, string BatchNumber, DateTime? ManufactureDate, DateTime? ExpiryDate, decimal Quantity = 0, string Status = "ACTIVE");
public record UpdateProductBatchRequest(long ProductId, string BatchNumber, DateTime? ManufactureDate, DateTime? ExpiryDate, decimal Quantity, string Status);
public record CreateProductWarrantyRequest(long? ProductId, long? SerialNumberId, string WarrantyCode, int WarrantyMonths, DateTime StartDate, DateTime EndDate, string? Terms = null, string Status = "ACTIVE");
public record UpdateProductWarrantyRequest(long? ProductId, long? SerialNumberId, string WarrantyCode, int WarrantyMonths, DateTime StartDate, DateTime EndDate, string? Terms, string Status);
