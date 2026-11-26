import type { LibraryGame } from "../types";

export function formatPlaytime(seconds: number): string {
  if (seconds <= 0) return "Not played";
  const minutes = Math.floor(seconds / 60);
  if (minutes === 0) return "<1m";

  const hours = Math.floor(minutes / 60);
  const remainingMinutes = minutes % 60;
  if (hours === 0) return `${remainingMinutes}m`;
  return remainingMinutes ? `${hours}h ${remainingMinutes}m` : `${hours}h`;
}
export function formatGamePlaytime(game: Pick<LibraryGame, "source" | "playtimeSeconds">): string {
  if (game.source === "nintendo" && game.playtimeSeconds <= 0) return "Unavailable";
  return (game.source === "gog" || game.source === "playstation") && game.playtimeSeconds <= 0
    ? "No playtime recorded"
    : formatPlaytime(game.playtimeSeconds);
}
