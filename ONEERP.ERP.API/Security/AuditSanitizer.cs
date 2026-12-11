using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ONEERP.ERP.API.Security;

/// <summary>
/// Removes credential material from audit payloads before they are persisted
/// or returned. Applied on both the write and the read path so a value that
/// slipped past the writer can never be exposed later.
/// </summary>
public static class AuditSanitizer
{
    private const string Redacted = "***REDACTED***";

    /// <summary>Property names that must never appear in an audit payload.</summary>
    private static readonly Regex SensitiveKey = new(
        "(pass(word)?|pwd|secret|token|refresh|access_?key|api_?key|authorization|credential|hash|salt|otp|cvv|cvc|pin|card_?number|iban|ssn|signature|private_?key)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Keys that are safe even though they contain a sensitive-looking fragment.</summary>
    private static readonly Regex AllowedKey = new(
        "^(tokenVersion|tokenType|passwordPolicy|passwordChangedAt)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const int MaxStringLength = 2000;

    /// <summary>
    /// Returns a sanitized copy of <paramref name="json"/>. Invalid JSON is
    /// discarded rather than stored blindly.
    /// </summary>
    public static string? SanitizeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
                return null;

            SanitizeNode(node);
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        }
        catch (JsonException)
        {
            // Not structured data: store nothing rather than an unsanitized blob.
            return null;
        }
    }

    private static void SanitizeNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(kv => kv.Key).ToList())
                {
                    if (!AllowedKey.IsMatch(key) && SensitiveKey.IsMatch(key))
                    {
                        obj[key] = Redacted;
                        continue;
                    }

                    var child = obj[key];
                    if (child is null)
                        continue;

                    if (child is JsonValue value && value.TryGetValue<string>(out var text))
                        obj[key] = Truncate(text);
                    else
                        SanitizeNode(child);
                }
                break;

            case JsonArray array:
                foreach (var item in array)
                {
                    if (item is not null)
                        SanitizeNode(item);
                }
                break;
        }
    }

    private static string Truncate(string value)
        => value.Length <= MaxStringLength ? value : value[..MaxStringLength] + "…";

    /// <summary>True when the key must be redacted (used by unit tests).</summary>
    public static bool IsSensitiveKey(string key) => !AllowedKey.IsMatch(key) && SensitiveKey.IsMatch(key);
}
