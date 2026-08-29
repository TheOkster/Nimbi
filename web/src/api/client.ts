import type {
  GameDetails,
  LibraryQuery,
  LibraryResponse,
  SteamConnectionStatus,
  SteamSyncResult
} from "../types/game";

function toQuery(query: LibraryQuery): string {
  const params = new URLSearchParams();
  if (query.search.trim()) params.set("search", query.search.trim());
  if (query.platforms.length) params.set("platforms", query.platforms.join(","));
  if (query.sources.length) params.set("sources", query.sources.join(","));
  if (query.formats.length) params.set("formats", query.formats.join(","));
  if (query.statuses.length) params.set("statuses", query.statuses.join(","));
  if (query.sort) params.set("sort", query.sort);
  const encoded = params.toString();
  return encoded ? `?${encoded}` : "";
}

export async function fetchLibrary(query: LibraryQuery): Promise<LibraryResponse> {
  const response = await fetch(`/api/games${toQuery(query)}`);
  if (!response.ok) {
    throw new Error("Unable to load the game library.");
  }
  return response.json();
}

export async function fetchGame(id: string): Promise<GameDetails> {
  const response = await fetch(`/api/games/${encodeURIComponent(id)}`);
  if (response.status === 404) {
    throw new Error("Game not found.");
  }
  if (!response.ok) {
    throw new Error("Unable to load this game.");
  }
  return response.json();
}

export async function fetchSteamStatus(): Promise<SteamConnectionStatus> {
  const response = await fetch("/api/sources/steam");
  if (!response.ok) {
    throw new Error("Unable to load Steam connection.");
  }
  return response.json();
}

export async function syncSteamLibrary(): Promise<SteamSyncResult> {
  const response = await fetch("/api/sources/steam/sync", { method: "POST" });
  const body = (await response.json().catch(() => null)) as (SteamSyncResult & { error?: string }) | null;
  if (!response.ok) {
    throw new Error(body?.error ?? "Unable to sync Steam.");
  }
  if (!body) {
    throw new Error("Unable to sync Steam.");
  }
  return body;
}

export async function disconnectSteam(): Promise<void> {
  const response = await fetch("/api/sources/steam", { method: "DELETE" });
  if (!response.ok) {
    throw new Error("Unable to disconnect Steam.");
  }
}
