import { formatGamePlaytime, formatPlaytime } from "../lib/formatPlaytime";
import type { LibraryGame } from "../types";

export default function GameActivityPanel({ game }: { game: LibraryGame }) {
  const playtime = game.manualPlaytimeSeconds != null || game.playtimeAdjustmentSeconds != null
    ? formatPlaytime(game.playtimeSeconds) : formatGamePlaytime(game);
  return <section className="glass-panel progress-panel">
    <header><h2>Play Stats</h2></header>
    <div className="metric-grid activity-metrics">
      <div className="metric"><strong>{playtime}</strong><span>Playtime</span></div>
      <div className="metric"><strong>{game.lastPlayed ? new Date(game.lastPlayed).toLocaleDateString() : "Unavailable"}</strong><span>Last played</span></div>
    </div>
  </section>;
}
