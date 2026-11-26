using System.Globalization;
using Microsoft.AspNetCore.WebUtilities;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.PlayStation;

internal sealed partial class PlayStationClient
{
    public async Task<StoreGameActivity> GetGameActivityAsync(string access, string account, string externalId, CancellationToken ct)
    {
        if (!ValidTitleId(externalId))
            throw new StoreAccountException("This copy has no supported PlayStation title ID.", 400);

        var lookup = await GetAsync<TrophyLookup>(QueryHelpers.AddQueryString(
            Mobile + "trophy/v1/users/me/titles/trophyTitles", "npTitleIds", externalId), access, ct);
        if (lookup.Titles is null)
            throw new StoreAccountException("PlayStation returned incomplete trophy data.", 502);
        var sets = lookup.Titles.FirstOrDefault(title => title?.TitleId?.Equals(externalId, StringComparison.OrdinalIgnoreCase) == true)
            ?.TrophyTitles;
        if (sets is not { Length: > 0 })
            throw new StoreAccountException("PlayStation has no synced trophy set for this game.", 404);

        var result = new List<Achievement>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in sets)
        {
            if (set?.CommunicationId is not { Length: >= 5 and <= 32 } id ||
                !id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_') ||
                set.Service is not ("trophy" or "trophy2"))
                throw new StoreAccountException("PlayStation returned an unrecognized trophy set.", 502);
            var path = $"npCommunicationIds/{id}/trophyGroups/all/trophies?npServiceName={set.Service}";
            var definitions = await ReadTrophyPagesAsync(Mobile + "trophy/v1/" + path, access, ct);
            var activity = await ReadTrophyPagesAsync(Mobile + "trophy/v1/users/me/" + path, access, ct);
            foreach (var (trophy, definition) in definitions)
            {
                if (!activity.TryGetValue(trophy, out var earned) || earned.Earned is null)
                    throw new StoreAccountException("PlayStation returned incomplete earned trophy data.", 502);
                var trophyKey = id + ":" + trophy.ToString(CultureInfo.InvariantCulture);
                if (!ids.Add(trophyKey)) continue;
                if (NonEmpty(definition.TrophyName) is not { } name)
                    throw new StoreAccountException("PlayStation returned a trophy without a name.", 502);
                var isEarned = earned.Earned == true;
                result.Add(new(trophyKey, name, definition.TrophyDetail ?? "", isEarned,
                    isEarned ? 100 : Math.Clamp(earned.ProgressRate ?? 0, 0, 99),
                    isEarned ? earned.EarnedDateTime : null, Hidden: definition.TrophyHidden == true));
            }
        }
        return new(result);
    }

    private async Task<Dictionary<int, Trophy>> ReadTrophyPagesAsync(string url, string access, CancellationToken ct)
    {
        var trophies = new Dictionary<int, Trophy>();
        for (int? offset = 0; offset is int current;)
        {
            var page = await GetAsync<TrophyPage>(url + $"&limit=200&offset={current}", access, ct);
            if (page.Trophies is null)
                throw new StoreAccountException("PlayStation returned an incomplete trophy list.", 502);
            foreach (var trophy in page.Trophies)
                if (trophy?.TrophyId is not int id || !trophies.TryAdd(id, trophy))
                    throw new StoreAccountException("PlayStation returned invalid or repeated trophy IDs.", 502);
            offset = NextOffset(current, page.NextOffset, page.TotalItemCount, page.Trophies.Length);
        }
        return trophies;
    }

    private sealed record TrophyLookup(TrophyTitle?[]? Titles);
    private sealed record TrophyTitle(
        [property: System.Text.Json.Serialization.JsonPropertyName("npTitleId")] string? TitleId, TrophySet?[]? TrophyTitles);
    private sealed record TrophySet(
        [property: System.Text.Json.Serialization.JsonPropertyName("npCommunicationId")] string? CommunicationId,
        [property: System.Text.Json.Serialization.JsonPropertyName("npServiceName")] string? Service);
    private sealed record TrophyPage(Trophy?[]? Trophies, int? NextOffset, int? TotalItemCount);
    private sealed record Trophy(int? TrophyId, string? TrophyName, string? TrophyDetail, bool? TrophyHidden,
        bool? Earned, DateTimeOffset? EarnedDateTime, int? ProgressRate);
}
