import type { CatalogItem, LibraryCatalog, LibraryGame } from "../types";

type CopyFormat = "Digital" | "Physical";

type GameCopy = {
  id: string;
  externalId: string | null;
  platform: CatalogItem;
  source: CatalogItem;
  storefront: CatalogItem;
  format: CopyFormat | null;
  achievementList: { id: string; name: string; description: string; unlocked: boolean; hidden: boolean; unlockedAt: string | null }[];
};

type GameSummary = {
  id: string;
  title: string;
  artwork: { coverUrl: string | null; heroUrl: string | null };
  status: { id: string };
  developers: string[];
  publishers: string[];
  genres: string[];
  releaseDate: string | null;
  playtimeSeconds: number;
  addedAt: string | null;
  category: string;
  copies: GameCopy[];
};

type GameDetails = GameSummary & {
  notes: string | null;
  rating: number | null;
  tags: string[];
  metadata: Pick<LibraryGame, "description" | "igdbId" | "igdbRating" | "igdbMetadataComplete" |
    "artworks" | "screenshots" | "playtimeTwoWeeks"> | null;
};

export type SteamStatus = {
  connected: boolean;
  importConfigured: boolean;
  personaName: string | null;
  steamId64: string | null;
  lastSyncedAt: string | null;
  importedGameCount: number | null;
  libraryPrivate: boolean;
};

export type ProviderCapability = {
  id: string;
  label: string;
  installed: boolean;
  signIn: boolean;
  librarySync: boolean;
  achievementSync: boolean;
  signInPath: string | null;
};

export type ManualGameInput = {
  title: string;
  platformId: string;
  storefrontId: string;
  format: CopyFormat;
  coverUrl?: string;
};

export type GameDetailsInput = Pick<ManualGameInput, "platformId" | "storefrontId"> & {
  copyId: string | null;
  format: CopyFormat | null;
  statusId: string;
  category: string;
  tags: string[];
};

export class ApiError extends Error {
  constructor(message: string, public readonly status: number) {
    super(message);
  }
}

async function request<T>(path: string, method = "GET", data?: unknown): Promise<T> {
  const response = await fetch(path, {
    method,
    ...(data === undefined ? {} : {
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(data),
    }),
  });
  if (!response.ok) {
    const body = await response.json().catch(() => null);
    throw new ApiError(body?.error ?? (response.status === 404 ? "Record not found." : `Request failed (${response.status}).`), response.status);
  }
  return response.status === 204 ? undefined as T : response.json();
}

function toLibraryGame(game: GameSummary, detail?: GameDetails): LibraryGame {
  const copy = game.copies[0];
  return {
    ...detail?.metadata,
    id: game.id,
    providerIds: game.copies.flatMap(({ source, externalId }) =>
      externalId && source.id !== "manual" ? [{ providerId: source.id, externalId }] : []),
    name: game.title,
    primaryCopyId: copy?.id,
    platform: copy?.platform.label ?? "Unknown",
    platformId: copy?.platform.id,
    otherCopies: game.copies.slice(1).map(({ platform, source }) => ({
      platformId: platform.id, platformLabel: platform.label,
      sourceId: source.id, sourceLabel: source.label,
    })),
    source: copy?.source.id ?? "manual",
    storefrontId: copy?.storefront.id ?? "unknown-storefront",
    format: copy?.format ?? "Unknown",
    statusId: game.status.id,
    playtimeForever: Math.round(game.playtimeSeconds / 60),
    cover: game.artwork.coverUrl ?? "",
    hero: game.artwork.heroUrl ?? "",
    addedAt: game.addedAt ?? "",
    category: game.category,
    notes: detail?.notes ?? "",
    rating: detail?.rating ?? 0,
    tags: detail?.tags ?? [],
    developer: game.developers.join(", "),
    publisher: game.publishers.join(", "),
    genre: game.genres.join(", "),
    releaseDate: game.releaseDate,
    achievements: (copy?.achievementList ?? []).map(({ unlockedAt, ...achievement }) => ({
      ...achievement, unlockTime: unlockedAt ? Date.parse(unlockedAt) / 1000 : 0,
    })),
  };
}

export const api = {
  async loadLibrary() {
    const [library, catalog] = await Promise.all([
      request<{ games: GameSummary[] }>("/api/games"),
      request<LibraryCatalog>("/api/catalog"),
    ]);
    return { games: library.games.map((game) => toLibraryGame(game)), catalog };
  },
  async loadGame(id: string) {
    const detail = await request<GameDetails>(`/api/games/${encodeURIComponent(id)}`);
    return toLibraryGame(detail, detail);
  },
  createGame: (input: ManualGameInput) => request<{ id: string }>("/api/games", "POST", input),
  editGame: (id: string, input: GameDetailsInput) =>
    request<void>(`/api/games/${encodeURIComponent(id)}/details`, "PUT", input),
  editPersonal: (id: string, input: { notes: string; rating: number }) =>
    request<void>(`/api/games/${encodeURIComponent(id)}/personal`, "PUT", input),
  categorizeGames: (gameIds: string[], category: string) =>
    request<void>("/api/games/category", "PUT", { gameIds, category }),
  loadProviders: () => request<ProviderCapability[]>("/api/providers"),
  loadSteam: () => request<SteamStatus>("/api/sources/steam"),
  syncSteam: () => request<{ added: number; updated: number; imported: number; libraryPrivate: boolean }>("/api/sources/steam/sync", "POST"),
  disconnectSteam: () => request<void>("/api/sources/steam", "DELETE"),
};
