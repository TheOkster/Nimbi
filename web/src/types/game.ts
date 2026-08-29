export type CopyFormat = "Digital" | "Physical";
export type LibrarySort = "RecentlyAdded" | "Title" | "Playtime" | "LastPlayed";
export type LibraryView = "grid" | "list";
export type DetailsTab = "overview" | "progress" | "sessions" | "achievements" | "notes";

export interface FilterOption {
  id: string;
  label: string;
}

export interface CatalogItem {
  id: string;
  label: string;
  shortLabel: string;
  iconUrl: string | null;
  sortOrder: number;
  builtIn: boolean;
}

export interface CompletionStatus {
  id: string;
  label: string;
  accent: string;
  sortOrder: number;
  builtIn: boolean;
}

export interface Artwork {
  coverUrl: string | null;
  heroUrl: string | null;
}

export interface AchievementProgress {
  unlocked: number;
  total: number;
}

export interface Achievement {
  id: string;
  name: string;
  description: string;
  unlocked: boolean;
  percentComplete: number;
  unlockedAt: string | null;
}

export interface PlaySession {
  startedAt: string;
  durationMinutes: number;
  note: string | null;
  copyId: string;
  sourceLabel: string;
}

export interface GameCopy {
  id: string;
  source: CatalogItem;
  externalId: string | null;
  platform: CatalogItem;
  storefront: CatalogItem;
  format: CopyFormat | null;
  playtimeMinutes: number;
  lastPlayed: string | null;
  addedAt: string;
  completionPercent: number | null;
  achievements: AchievementProgress | null;
  achievementList: Achievement[];
  playSessions: PlaySession[];
}

export interface LibraryFacets {
  platforms: FilterOption[];
  sources: FilterOption[];
  formats: FilterOption[];
  statuses: FilterOption[];
}

export interface GameSummary {
  id: string;
  title: string;
  artwork: Artwork;
  status: CompletionStatus;
  developers: string[];
  publishers: string[];
  genres: string[];
  releaseDate: string | null;
  playtimeMinutes: number;
  lastPlayed: string | null;
  addedAt: string | null;
  achievements: AchievementProgress | null;
  copies: GameCopy[];
}

export interface GameDetails extends GameSummary {
  completionPercent: number | null;
  notes: string | null;
  rating: number | null;
  tags: string[];
}

export interface LibraryResponse {
  total: number;
  games: GameSummary[];
  facets: LibraryFacets;
}

export interface LibraryQuery {
  search: string;
  platforms: string[];
  sources: string[];
  formats: string[];
  statuses: string[];
  sort: LibrarySort;
}

export interface SteamConnectionStatus {
  connected: boolean;
  importConfigured: boolean;
  personaName: string | null;
  avatarUrl: string | null;
  steamId64: string | null;
  connectedAt: string | null;
  lastSyncedAt: string | null;
  importedGameCount: number | null;
  libraryPrivate: boolean;
}

export interface SteamSyncResult {
  added: number;
  updated: number;
  imported: number;
  syncedAt: string;
  libraryPrivate: boolean;
}

export function primaryCopy(game: Pick<GameSummary, "copies">): GameCopy | undefined {
  return game.copies[0];
}

export function releaseYear(releaseDate: string | null): string | undefined {
  return releaseDate?.slice(0, 4);
}

export function joinList(values: string[]): string {
  return values.join(", ");
}
