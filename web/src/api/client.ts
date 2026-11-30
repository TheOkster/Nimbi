import type { CatalogItem, CopyFormat, LibraryCatalog, LibraryGame, PlatformCatalogItem } from "../types";
import type { AccountStore } from "../lib/storeAccounts";

export type { AccountStore } from "../lib/storeAccounts";


type GameCopy = {
  id: string;
  externalId: string | null;
  platform: PlatformCatalogItem;
  platforms?: PlatformCatalogItem[];
  source: CatalogItem;
  storefront: CatalogItem;
  format: CopyFormat | null;
  providerData: Record<string, unknown>;
  achievementList: { id: string; name: string; description: string; unlocked: boolean; hidden: boolean; percentComplete?: number | null; unlockedAt: string | null }[];
};

type GameSummary = {
  id: string;
  title: string;
  sortTitle: string | null;
  artwork: { coverUrl: string | null; heroUrl: string | null };
  status: { id: string };
  developers: string[];
  publishers: string[];
  genres: string[];
  releaseDate: string | null;
  playtimeSeconds: number;
  addedAt: string | null;
  lastPlayed: string | null;
  category: string;
  tags: string[];
  achievements: { unlocked: number; total: number } | null;
  copies: GameCopy[];
};

type GameDetails = GameSummary & {
  selectedArtwork: NonNullable<LibraryGame["selectedArtwork"]>;
  notes: string | null;
  rating: number | null;
  tags: string[];
  metadata: Pick<LibraryGame, "description" | "igdbId" | "igdbRating" | "igdbMetadataComplete" |
    "artworks" | "screenshots" | "playtimeTwoWeeksSeconds" | "steamAppId" | "steamMetadataAppId" | "igdbStoreLinks" | "manualPlaytimeSeconds" | "playtimeAdjustmentSeconds" | "personalRatingPercent" | "series" | "ageRating" | "criticRating" | "communityRating"> | null;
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

export type StoreStatus = {
  connected: boolean;
  displayName: string | null;
  lastSyncedAt: string | null;
  importedGameCount: number | null;
};

type StoreImportResult = { added: number; updated: number; imported: number };

export type ProviderCapability = {
  id: string;
  label: string;
  installed: boolean;
  signIn: boolean;
  librarySync: boolean;
  achievementSync: boolean;
  signInPath: string | null;
  accountFlow: "standard" | "nintendo" | null;
  metadataEnrichment: boolean;
  artwork: { configured: boolean; saved: boolean; error: string | null } | null;
};

export type ArtworkProvider = "igdb" | "steamgriddb";
export type ArtworkSlot = "cover" | "background";
export type ArtworkPreferences = Record<ArtworkSlot, ArtworkProvider>;
export type IgdbMatch = { id: number; name: string; year: number | null; platforms: string[]; coverUrl: string | null };
export type ArtworkCandidate = { url: string; previewUrl: string };

export const artworkProviders: Record<ArtworkProvider, string> = {
  steamgriddb: "SteamGridDB",
  igdb: "IGDB",
};

export type SteamMetadataFailure = { title: string; appId: number; reason: string };
export type MetadataEnrichmentResult = {
  enriched: number;
  skipped: number;
  unmatched: string[];
  failures?: SteamMetadataFailure[];
};
export type MetadataProvider = "igdb" | "steam";

export type ManualGameInput = {
  title: string;
  platformId: string;
  storefrontId: string;
  format: CopyFormat | null;
  coverUrl?: string;
};

export type GameDetailsInput = Pick<ManualGameInput, "storefrontId"> & {
  copyId: string | null;
  platformIds?: string[];
  format: CopyFormat | null;
  statusId: string;
  category: string;
  tags: string[];
  sortTitle: string | null;
};

export class ApiError extends Error {
  constructor(message: string, public readonly status: number) {
    super(message);
  }
}

async function request<T>(path: string, method = "GET", data?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await fetch(path, {
    method,
    signal,
    ...(data instanceof Blob ? { body: data } : data === undefined ? {} : {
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
  const nintendoContent = game.copies.flatMap(copy => {
    const nintendo = copy.providerData?.nintendo as { dlc?: boolean; upgrade?: boolean } | undefined;
    return nintendo?.dlc || nintendo?.upgrade ? [{
      id: copy.id, platform: (copy.platforms ?? [copy.platform]).map(({ label }) => label).join(", "),
      dlc: Boolean(nintendo.dlc), upgrade: Boolean(nintendo.upgrade),
    }] : [];
  });
  return {
    ...detail?.metadata,
    id: game.id,
    humblePurchaseStores: [...new Set(game.copies.filter(copy => copy.source.id === "humble").map(copy => copy.storefront.label))],
    providerIds: game.copies.flatMap(({ source, externalId }) =>
      externalId && source.id !== "manual" ? [{ providerId: source.id, externalId }] : []),
    storeCopies: game.copies.map(({ source, externalId, storefront, providerData }) => ({
      sourceId: source.id, externalId, storefrontId: storefront.id, providerData: providerData ?? {},
    })),
    name: game.title,
    sortTitle: game.sortTitle,
    nintendoContent,
    primaryCopyId: copy?.id,
    copyPlatforms: copy ? copy.platforms ?? [copy.platform] : [],
    platforms: [...new Map(game.copies.flatMap(copy =>
      (copy.platforms ?? [copy.platform]).map(platform => [platform.id, platform] as const))).values()]
      .sort((a, b) => a.label.localeCompare(b.label)),
    otherCopies: game.copies.slice(1).map(({ platform, source }) => ({
      platformId: platform.id, platformLabel: platform.label,
      sourceId: source.id, sourceLabel: source.label,
    })),
    source: copy?.source.id ?? "manual",
    storefrontId: copy?.storefront.id ?? "unknown-storefront",
    format: copy?.format ?? null,
    statusId: game.status.id,
    playtimeSeconds: game.playtimeSeconds,
    cover: game.artwork.coverUrl ?? "",
    hero: game.artwork.heroUrl ?? "",
    selectedArtwork: detail?.selectedArtwork,
    addedAt: game.addedAt ?? "",
    lastPlayed: game.lastPlayed,
    category: game.category,
    notes: detail?.notes ?? "",
    rating: detail?.rating ?? 0,
    tags: detail?.tags ?? game.tags ?? [],
    developer: game.developers.join(", "),
    publisher: game.publishers.join(", "),
    genre: game.genres.join(", "),
    releaseDate: game.releaseDate,
    achievementProgress: game.achievements,
    achievements: (copy?.achievementList ?? []).map(({ unlockedAt, ...achievement }) => ({
      ...achievement, unlockTime: unlockedAt ? Date.parse(unlockedAt) / 1000 : 0,
    })),
  };
}

function artworkPath(id: string, slot: ArtworkSlot) {
  return `/api/games/${encodeURIComponent(id)}/artwork/${slot}`;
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
  importManualGames: (input: ManualGameInput[]) => request<{ added: number }>("/api/games/manual-import", "POST", input),
  createGame: (input: ManualGameInput) => request<{ id: string }>("/api/games", "POST", input),
  createCatalogItem: (kind: string, label: string) => request<void>(
    kind === "platforms" || kind === "statuses" || kind === "storefronts" || kind === "sources"
      ? `/api/catalog/${kind}` : `/api/catalog/metadata/${kind}`,
    "POST", { label }),
  editGame: (id: string, input: GameDetailsInput) =>
    request<void>(`/api/games/${encodeURIComponent(id)}/details`, "PUT", input),
  editFull: (id: string, input: object) => request<void>(`/api/games/${encodeURIComponent(id)}/edit`, "PUT", input),
  editPersonal: (id: string, input: { notes: string; rating: number | null; ratingPercent?: number | null }) =>
    request<void>(`/api/games/${encodeURIComponent(id)}/personal`, "PUT", input),
  editPlaytime: (id: string, playtimeSeconds: number | null, adjustmentSeconds: number | null = null) =>
    request<void>(`/api/games/${encodeURIComponent(id)}/playtime`, "PUT", { playtimeSeconds, adjustmentSeconds }),
  categorizeGames: (gameIds: string[], category: string) =>
    request<void>("/api/games/category", "PUT", { gameIds, category }),
  loadProviders: () => request<ProviderCapability[]>("/api/providers"),
  saveArtworkCredentials: (provider: ArtworkProvider, secret: string, clientId?: string) =>
    request<void>(`/api/artwork/credentials/${provider}`, "PUT", { secret, clientId }),
  removeArtworkCredentials: (provider: ArtworkProvider) =>
    request<void>(`/api/artwork/credentials/${provider}`, "DELETE"),
  loadArtworkPreferences: (signal?: AbortSignal) =>
    request<ArtworkPreferences>("/api/artwork/preferences", "GET", undefined, signal),
  saveArtworkPreferences: (preferences: ArtworkPreferences) =>
    request<void>("/api/artwork/preferences", "PUT", preferences),
  findIgdbMatches: (id: string, search?: string) => request<IgdbMatch[]>(`/api/games/${encodeURIComponent(id)}/igdb/matches${search ? `?search=${encodeURIComponent(search)}` : ""}`),
  previewIgdb: (id: string, matchId: number) => request<{ description: string | null; releaseDate: string | null; developers: string[]; publishers: string[]; genres: string[] }>(`/api/games/${encodeURIComponent(id)}/igdb/preview/${matchId}`),
  setIgdbMatch: (id: string, igdbId: number | null) => request<void>(`/api/games/${encodeURIComponent(id)}/igdb/match`, "PUT", { igdbId }),
  findArtwork: (id: string, slot: ArtworkSlot, provider: ArtworkProvider, signal: AbortSignal) =>
    request<ArtworkCandidate[]>(`${artworkPath(id, slot)}/options?provider=${provider}`, "GET", undefined, signal),
  selectArtwork: (id: string, slot: ArtworkSlot, provider: ArtworkProvider, url: string) =>
    request<void>(artworkPath(id, slot), "PUT", { provider, url }),
  uploadArtwork: (id: string, slot: ArtworkSlot, file: File) =>
    request<void>(`${artworkPath(id, slot)}/upload`, "PUT", file),
  resetArtwork: (id: string, slot: ArtworkSlot) => request<void>(artworkPath(id, slot), "DELETE"),
  enrichMetadata: (provider: MetadataProvider, gameIds: string[], signal: AbortSignal) =>
    request<MetadataEnrichmentResult>(`/api/providers/${provider}/enrich`, "POST", { gameIds }, signal),
  enrichGameFromSteam: (id: string, storeReference?: string) =>
    request<MetadataEnrichmentResult>(`/api/games/${encodeURIComponent(id)}/metadata/steam`, "POST", { storeReference }),
  loadSteam: () => request<SteamStatus>("/api/sources/steam"),
  syncSteam: () => request<{ added: number; updated: number; imported: number; libraryPrivate: boolean }>("/api/sources/steam/sync", "POST"),
  disconnectSteam: () => request<void>("/api/sources/steam", "DELETE"),
  loadStore: (provider: AccountStore) => request<StoreStatus>(`/api/sources/${provider}`),
  loadLibraryRevision: (signal: AbortSignal) =>
    request<{ revision: number; gogActivitySyncing: boolean; providerSyncs: Record<string, { state: string; changedAt: string; message: string | null }> }>("/api/library/revision", "GET", undefined, signal),
  connectStore: (provider: AccountStore, code: string) =>
    request<StoreImportResult>(`/api/sources/${provider}/connect`, "POST", { code }),
  syncStore: (provider: AccountStore) => request<StoreImportResult>(`/api/sources/${provider}/sync`, "POST"),
  disconnectStore: (provider: AccountStore) => request<void>(`/api/sources/${provider}`, "DELETE"),
  syncStoreActivity: (provider: AccountStore, gameId: string, copyId: string) =>
    request<void>(`/api/sources/${provider}/achievements/${encodeURIComponent(gameId)}/${encodeURIComponent(copyId)}`, "POST"),
};
