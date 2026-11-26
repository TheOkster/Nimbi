import { useEffect, useState } from "react";
import { providerGameId, type LibraryGame } from "./types";

export default function Artwork({
  game,
  className,
  alt = "",
}: {
  game: LibraryGame;
  className?: string;
  alt?: string;
}) {
  const cover = game.cover || (game.source === "playstation" ? game.hero : "");
  const [source, setSource] = useState(cover);
  const [failed, setFailed] = useState(!cover);
  const steamId = providerGameId(game, "steam")?.externalId;
  const fallback = steamId
    ? `https://cdn.cloudflare.steamstatic.com/steam/apps/${encodeURIComponent(steamId)}/header.jpg`
    : "";

  useEffect(() => {
    setSource(cover);
    setFailed(!cover);
  }, [cover]);

  if (failed) {
    return <div className={`cover-fallback ${className || ""}`} aria-hidden="true"><span>{game.name}</span></div>;
  }

  return (
    <img
      className={className}
      src={source}
      alt={alt}
      draggable={false}
      onError={() => {
        if (fallback && source !== fallback) setSource(fallback);
        else setFailed(true);
      }}
    />
  );
}
