import { useMemo, useState, type CSSProperties } from "react";
import Artwork from "./Artwork";
import ArtworkPicker from "./ArtworkPicker";
import { api } from "./api/client";
import GameAchievementsPage from "./GameAchievementsPage";
import GameActivityPanel from "./detail/GameActivityPanel";
import GameDetailsEditor from "./detail/GameDetailsEditor";
import GameNotesPanel from "./detail/GameNotesPanel";
import Icon from "./Icon";
import SteamMetadata from "./SteamMetadata";
import { useConnections } from "./context/ConnectionsContext";
import { useErrors } from "./context/ErrorContext";
import { useLibrary } from "./context/LibraryContext";
import { getStoreAccount, storeAccountActions } from "./lib/storeAccounts";
import { useRoute } from "./routing/RouteContext";
import { libraryStatus, platformLabels, providerGameId, type LibraryGame } from "./types";

function providerLabel(source: LibraryGame["source"]) {
  const labels: Record<string, string> = {
    steam: "Steam",
    xbox: "Xbox",
    epic: "Epic Games",
    gog: "GOG",
    playstation: "PlayStation Network",
    ubisoft: "Ubisoft Connect",
    ea: "EA",
    manual: "local",
  };
  return labels[source] || source;
}

function displayReleaseDate(value?: string | null) {
  if (!value) return "Unknown";
  const parsed = new Date(/^\d{4}-\d{2}-\d{2}$/.test(value) ? `${value}T00:00:00Z` : value);
  if (Number.isNaN(parsed.getTime())) return value;
  return new Intl.DateTimeFormat(undefined, {
    year: "numeric",
    month: "short",
    day: "numeric",
    timeZone: "UTC",
  }).format(parsed);
}

function displayLibraryDate(value?: string | null) {
  if (!value) return "Unknown";
  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) return value;
  return new Intl.DateTimeFormat(undefined, {
    year: "numeric",
    month: "short",
    day: "numeric",
  }).format(parsed);
}

