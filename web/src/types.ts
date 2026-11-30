export type CatalogItem = {
  id: string;
  label: string;
  sortOrder: number;
};

export type PlatformCatalogItem = {
  id: string;
  label: string;
  shortLabel: string;
  iconUrl: string | null;
  builtIn: boolean;
};

type CompletionStatus = CatalogItem & { accent: string };

export type LibraryCatalog = {
  platforms: PlatformCatalogItem[];
  sources: CatalogItem[];
  storefronts: CatalogItem[];
  statuses: CompletionStatus[];
  formats: CatalogItem[];
  tags: CatalogItem[];
  categories: CatalogItem[];
};

export const UNKNOWN_STOREFRONT_ID = "unknown-storefront";

export function libraryStatus(catalog: LibraryCatalog, id: string) {
  return catalog.statuses.find((status) => status.id === id)
    ?? { id, label: id, accent: "#A7AFBA" };
}

export function platformLabels(game: Pick<LibraryGame, "platforms">) {
  return game.platforms.map(({ label }) => label).join(", ") || "Unspecified";
}
export type GameSource = string;

export type ProviderGameId = {
  providerId: GameSource;
  externalId: string;
};

export function providerGameId(game: LibraryGame, providerId: GameSource) {
  return game.providerIds.find((entry) => entry.providerId === providerId);
}

export function steamCopyAppIds(game: LibraryGame) {
  return [...new Set(game.providerIds.flatMap(({ providerId, externalId }) => {
    const appId = Number(externalId);
    return providerId === "steam" && /^\d+$/.test(externalId) && appId > 0 && appId <= 0xFFFFFFFF ? [appId] : [];
  }))];
}

export type Achievement = {
  id: string;
  name: string;
  description: string;
  unlocked: boolean;
  hidden?: boolean;
  percentComplete?: number | null;
  unlockTime: number;
};

export type CopyFormat = string;

export type LibraryGame = {
  id: string;
  providerIds: ProviderGameId[];
  storeCopies: { sourceId: string; externalId: string | null; storefrontId: string; providerData: Record<string, unknown> }[];
  name: string;
  sortTitle: string | null;
  primaryCopyId?: string;
  platforms: PlatformCatalogItem[];
  copyPlatforms: PlatformCatalogItem[];
  otherCopies?: { platformId: string; platformLabel: string; sourceId: string; sourceLabel: string }[];
  nintendoContent?: { id: string; platform: string; dlc: boolean; upgrade: boolean }[];
  humblePurchaseStores?: string[];
  source: GameSource;
  storefrontId: string;
  format: CopyFormat | null;
  statusId: string;
  playtimeSeconds: number;
  manualPlaytimeSeconds?: number | null;
  playtimeAdjustmentSeconds?: number | null;
  playtimeTwoWeeksSeconds?: number | null;
  cover: string;
  hero: string;
  selectedArtwork?: { coverUrl: string | null; heroUrl: string | null };
  addedAt: string;
  lastPlayed?: string | null;
  category: string;
  tags: string[];
  notes: string;
  rating: number;
  developer?: string | null;
  publisher?: string | null;
  releaseDate?: string | null;
  genre?: string | null;
  description?: string | null;
  igdbId?: number | null;
  igdbRating?: number | null;
  personalRatingPercent?: number | null;
  series?: string | null;
  ageRating?: string | null;
  criticRating?: number | null;
  communityRating?: number | null;
  igdbMetadataComplete?: boolean;
  steamAppId?: number | null;
  steamMetadataAppId?: number | null;
  igdbStoreLinks?: { store: string; url: string; externalId: string | null }[] | null;
  artworks?: string[];
  screenshots?: string[];
  achievementProgress?: { unlocked: number; total: number } | null;
  achievements: Achievement[];
};

export type AppNotification = {
  id: string;
  kind: "account" | "system";
  title: string;
  message: string;
  createdAt: number;
  read: boolean;
};

export function gameKey(game: Pick<LibraryGame, "id">) {
  return game.id;
}

