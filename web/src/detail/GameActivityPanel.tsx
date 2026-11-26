import { formatGamePlaytime, formatPlaytime } from "../lib/formatPlaytime";
import type { LibraryGame } from "../types";

export default function GameActivityPanel({ game, statusLabel, sourceLabel, achievementMetric, onAchievements }: {
  game: LibraryGame;
  statusLabel: string;
  sourceLabel: string;
  achievementMetric: string;
  onAchievements: () => void;
}) {
  return (
    <section className="glass-panel progress-panel">
      <header>
        <h2>Game Activity</h2>
        <span className="runtime-pill">
          {game.source === "manual" ? "Local record" : `${sourceLabel} sync`}
        </span>
      </header>
      <div className="metric-grid activity-metrics">
        <Metric value={formatGamePlaytime(game)} label="Playtime" />
        <Metric
          value={achievementMetric}
          label="Achievements"
          onClick={onAchievements}
        />
        <Metric
          value={game.playtimeTwoWeeksSeconds ? formatPlaytime(game.playtimeTwoWeeksSeconds) :
            game.source === "nintendo" ? "Unavailable" : "No recent play"}
          label="Last two weeks"
        />
        <Metric value={statusLabel} label="Library status" />
      </div>
      <p className="activity-note">
        {game.source === "manual"
          ? "This activity reflects the information saved in your local library."
          : `Available activity comes from ${sourceLabel}. Nimbi does not invent session history.`}
      </p>
    </section>
  );
}

function Metric({
  value,
  label,
  onClick,
}: {
  value: string;
  label: string;
  onClick?: () => void;
}) {
  if (onClick) {
    return (
      <button className="metric metric-link" onClick={onClick}>
        <strong>{value}</strong><span>{label} →</span>
      </button>
    );
  }
  return <div className="metric"><strong>{value}</strong><span>{label}</span></div>;
}
