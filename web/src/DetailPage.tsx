import { CSSProperties, FormEvent, useEffect, useMemo, useState } from "react";
import Artwork from "./Artwork";
import ArtworkPicker from "./ArtworkPicker";
import { api } from "./api/client";
import GameAchievementsPage from "./GameAchievementsPage";
import Icon from "./Icon";
import SteamMetadata from "./SteamMetadata";
import { useConnections } from "./context/ConnectionsContext";
import { useErrors } from "./context/ErrorContext";
import { useLibrary } from "./context/LibraryContext";
import { formatGamePlaytime, formatPlaytime } from "./lib/formatPlaytime";
import { useRoute } from "./routing/RouteContext";
import { libraryStatus, platformKey, providerGameId, type LibraryGame } from "./types";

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
  const { steam, stores } = useConnections();
  const { catalog, reload } = useLibrary();
  const status = libraryStatus(catalog, game.statusId);
  const steamId = providerGameId(game, "steam")?.externalId;
  const { reportError } = useErrors();
  const { goToLibrary } = useRoute();
  const [draft, setDraft] = useState(game);
  const draftStatus = libraryStatus(catalog, draft.statusId);
  const storefrontLabel = catalog.storefronts.find(({ id }) => id === game.storefrontId)?.label ?? game.storefrontId;
  const [editOpen, setEditOpen] = useState(false);
  const [artworkOpen, setArtworkOpen] = useState(false);
  const [detailView, setDetailView] = useState<"overview" | "achievements">("overview");
  const [personalEditing, setPersonalEditing] = useState(false);
  const [personalNotes, setPersonalNotes] = useState(game.notes);
  const [personalRating, setPersonalRating] = useState(game.rating);
  const [selectedMedia, setSelectedMedia] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (!personalEditing) {
      setPersonalNotes(game.notes);
      setPersonalRating(game.rating);
    }
  }, [game, personalEditing]);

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
  const store = game.source === "epic" || game.source === "gog" || game.source === "playstation" ? game.source : null;
  const storeConnection = store && stores[store]?.connected ? stores[store] : null;
  const storeCopyId = storeConnection ? game.primaryCopyId : undefined;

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

  function saveEditor(event: FormEvent) {
    event.preventDefault();
    void saveChanges(() => api.editGame(game.id, {
      copyId: draft.primaryCopyId ?? null, platformId: draft.platformId ?? "",
      storefrontId: draft.storefrontId, format: draft.format === "Unknown" ? null : draft.format,
      statusId: draft.statusId, category: draft.category, tags: draft.tags,
    }), () => setEditOpen(false));
  }

  function savePersonalDetails() {
    void saveChanges(() => api.editPersonal(game.id, {
      notes: personalNotes, rating: personalRating,
    }), () => setPersonalEditing(false));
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
          <p>{game.source === "steam" && <Icon name="steam" />}{game.platform} · {game.format}</p>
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
            syncLabel={store === "playstation" ? "Sync PlayStation trophies" : store === "gog" ? "Sync GOG activity" : "Sync Epic achievements"}
            onSync={store && storeCopyId ? () => {
              void saveChanges(() => api.syncStoreActivity(store, game.id, storeCopyId), () => {});
            } : undefined}
          />
        ) : (
          <>
        <header className="detail-hero" id="overview">
          <div className="hero-copy">
            <p>{game.platform} · In your library</p>
            <h1>{game.name}</h1>
            <div className="tag-row">
              <span style={{ color: status.accent }}>{status.label}</span>
              {game.category !== "Uncategorized" && <span>{game.category}</span>}
              <span>{game.format}</span>
              {game.tags.map((tag) => <span key={tag}>{tag}</span>)}
            </div>
          </div>
          <div className="hero-actions">
            {steamId && (
              <button className="primary-action" onClick={() => openExternal(`steam://run/${encodeURIComponent(steamId)}`)}>
                Continue Playing
              </button>
            )}
            <button onClick={() => {
              setDraft({ ...game, tags: [...game.tags] });
              setEditOpen(true);
            }}>
              <Icon name="edit" />Edit game
            </button>
            <button onClick={() => setArtworkOpen(true)}>Edit artwork</button>
          </div>
        </header>

        <div className="details-grid">
          <div className="details-primary">
            <section className="glass-panel progress-panel">
              <header>
                <h2>Game Activity</h2>
                <span className="runtime-pill">
                  {game.source === "manual" ? "Local record" : `${providerLabel(game.source)} sync`}
                </span>
              </header>
              <div className="metric-grid activity-metrics">
                <Metric value={formatGamePlaytime(game)} label="Playtime" />
                <Metric
                  value={achievementMetric}
                  label="Achievements"
                  onClick={() => setDetailView("achievements")}
                />
                <Metric
                  value={game.playtimeTwoWeeksSeconds ? formatPlaytime(game.playtimeTwoWeeksSeconds) :
                    game.source === "nintendo" ? "Unavailable" : "No recent play"}
                  label="Last two weeks"
                />
                <Metric value={status.label} label="Library status" />
              </div>
              <p className="activity-note">
                {game.source === "manual"
                  ? "This activity reflects the information saved in your local library."
                  : `Available activity comes from ${providerLabel(game.source)}. Nimbi does not invent session history.`}
              </p>
            </section>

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
                <Info label="Primary platform" value={game.platform} />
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
            <section className={`glass-panel notes-panel ${personalEditing ? "editing" : ""}`}>
              <header>
                <div>
                  <p className="panel-kicker">Your library</p>
                  <h2>Notes & Rating</h2>
                </div>
                {!personalEditing && <button onClick={() => setPersonalEditing(true)}>Edit</button>}
              </header>
              {personalEditing ? (
                <div className="personal-editor">
                  <label>
                    Personal notes
                    <textarea
                      autoFocus
                      value={personalNotes}
                      onChange={(event) => setPersonalNotes(event.target.value)}
                      placeholder="Current objectives, build ideas, or anything worth remembering…"
                    />
                  </label>
                  <fieldset>
                    <legend>My rating</legend>
                    <div className="inline-rating">
                      {[1, 2, 3, 4, 5].map((star) => (
                        <button
                          type="button"
                          key={star}
                          aria-label={`Rate ${star} out of 5`}
                          className={star <= personalRating ? "selected" : ""}
                          onClick={() => setPersonalRating(personalRating === star ? 0 : star)}
                        >
                          ★
                        </button>
                      ))}
                    </div>
                  </fieldset>
                  <div className="personal-editor-actions">
                    <button onClick={() => {
                      setPersonalNotes(game.notes);
                      setPersonalRating(game.rating);
                      setPersonalEditing(false);
                    }}>Cancel</button>
                    <button className="primary" disabled={saving} onClick={savePersonalDetails}>Save</button>
                  </div>
                </div>
              ) : (
                <>
                  <p className={game.notes ? "" : "muted-copy"}>
                    {game.notes || "Add notes, objectives, or anything you want to remember."}
                  </p>
                  <small>My rating</small>
                  <div className={`stars ${game.rating ? "" : "unrated"}`}>
                    {[1, 2, 3, 4, 5].map((star) => star <= game.rating ? "★" : "☆").join("")}
                    {!game.rating && <span>Not rated</span>}
                  </div>
                </>
              )}
            </section>

            <section className="glass-panel ownership-panel">
              <header>
                <div>
                  <p className="panel-kicker">Ownership</p>
                  <h2>Library Copy</h2>
                </div>
                <button onClick={() => {
                  setDraft({ ...game, tags: [...game.tags] });
                  setEditOpen(true);
                }}>Edit</button>
              </header>
              <dl>
                <Info label="Platform" value={game.platform} />
                <Info label="Format" value={game.format} />
                <Info label="Status" value={status.label} />
                <Info label="Storefront" value={storefrontLabel} />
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
              {steamId && (
                <button className="source-link" onClick={() => openExternal(`https://store.steampowered.com/app/${encodeURIComponent(steamId)}/`)}>
                  Open Steam store page <Icon name="external" />
                </button>
              )}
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

      {editOpen && (
        <div className="modal-backdrop" onMouseDown={(event) => event.target === event.currentTarget && setEditOpen(false)}>
          <section className="steam-modal edit-modal" role="dialog" aria-modal="true">
            <button className="modal-close" onClick={() => setEditOpen(false)}>×</button>
            <p className="side-kicker">Library record</p>
            <h2>Edit {game.name}</h2>
            <form onSubmit={saveEditor}>
              {draft.primaryCopyId && <div className="edit-row">
                <label>
                  Platform
                  <select
                    value={platformKey(draft)}
                    onChange={(event) => {
                      const platform = catalog.platforms.find(({ id }) => id === event.target.value);
                      if (platform) setDraft({ ...draft, platformId: platform.id, platform: platform.label });
                      else setDraft({ ...draft, platformId: game.platformId, platform: game.platform });
                    }}
                  >
                    {!catalog.platforms.some(({ id }) => id === game.platformId) && (
                      <option value={platformKey(game)}>{game.platform}</option>
                    )}
                    {catalog.platforms.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
                  </select>
                </label>
                <label>
                  Format
                  <select
                    value={draft.format}
                    onChange={(event) => setDraft({ ...draft, format: event.target.value as LibraryGame["format"] })}
                  >
                    <option>Digital</option><option>Physical</option><option>Unknown</option>
                  </select>
                </label>
              </div>}
              {draft.primaryCopyId && <label>
                Storefront
                <select value={draft.storefrontId} onChange={(event) => setDraft({ ...draft, storefrontId: event.target.value })}>
                  {!catalog.storefronts.some(({ id }) => id === game.storefrontId) && (
                    <option value={game.storefrontId}>{storefrontLabel}</option>
                  )}
                  {catalog.storefronts.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
                </select>
              </label>}
              <div className="edit-row">
                <label>
                  Status
                  <select
                    value={draft.statusId}
                    onChange={(event) => setDraft({ ...draft, statusId: event.target.value })}
                  >
                    {!catalog.statuses.some(({ id }) => id === draft.statusId) && (
                      <option value={draft.statusId}>{draftStatus.label}</option>
                    )}
                    {catalog.statuses.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
                  </select>
                </label>
                <label>
                  Category
                  <input
                    value={draft.category}
                    onChange={(event) => setDraft({ ...draft, category: event.target.value })}
                    placeholder="Favorites"
                  />
                </label>
              </div>
              <label>
                Tags
                <input
                  value={draft.tags.join(", ")}
                  onChange={(event) => setDraft({
                    ...draft,
                    tags: event.target.value.split(",").map((tag) => tag.trim()).filter(Boolean),
                  })}
                  placeholder="Story, Cozy, Replay"
                />
              </label>
              <button type="submit" disabled={saving}>Save library details</button>
            </form>
          </section>
        </div>
      )}
    </main>
  );
}

function Metric({
  value,
  label,
  onClick,
}: {
  value: string;
  label: string;
  onClick?: () => void;
}) {
  if (onClick) {
    return (
      <button className="metric metric-link" onClick={onClick}>
        <strong>{value}</strong><span>{label} →</span>
      </button>
    );
  }
  return <div className="metric"><strong>{value}</strong><span>{label}</span></div>;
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
