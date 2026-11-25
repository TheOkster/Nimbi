using System.Net.Http.Headers;
using System.Text.Json;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Epic;

internal sealed partial class EpicClient
{
    private const string AchievementQuery = """
        query Achievement($sandboxId: String!, $locale: String!) {
          Achievement { productAchievementsRecordBySandbox(sandboxId: $sandboxId, locale: $locale) {
            achievements { achievement { name hidden unlockedDisplayName lockedDisplayName unlockedDescription lockedDescription } }
          } }
        }
        """;
    private const string ProgressQuery = """
        query PlayerAchievement($epicAccountId: String!, $sandboxId: String!) {
          PlayerAchievement { playerAchievementGameRecordsBySandbox(epicAccountId: $epicAccountId, sandboxId: $sandboxId) {
            records { playerAchievements { playerAchievement { unlocked unlockDate achievementName } } }
          } }
        }
        """;

    public async Task<StoreGameActivity> GetGameActivityAsync(
        string access, string account, string externalId, CancellationToken ct)
    {
        var separator = externalId.IndexOf(':');
        if (separator < 1) throw new StoreAccountException("This Epic copy has no achievement namespace.", 404);
        var sandbox = externalId[..separator];
        var data = await QueryAsync(access, AchievementQuery, new { sandboxId = sandbox, locale = "en-US" }, ct);
        var definitions = Field(data, "Achievement", "productAchievementsRecordBySandbox", "achievements");
        if (definitions.ValueKind != JsonValueKind.Array || definitions.GetArrayLength() == 0)
            throw new StoreAccountException("Epic has no achievement definitions for this game.", 404);

        var user = await QueryAsync(access, ProgressQuery, new { epicAccountId = account, sandboxId = sandbox }, ct);
        var records = Field(user, "PlayerAchievement", "playerAchievementGameRecordsBySandbox", "records");
        if (records.ValueKind != JsonValueKind.Array)
            throw new StoreAccountException("Epic did not return achievement progress for this game.", 502);
        var progress = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var record in records.EnumerateArray())
        {
            var achievements = Field(record, "playerAchievements");
            if (achievements.ValueKind != JsonValueKind.Array) continue;
            foreach (var wrapper in achievements.EnumerateArray())
            {
                var item = Field(wrapper, "playerAchievement");
                if (Value(item, "achievementName") is { } name) progress[name] = item;
            }
        }

        var result = new List<Achievement>();
        foreach (var wrapper in definitions.EnumerateArray())
        {
            var definition = Field(wrapper, "achievement");
            if (Value(definition, "name") is not { Length: > 0 } id) continue;
            var player = progress.GetValueOrDefault(id);
            var unlocked = Field(player, "unlocked").ValueKind == JsonValueKind.True;
            var unlockedAt = unlocked && DateTimeOffset.TryParse(Value(player, "unlockDate"), out var date)
                ? date : (DateTimeOffset?)null;
            result.Add(new(id, Value(definition, unlocked ? "unlockedDisplayName" : "lockedDisplayName") ?? id,
                Value(definition, unlocked ? "unlockedDescription" : "lockedDescription") ?? "",
                unlocked, unlocked ? 100 : 0, unlockedAt, Field(definition, "hidden").ValueKind == JsonValueKind.True));
        }
        if (result.Count == 0) throw new StoreAccountException("Epic returned unreadable achievement definitions.", 502);
        return new(result.DistinctBy(item => item.Id, StringComparer.Ordinal).ToArray());
    }

    private async Task<JsonElement> QueryAsync(string access, string query, object variables, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://launcher.store.epicgames.com/graphql")
        {
            Content = JsonContent.Create(new { query, variables })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        request.Headers.TryAddWithoutValidation("User-Agent", "EpicGamesLauncher/14.0.8-22004686+++Portal+Release-Live");
        var result = await SendAsync<JsonElement>(request, "achievements", ct);
        if (Field(result, "errors") is { ValueKind: JsonValueKind.Array } errors && errors.GetArrayLength() > 0)
            throw new StoreAccountException("Epic rejected the achievements request for this game.", 502);
        return Field(result, "data");
    }

    private static JsonElement Field(JsonElement value, params string[] path)
    {
        foreach (var part in path)
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(part, out value)) return default;
        return value;
    }

    private static string? Value(JsonElement source, string key) =>
        Field(source, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
