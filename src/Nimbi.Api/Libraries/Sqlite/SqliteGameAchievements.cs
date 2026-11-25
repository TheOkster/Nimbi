using Nimbi.Api.Sources;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed partial class SqliteGameRepository
{
    public bool ApplyStoreActivity(Guid copyId, StoreGameActivity activity) => Write((connection, tx) =>
    {
        var achievements = activity.Achievements;
        var unlocked = achievements?.Count(achievement => achievement.Unlocked);
        if (Execute(connection, tx, """
            UPDATE copies SET achievements_total=COALESCE($total,achievements_total),
              achievements_unlocked=COALESCE($unlocked,achievements_unlocked),
              playtime_seconds=COALESCE($playtime,playtime_seconds) WHERE id=$copy;
            """, ("$copy", copyId), ("$total", achievements?.Count), ("$unlocked", unlocked),
            ("$playtime", activity.PlaytimeSeconds)) == 0)
            return false;
        if (achievements is null) return true;
        Execute(connection, tx, "DELETE FROM achievements WHERE copy_id=$copy;", ("$copy", copyId));
        foreach (var achievement in achievements)
            Execute(connection, tx, """
                INSERT INTO achievements(copy_id,id,name,description,unlocked,percent_complete,unlocked_at,hidden)
                VALUES ($copy,$id,$name,$description,$unlocked,$percent,$at,$hidden);
                """, ("$copy", copyId), ("$id", achievement.Id), ("$name", achievement.Name),
                ("$description", achievement.Description), ("$unlocked", achievement.Unlocked),
                ("$percent", achievement.PercentComplete), ("$at", SqliteJson.FormatDateTime(achievement.UnlockedAt)),
                ("$hidden", achievement.Hidden));
        return true;
    });
}
