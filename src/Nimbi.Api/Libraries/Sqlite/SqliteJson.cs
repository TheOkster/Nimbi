using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nimbi.Api.Libraries.Sqlite;

internal static class SqliteJson
{
    private static readonly IReadOnlyDictionary<string, JsonElement> EmptyProviderData =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static object FormatDateTime(DateTimeOffset? value)
        => value is null ? DBNull.Value : value.Value.UtcDateTime.ToString("O");

    public static DateTimeOffset? ParseDateTime(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : DateTimeOffset.Parse(value);

    public static object FormatDate(DateOnly? value)
        => value is null ? DBNull.Value : value.Value.ToString("yyyy-MM-dd");

    public static DateOnly? ParseDate(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : DateOnly.Parse(value);

    public static IReadOnlyDictionary<string, JsonElement> ParseProviderData(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? EmptyProviderData
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(value, Options) ?? EmptyProviderData;

    public static string SerializeProviderData(IReadOnlyDictionary<string, JsonElement>? value)
        => JsonSerializer.Serialize(value ?? EmptyProviderData, Options);
}
