import { useState } from "react";
import type { GameSummary } from "../types/game";
import { coverTones } from "../lib/format";

interface CoverArtProps {
  game: Pick<GameSummary, "title" | "artwork">;
  className?: string;
}

export function CoverArt({ game, className }: CoverArtProps) {
  const [failedUrl, setFailedUrl] = useState<string | null>(null);
  const cover = game.artwork.coverUrl;
  const hero = game.artwork.heroUrl;
  const src = failedUrl === cover ? (hero && hero !== cover ? hero : null) : cover;

  if (src && failedUrl !== src) {
    return <img className={className} src={src} alt="" onError={() => setFailedUrl(src)} />;
  }

  const tones = coverTones(game.title);
  return (
    <div
      className={`cover-fallback ${className ?? ""}`.trim()}
      style={{
        backgroundImage: `linear-gradient(160deg, ${tones.start} 0%, ${tones.end} 100%)`
      }}
    >
      <span>{game.title}</span>
    </div>
  );
}
