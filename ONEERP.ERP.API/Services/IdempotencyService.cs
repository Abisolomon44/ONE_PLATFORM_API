using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Services;

public interface IIdempotencyService
{
    Task<IdempotencyExecutionResult> ExecuteCreateAsync(
        long companyId,
        string endpoint,
        string? idempotencyKey,
        string requestHash,
        Func<IDbConnection, IDbTransaction, Task<IdempotencyResponse>> execute);
}

public sealed record IdempotencyResponse(
    long ReferenceId,
    string ResourceType,
    int StatusCode,
    string ContentType,
    string Body);

public static class IdempotencyResponseSnapshot
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web)
    {
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase
    };

    public static IdempotencyResponse Success<T>(long referenceId, string resourceType, ApiResponse<T> body)
        => new(referenceId, resourceType, StatusCodes.Status200OK, "application/json; charset=utf-8", JsonSerializer.Serialize(body, WebJson));

    public static ContentResult Replay(IdempotencyExecutionResult result)
        => new()
        {
            Content = result.Body,
            ContentType = result.ContentType,
            StatusCode = result.StatusCode
        };
}

public sealed record IdempotencyExecutionResult(
    bool Conflict,
    bool Replayed,
    int StatusCode,
    string? ContentType,
    string? Body,
    long? LegacyReferenceId = null);

public sealed class IdempotencyInProgressException : Exception
{
    public IdempotencyInProgressException() : base("A request with this idempotency key is still processing.") { }
}

public class IdempotencyService : TenantRepositoryBase, IIdempotencyService
{
    private const int LockTimeoutMilliseconds = 15000;
    private const short CurrentRecordVersion = 2;
    private const short CurrentHashVersion = 1;

    public IdempotencyService(ISqlHelper sql, TenantAccessor accessor, IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<IdempotencyExecutionResult> ExecuteCreateAsync(
        long companyId,
        string endpoint,
        string? idempotencyKey,
        string requestHash,
        Func<IDbConnection, IDbTransaction, Task<IdempotencyResponse>> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (key?.Length > 128) throw new DomainException("Idempotency key must not exceed 128 characters.");
        if (string.IsNullOrWhiteSpace(endpoint) || endpoint.Length > 200)
            throw new ArgumentException("Endpoint must be 1-200 characters.", nameof(endpoint));

        var requestHashBytes = Convert.FromHexString(requestHash);
        if (requestHashBytes.Length != 32) throw new ArgumentException("Request hash must be SHA-256.", nameof(requestHash));

        using var connection = OpenTenant();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            await Sql.ExecuteAsync(connection, $"SET LOCK_TIMEOUT {LockTimeoutMilliseconds};", transaction: transaction);

            if (key is not null)
            {
                var existing = await Sql.QuerySingleOrDefaultAsync<ExistingIdempotencyRecord>(connection,
                    @"SELECT RequestHash, HashVersion, RecordVersion, ReferenceId, ResponseStatusCode,
                             ResponseContentType, ResponseJson
                      FROM dbo.ApiIdempotency WITH (UPDLOCK, HOLDLOCK)
                      WHERE CompanyId = @companyId AND Endpoint = @endpoint AND IdempotencyKey = @key;",
                    new { companyId, endpoint, key }, transaction);

                if (existing is not null)
                {
                    if (existing.RequestHash is { Length: > 0 } priorHash &&
                        !CryptographicOperations.FixedTimeEquals(priorHash, requestHashBytes))
                    {
                        transaction.Rollback();
                        return new(true, false, 409, null, null);
                    }

                    // Legacy records have no exact response snapshot. Keep the historical
                    // reference replay behavior where possible; never re-execute a row that
                    // may represent a committed operation.
                    if (existing.RecordVersion != CurrentRecordVersion)
                    {
                        transaction.Rollback();
                        return existing.ReferenceId is long legacyId
                            ? new(false, true, 200, null, null, legacyId)
                            : new(false, false, 409, null, null);
                    }

                    if (existing.ResponseJson is null || existing.ResponseStatusCode is null || existing.ResponseContentType is null)
                        throw new InvalidOperationException("A committed idempotency record is missing its response snapshot.");

                    transaction.Rollback();
                    return new(false, true, existing.ResponseStatusCode.Value, existing.ResponseContentType, existing.ResponseJson);
                }

                await Sql.ExecuteAsync(connection,
                    @"INSERT INTO dbo.ApiIdempotency
                        (IdempotencyKey, CompanyId, Endpoint, RequestHash, HashVersion, RecordVersion, CreatedAt)
                      VALUES (@key, @companyId, @endpoint, @requestHash, @hashVersion, @recordVersion, SYSUTCDATETIME());",
                    new { key, companyId, endpoint, requestHash = requestHashBytes, hashVersion = CurrentHashVersion, recordVersion = CurrentRecordVersion },
                    transaction);
            }

            var response = await execute(connection, transaction);
            if (key is not null)
            {
                var updated = await Sql.ExecuteAsync(connection,
                    @"UPDATE dbo.ApiIdempotency
                      SET ReferenceId = @referenceId, ResourceType = @resourceType,
                          ResponseStatusCode = @statusCode, ResponseContentType = @contentType,
                          ResponseJson = @responseJson, CompletedAt = SYSUTCDATETIME()
                      WHERE CompanyId = @companyId AND Endpoint = @endpoint AND IdempotencyKey = @key
                        AND RecordVersion = @recordVersion AND RequestHash = @requestHash;",
                    new
                    {
                        referenceId = response.ReferenceId,
                        resourceType = response.ResourceType,
                        statusCode = response.StatusCode,
                        contentType = response.ContentType,
                        responseJson = response.Body,
                        companyId,
                        endpoint,
                        key,
                        recordVersion = CurrentRecordVersion,
                        requestHash = requestHashBytes
                    }, transaction);
                if (updated != 1) throw new InvalidOperationException("The idempotency reservation owner could not complete its record.");
            }

            transaction.Commit();
            return new(false, false, response.StatusCode, response.ContentType, response.Body);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 1222)
        {
            try { transaction.Rollback(); } catch { /* the connection may already be unusable */ }
            throw new IdempotencyInProgressException();
        }
        catch
        {
            try { transaction.Rollback(); } catch { /* preserve the original failure */ }
            throw;
        }
    }

    // Dapper materializes this object from a SELECT that contains nullable
    // legacy columns. A parameterless DTO is deliberately used instead of a
    // positional record constructor: older Dapper versions can fail to bind
    // nullable SQL smallint/bigint columns to the generated record signature.
    private sealed class ExistingIdempotencyRecord
    {
        public byte[]? RequestHash { get; set; }
        public short? HashVersion { get; set; }
        public short? RecordVersion { get; set; }
        public long? ReferenceId { get; set; }
        public int? ResponseStatusCode { get; set; }
        public string? ResponseContentType { get; set; }
        public string? ResponseJson { get; set; }
    }
}