export default function DetailPage({ game, refresh }: { game: LibraryGame; refresh: () => Promise<void> }) {
  const { providers, steam, stores } = useConnections();
  const { catalog, reload } = useLibrary();
  const status = libraryStatus(catalog, game.statusId);
  const steamId = providerGameId(game, "steam")?.externalId;
  const storeLinks = useMemo(() => [...new Map([...game.storeCopies.flatMap((copy) => {
    if (copy.sourceId === "steam" && copy.externalId && /^\d+$/.test(copy.externalId))
      return [{ label: "Steam", url: `https://store.steampowered.com/app/${encodeURIComponent(copy.externalId)}/` }];
    const productId = copy.providerData.xboxProductId;
    if (copy.sourceId === "xbox" && typeof productId === "string" && /^[A-Za-z0-9.-]+$/.test(productId))
      return [{ label: "Xbox Store", url: `https://www.xbox.com/games/store/${encodeURIComponent(productId)}` }];
    return [];
  }), ...(game.igdbStoreLinks ?? []).map(({ store, url }) => ({ label: store, url }))]
    .map(link => [link.url, link] as const)).values()], [game.storeCopies, game.igdbStoreLinks]);
  const { reportError } = useErrors();
  const { goToLibrary } = useRoute();
  const storefrontLabel = catalog.storefronts.find(({ id }) => id === game.storefrontId)?.label ?? game.storefrontId;
  const [editOpen, setEditOpen] = useState(false);
  const [artworkOpen, setArtworkOpen] = useState(false);
  const [detailView, setDetailView] = useState<"overview" | "achievements">("overview");
  const [selectedMedia, setSelectedMedia] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const achievements = game.achievements;
  const unlockedCount = useMemo(
    () => achievements.filter((achievement) => achievement.unlocked).length,
    [achievements],
  );
  const achievementMetric = achievements.length ? `${unlockedCount} / ${achievements.length}` : "Unavailable";
  const screenshots = [...new Set(game.screenshots ?? [])];
  const artworks = [...new Set(game.artworks ?? [])];
  const hasMedia = screenshots.length > 0 || artworks.length > 0;
  const releaseDate = displayReleaseDate(game.releaseDate);
  const sourceConnection = game.source === "steam" ? steam : null;
  const provider = providers.find(candidate => candidate.id === game.source);
  const store = getStoreAccount(provider);
  const storeConnection = store && stores[store]?.connected ? stores[store] : null;
  const storeCopyId = storeConnection && provider?.achievementSync ? game.primaryCopyId : undefined;

  async function saveChanges(write: () => Promise<void>, onSaved: () => void) {
    if (saving) return;
    setSaving(true);
    try {
      await write();
      onSaved();
      await Promise.all([refresh(), reload()]);
    } catch (error) {
      reportError(String(error));
    } finally {
      setSaving(false);
    }
  }

  function openExternal(url: string) {
    window.open(url, "_blank", "noopener,noreferrer");
  }

  const safeHero = (game.hero || game.cover).replace(/["\\]/g, "");

  return (
    <main
      className="site-shell detail-page"
      style={{ "--hero-image": `url("${safeHero}")` } as CSSProperties}
    >
      <aside className="glass-sidebar detail-sidebar">
        <button className="back-link" onClick={goToLibrary}><Icon name="back" />Game Library</button>
        <Artwork game={game} className="detail-cover" alt={`${game.name} cover`} />
        <div className="side-identity">
          <h2>{game.name}</h2>
          <p>{game.source === "steam" && <Icon name="steam" />}{platformLabels(game)}{game.format && ` · ${game.format}`}</p>
          <span><i style={{ backgroundColor: status.accent }} />{status.label}</span>
        </div>
        <nav className="detail-nav" aria-label="Game details">
          <small>Game record</small>
          <button
            className={detailView === "overview" ? "active" : ""}
            onClick={() => setDetailView("overview")}
          >
            Overview
          </button>
          <button
            className={detailView === "achievements" ? "active" : ""}
            onClick={() => setDetailView("achievements")}
          >
            <span>Achievements</span>
            <b>{achievements.length ? `${unlockedCount}/${achievements.length}` : "—"}</b>
          </button>
        </nav>
      </aside>

      <section className="detail-content">
        <div className="detail-ambient" aria-hidden="true" />
        {detailView === "achievements" ? (
          <GameAchievementsPage
            game={game}
            achievements={achievements}
            onBackToOverview={() => setDetailView("overview")}
            syncing={saving}
            syncLabel={store ? storeAccountActions(store).activityLabel : undefined}
            onSync={store && storeCopyId ? () => {
              void saveChanges(() => api.syncStoreActivity(store, game.id, storeCopyId), () => {});
            } : undefined}
          />
        ) : (
          <>
            <header className="detail-hero" id="overview">
              <div className="hero-copy">
                <p>{platformLabels(game)} · In your library</p>
                <h1>{game.name}</h1>
                <div className="tag-row">
                  <span style={{ color: status.accent }}>{status.label}</span>
                  {game.category !== "Uncategorized" && <span>{game.category}</span>}
                  {game.format && <span>{game.format}</span>}
                  {game.tags.map((tag) => <span key={tag}>{tag}</span>)}
                </div>
              </div>
              <div className="hero-actions">
                {steamId && (
                  <button className="primary-action" onClick={() => openExternal(`steam://run/${encodeURIComponent(steamId)}`)}>
                    Continue Playing
                  </button>
                )}
                <button onClick={() => setEditOpen(true)}>
                  <Icon name="edit" />Edit game
                </button>
                <button onClick={() => setArtworkOpen(true)}>Edit artwork</button>
              </div>
            </header>

            <div className="details-grid">
              <div className="details-primary">
                <GameActivityPanel game={game} statusLabel={status.label} sourceLabel={providerLabel(game.source)}
                  achievementMetric={achievementMetric} onAchievements={() => setDetailView("achievements")}
                  saving={saving} saveChanges={saveChanges} />

                <section className="glass-panel synopsis-panel">
                  <header>
                    <div>
                      <p className="panel-kicker">Overview</p>
                      <h2>About the Game</h2>
                    </div>
                    {game.igdbId && <span className="runtime-pill">IGDB metadata</span>}
                  </header>
                  <p className={game.description ? "" : "muted-copy"}>
                    {game.description || "No description is available yet."}
                  </p>
                </section>

                <section className="glass-panel info-panel release-panel">
                  <header>
                    <div>
                      <p className="panel-kicker">Release information</p>
                      <h2>Credits & Release</h2>
                    </div>
                    <span>{releaseDate}</span>
                  </header>
                  <dl>
                    <Info label="Developer" value={game.developer || "Unknown"} />
                    <Info label="Publisher" value={game.publisher || "Unknown"} />
                    <Info label="Release date" value={releaseDate} />
                    <Info label="Genres" value={game.genre || "Unknown"} />
                    <Info label="Community rating" value={game.igdbRating ? `${game.igdbRating.toFixed(1)} / 100` : "Unrated"} />
                  </dl>
                </section>

                {hasMedia && (
                  <section className="glass-panel media-panel">
                    <header>
                      <div>
                        <p className="panel-kicker">Media library</p>
                        <h2>Screenshots & Artwork</h2>
                      </div>
                      <span>{screenshots.length + artworks.length} images</span>
                    </header>
                    {!!screenshots.length && (
                      <MediaGroup
                        title="Screenshots"
                        gameName={game.name}
                        images={screenshots}
                        onOpen={setSelectedMedia}
                      />
                    )}
                    {!!artworks.length && (
                      <MediaGroup
                        title="Artwork"
                        gameName={game.name}
                        images={artworks}
                        onOpen={setSelectedMedia}
                      />
                    )}
                  </section>
                )}
              </div>

              <div className="details-secondary">
                <GameNotesPanel game={game} saving={saving} saveChanges={saveChanges} />

                <section className="glass-panel ownership-panel">
                  <header>
                    <div>
                      <p className="panel-kicker">Ownership</p>
                      <h2>Library Copy</h2>
                    </div>
                    <button onClick={() => setEditOpen(true)}>Edit</button>
                  </header>
                  <dl>
                    <Info label="Platforms" value={platformLabels(game)} />
                    <Info label="Format" value={game.format ?? "Unspecified"} />
                    <Info label="Status" value={status.label} />
                    <Info label="Storefront" value={storefrontLabel} />
                    {game.humblePurchaseStores && game.humblePurchaseStores.length > 0 &&
                      <Info label="Humble purchase" value={game.humblePurchaseStores.join(", ")} />}
                    {game.nintendoContent?.map(copy => (
                      <Info key={copy.id} label={copy.platform}
                        value={[copy.dlc && "DLC owned", copy.upgrade && "Upgrade owned"].filter(Boolean).join(" · ")} />
                    ))}
                    <Info label="Category" value={game.category} />
                    <Info label="Added to Nimbi" value={displayLibraryDate(game.addedAt)} />
                    {game.source !== "nintendo" && <Info
                      label="Connected account"
                      value={sourceConnection?.personaName || sourceConnection?.steamId64 ||
                        (storeConnection && (storeConnection.displayName || `${providerLabel(game.source)} account`)) ||
                        (game.source === "manual" ? "Local library" : "Not linked")}
                    />}
                  </dl>
                  <div className="tag-row">
                    {(game.tags.length ? game.tags : ["No tags"]).map((tag) => <span key={tag}>{tag}</span>)}
                  </div>
                </section>

                <section className="glass-panel provenance-panel">
                  <header>
                    <div>
                      <p className="panel-kicker">Data provenance</p>
                      <h2>Metadata Sources</h2>
                    </div>
                  </header>
                  <div className="source-record">
                    <span className="source-record-mark">{game.source === "steam" ? <Icon name="steam" /> : providerLabel(game.source).slice(0, 1)}</span>
                    <div>
                      <strong>{game.source === "manual" ? "Manual library record" : `${providerLabel(game.source)} library import`}</strong>
                      <small>Ownership, platform and available activity</small>
                    </div>
                  </div>
                  <div className="source-record">
                    <span className={`source-record-mark ${game.igdbId ? "igdb" : ""}`}>IG</span>
                    <div>
                      <strong>{game.igdbId ? "IGDB enriched metadata" : "No IGDB match"}</strong>
                      {game.igdbId && <small>Record #{game.igdbId} · description, release data and media</small>}
                    </div>
                  </div>
                  <SteamMetadata game={game} refresh={() => Promise.all([refresh(), reload()])} />
                  <dl>
                    <Info label="Nimbi ID" value={game.id} />
                    {game.providerIds.map(({ providerId, externalId }) => (
                      <Info key={JSON.stringify([providerId, externalId])} label={`${providerLabel(providerId)} ID`} value={externalId} />
                    ))}
                    <Info label="Last provider sync" value={displayLibraryDate(sourceConnection?.lastSyncedAt ?? storeConnection?.lastSyncedAt)} />
                    <Info label="Achievement source" value={achievements.length ? providerLabel(game.source) : "Unavailable"} />
                  </dl>
                  {storeLinks.map(({ label, url }) => (
                    <button key={url} className="source-link" onClick={() => openExternal(url)}>
                      Open {label} store page <Icon name="external" />
                    </button>
                  ))}
                </section>
              </div>
            </div>
          </>
        )}
      </section>

      {selectedMedia && (
        <div className="media-viewer" onMouseDown={(event) => event.target === event.currentTarget && setSelectedMedia(null)}>
          <button aria-label="Close media viewer" onClick={() => setSelectedMedia(null)}>×</button>
          <img src={selectedMedia} alt={`${game.name} full-size media`} />
        </div>
      )}

      {artworkOpen && <ArtworkPicker game={game} close={() => setArtworkOpen(false)}
        refresh={() => Promise.all([refresh(), reload()])} />}

      {editOpen && <GameDetailsEditor game={game} catalog={catalog} storefrontLabel={storefrontLabel}
        saving={saving} saveChanges={saveChanges} close={() => setEditOpen(false)} />}
    </main>
  );
}

function Info({ label, value }: { label: string; value: string }) {
  return <div><dt>{label}</dt><dd>{value}</dd></div>;
}

function MediaGroup({
  title,
  gameName,
  images,
  onOpen,
}: {
  title: string;
  gameName: string;
  images: string[];
  onOpen: (url: string) => void;
}) {
  return (
    <div className="media-group">
      <div className="media-group-heading"><strong>{title}</strong><span>{images.length}</span></div>
      <div className="media-grid">
        {images.map((url, index) => (
          <button key={url} onClick={() => onOpen(url)}>
            <img src={url} alt={`${gameName} ${title.toLowerCase()} ${index + 1}`} />
            <span>View image</span>
          </button>
        ))}
      </div>
    </div>
  );
}
