using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nimbi.Api.Libraries.Sqlite;

internal static class SqliteJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string SerializeStrings(IReadOnlyList<string> values)
        => JsonSerializer.Serialize(values, Options);

    public static IReadOnlyList<string> DeserializeStrings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        return JsonSerializer.Deserialize<List<string>>(json, Options) ?? [];
    }

    public static object FormatDateTime(DateTimeOffset? value)
        => value is null ? DBNull.Value : value.Value.UtcDateTime.ToString("O");

    public static DateTimeOffset? ParseDateTime(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : DateTimeOffset.Parse(value);

    public static object FormatDate(DateOnly? value)
        => value is null ? DBNull.Value : value.Value.ToString("yyyy-MM-dd");

    public static DateOnly? ParseDate(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : DateOnly.Parse(value);
}
