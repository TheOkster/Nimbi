import { useMemo, useState } from "react";
import Icon from "./Icon";
import { platformLabels, type Achievement, type LibraryGame } from "./types";

type AchievementFilter = "all" | "unlocked" | "locked";

function achievementName(achievement: Achievement) {
  return achievement.hidden && !achievement.unlocked ? "Hidden achievement" : achievement.name;
}

function unlockDate(timestamp: number) {
  if (!timestamp) return "Unlocked";
  return new Intl.DateTimeFormat(undefined, {
    year: "numeric",
    month: "short",
    day: "numeric",
  }).format(new Date(timestamp * 1000));
}

export default function GameAchievementsPage({
  game,
  achievements,
  onBackToOverview,
  onSync,
  syncing,
  syncLabel,
}: {
  game: LibraryGame;
  achievements: Achievement[];
  onBackToOverview: () => void;
  onSync?: () => void;
  syncing?: boolean;
  syncLabel?: string;
}) {
  const [filter, setFilter] = useState<AchievementFilter>("all");
  const unlocked = useMemo(
    () => achievements.filter((achievement) => achievement.unlocked),
    [achievements],
  );
  const visibleAchievements = useMemo(() => {
    const filtered = achievements.filter((achievement) => {
      if (filter === "unlocked") return achievement.unlocked;
      if (filter === "locked") return !achievement.unlocked;
      return true;
    });
    return filtered.sort((left, right) => {
      if (left.unlocked !== right.unlocked) return Number(right.unlocked) - Number(left.unlocked);
      if (left.unlocked && right.unlocked) return right.unlockTime - left.unlockTime;
      return achievementName(left).localeCompare(achievementName(right));
    });
  }, [achievements, filter]);
  const latestUnlock = unlocked
    .filter((achievement) => achievement.unlockTime)
    .sort((left, right) => right.unlockTime - left.unlockTime)[0];

  return (
    <div className="achievements-page">
      <header className="achievements-hero">
        <div>
          <p>{platformLabels(game)} · Achievements</p>
          <h1>{game.name}</h1>
          <span>
            {achievements.length
              ? `${unlocked.length} earned out of ${achievements.length}`
              : "Achievement data has not been loaded"}
          </span>
        </div>
        <div className="achievements-hero-actions">
          {onSync && <button className="glass-button" disabled={syncing} onClick={onSync}>
            {syncing ? "Syncing…" : syncLabel}
          </button>}
          <button className="glass-button" onClick={onBackToOverview}>Overview</button>
        </div>
      </header>

      <section className="achievement-summary" aria-label="Achievement summary">
        <div>
          <span>Earned</span>
          <strong>{unlocked.length}</strong>
        </div>
        <div>
          <span>Remaining</span>
          <strong>{Math.max(achievements.length - unlocked.length, 0)}</strong>
        </div>
        <div>
          <span>Total</span>
          <strong>{achievements.length || "—"}</strong>
        </div>
        <div className="latest-achievement">
          <span>Latest unlock</span>
          <strong>{latestUnlock?.name || "None yet"}</strong>
          {latestUnlock && <small>{unlockDate(latestUnlock.unlockTime)}</small>}
        </div>
      </section>

      <section className="achievement-library">
        <header>
          <div>
            <p className="side-kicker">Full collection</p>
            <h2>All achievements</h2>
          </div>
          <div className="achievement-filters" role="group" aria-label="Filter achievements">
            {([
              ["all", `All ${achievements.length}`],
              ["unlocked", `Earned ${unlocked.length}`],
              ["locked", `Locked ${Math.max(achievements.length - unlocked.length, 0)}`],
            ] as [AchievementFilter, string][]).map(([value, label]) => (
              <button
                key={value}
                className={filter === value ? "active" : ""}
                onClick={() => setFilter(value)}
              >
                {label}
              </button>
            ))}
          </div>
        </header>

        {!!visibleAchievements.length && (
          <div className="achievement-grid">
            {visibleAchievements.map((achievement) => (
              <article
                className={`achievement-card ${achievement.unlocked ? "unlocked" : "locked"}`}
                key={achievement.id}
              >
                <span className="achievement-emblem"><Icon name="trophy" /></span>
                <div>
                  <div className="achievement-card-heading">
                    <h3>{achievementName(achievement)}</h3>
                    <span>{achievement.unlocked ? "Earned" : "Locked"}</span>
                  </div>
                  <p>{achievement.hidden && !achievement.unlocked
                    ? "Details are hidden until unlocked."
                    : achievement.description || "No description available."}</p>
                  <small>
                    {achievement.unlocked ? unlockDate(achievement.unlockTime) : "Not earned yet"}
                  </small>
                </div>
              </article>
            ))}
          </div>
        )}

        {!visibleAchievements.length && achievements.length > 0 && (
          <div className="achievement-state">No achievements match this filter.</div>
        )}
        {!achievements.length && (
          <div className="achievement-state">This game does not expose achievement data.</div>
        )}
      </section>
    </div>
  );
}
