import { Link } from "react-router-dom";
import type { GameSummary } from "../types/game";
import { primaryCopy } from "../types/game";
import { formatPlaytime } from "../lib/format";
import { CoverArt } from "./CoverArt";
import { PlatformBadge } from "./PlatformBadge";

export function GameCard({ game }: { game: GameSummary }) {
  const copy = primaryCopy(game);

  return (
    <Link className="game-card" to={`/games/${game.id}`}>
      <div className="cover-frame">
        <CoverArt game={game} />
        {copy && <PlatformBadge platform={copy.platform} />}
      </div>
      <h2 className="game-card__title">{game.title}</h2>
      <div className="game-card__meta">
        <span>
          <img src="/assets/icons/trophy.svg" alt="" width={14} height={14} />
          {game.achievements ? `${game.achievements.unlocked}/${game.achievements.total}` : "—"}
        </span>
        <div className="meta-divider" />
        <span>
          <img src="/assets/icons/clock.svg" alt="" width={14} height={14} />
          {formatPlaytime(game.playtimeSeconds)}
        </span>
      </div>
    </Link>
  );
}
