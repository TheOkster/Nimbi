import { Link } from "react-router-dom";
import type { GameSummary } from "../types/game";
import { primaryCopy, releaseYear } from "../types/game";
import { formatPlaytime } from "../lib/format";
import { CoverArt } from "./CoverArt";
import { StatusPill } from "./StatusPill";

export function GlassGameCard({ game }: { game: GameSummary }) {
  const copy = primaryCopy(game);
  const year = releaseYear(game.releaseDate);
  const publisher = game.publishers[0];
  const art = game.artwork.heroUrl ?? game.artwork.coverUrl;

  return (
    <Link className="glass-card" to={`/games/${game.id}`}>
      <div className="glass-card__art">
        {art ? <img src={art} alt="" /> : <CoverArt game={game} className="glass-card__fallback" />}
      </div>
      <div className="glass-card__fade" />
      <div className="glass-panel">
        <div className="glass-info">
          <h2>{game.title}</h2>
          <p>
            {[publisher, year, copy?.platform.label].filter(Boolean).join("  ·  ")}
          </p>
          {copy && <span className="pill">{copy.storefront.label}</span>}
        </div>
        <div className="glass-status">
          <div className="playtime-row">
            <img src="/assets/icons/clock-stroke.svg" alt="" width={12} height={12} />
            {formatPlaytime(game.playtimeSeconds)}
          </div>
          <StatusPill status={game.status} />
          {game.genres[0] && <span className="pill">{game.genres[0]}</span>}
        </div>
      </div>
    </Link>
  );
}
