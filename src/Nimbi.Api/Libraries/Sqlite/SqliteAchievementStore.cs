using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed class SqliteAchievementStore(NimbiDb db) : IAchievementStore
{
    public Task<IReadOnlyList<CopyAchievement>> ListByCopyIdsAsync(
        IReadOnlyCollection<Guid> copyIds,
        CancellationToken cancellationToken)
    {
        if (copyIds.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<CopyAchievement>>([]);
        }

        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        var parameters = copyIds.Select((id, index) =>
        {
            var name = $"$id{index}";
            command.Parameters.AddWithValue(name, id.ToString());
            return name;
        }).ToList();

        command.CommandText = $"""
            SELECT copy_id, id, name, description, unlocked, percent_complete, unlocked_at, hidden
            FROM achievements
            WHERE copy_id IN ({string.Join(", ", parameters)});
            """;

        var rows = new List<CopyAchievement>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new CopyAchievement(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4) != 0,
                reader.GetInt32(5),
                SqliteJson.ParseDateTime(reader.IsDBNull(6) ? null : reader.GetString(6)),
                reader.GetBoolean(7)));
        }

        return Task.FromResult<IReadOnlyList<CopyAchievement>>(rows);
    }
}
