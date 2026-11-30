import { useMemo, useState, type CSSProperties } from "react";
import Artwork from "./Artwork";
import ArtworkPicker from "./ArtworkPicker";
import { api } from "./api/client";
import GameAchievementsPage from "./GameAchievementsPage";
import GameActivityPanel from "./detail/GameActivityPanel";
import GameDetailsEditor from "./detail/GameDetailsEditor";
import Icon from "./Icon";
import { useConnections } from "./context/ConnectionsContext";
import { useErrors } from "./context/ErrorContext";
import { useLibrary } from "./context/LibraryContext";
import { getStoreAccount, storeAccountActions } from "./lib/storeAccounts";
import { useRoute } from "./routing/RouteContext";
import { ratingToneClass } from "./lib/rating";
import { libraryStatus, platformLabels, type LibraryGame } from "./types";
import unlockedIcon from "./assets/figma/achievement-unlocked.svg";
import lockedIcon from "./assets/figma/achievement-in-progress.svg";
import openAchievementsIcon from "./assets/figma/achievement-open.svg";
import backToLibraryIcon from "./assets/figma/back-to-library.svg";

function displayReleaseDate(value?: string | null) {
  if (!value) return "Unknown";
  const parsed = new Date(/^\d{4}-\d{2}-\d{2}$/.test(value) ? `${value}T00:00:00Z` : value);
  if (Number.isNaN(parsed.getTime())) return value;
  return new Intl.DateTimeFormat(undefined, {
    year: "numeric",
    month: "long",
    day: "numeric",
    timeZone: "UTC",
  }).format(parsed);
}


export default function DetailPage({ game, refresh }: { game: LibraryGame; refresh: () => Promise<void> }) {
  const { providers, stores } = useConnections();
  const { catalog, reload } = useLibrary();
  const status = libraryStatus(catalog, game.statusId);
  const { reportError } = useErrors();
  const { goToLibrary, openSettings } = useRoute();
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
  const personalRating = game.personalRatingPercent ?? (game.rating ? game.rating * 20 : null);
  const screenshots = [...new Set(game.screenshots ?? [])];
  const artworks = [...new Set(game.artworks ?? [])];
  const hasMedia = screenshots.length > 0 || artworks.length > 0;
  const releaseDate = displayReleaseDate(game.releaseDate);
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

  const safeHero = (game.hero || game.cover).replace(/["\\]/g, "");

  return (
    <main
      className="site-shell detail-page"
      style={{ "--hero-image": `url("${safeHero}")` } as CSSProperties}
    >
      <aside className="glass-sidebar detail-sidebar compact-detail-rail">
        <strong className="library-brand">Nimbi</strong>
        <button className="rail-link active" onClick={goToLibrary}><Icon name="book" /><span>Library</span></button>
        <button className="rail-link rail-settings" onClick={openSettings}><Icon name="settings" /><span>Settings</span></button>
      </aside>

      <section className="detail-content">
        <div className="detail-ambient" aria-hidden="true" />
        {editOpen ? (
          <GameDetailsEditor game={game} catalog={catalog} storefrontLabel={storefrontLabel}
            saving={saving} saveChanges={saveChanges} close={() => setEditOpen(false)} openArtwork={() => setArtworkOpen(true)} />
        ) : detailView === "achievements" ? (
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
              <button className="detail-back-to-library" type="button" onClick={goToLibrary}><img src={backToLibraryIcon} alt="" />Back to library</button>
              <Artwork game={game} className="detail-cover" alt={`${game.name} cover`} />
              <div className="hero-copy">
                <h1>{game.name}</h1>
                <p>{platformLabels(game)}{game.format && ` · ${game.format}`}</p>
                <div className="tag-row"><span style={{ color: status.accent }}><i style={{ backgroundColor: status.accent }} />{status.label}</span></div>
              </div>
              <div className="hero-actions">
                <button onClick={() => setEditOpen(true)}><Icon name="edit" />Edit game</button>
              </div>
            </header>

            <div className="details-grid">
              <div className="details-primary">

                <section className="glass-panel synopsis-panel">
                  <header>
                    <div>
                      <h2>Description</h2>
                    </div>
                  </header>
                  <p className={game.description ? "" : "muted-copy"}>
                    {game.description || "No description is available yet."}
                  </p>
                </section>

                <section className="glass-panel info-panel release-panel">
                  <header>
                    <div>
                      <h2>Game Metadata</h2>
                    </div>
                  </header>
                  <dl>
                    <div className="info-column">
                      <Info label="Developer" value={game.developer || "Unknown"} />
                      <Info label="Publisher" value={game.publisher || "Unknown"} />
                      <Info label="Release date" value={releaseDate} />
                      <Info label="Series" value={game.series || "Unknown"} />
                      <Info label="Age Rating" value={game.ageRating || "Unknown"} />
                    </div>
                    <div className="info-column">
                      <Info label="Genre" value={game.genre || "Unknown"} />
                      <Info label="Format" value={game.format || "Unknown"} />
                      <Info label="Critic Rating" value={game.criticRating != null ? `${game.criticRating} / 100` : "Unrated"} score={game.criticRating} />
                      <Info label="Community Rating" value={game.communityRating != null ? `${game.communityRating} / 100` : "Unrated"} score={game.communityRating} />
                    </div>
                  </dl>
                </section>

                {hasMedia && (
                  <section className="glass-panel media-panel">
                    <header>
                      <div>
                        <h2>Screenshots & Artwork</h2>
                      </div>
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
                <GameActivityPanel game={game} />
                <section className={`glass-panel overview-rating ${ratingToneClass(personalRating)}`}><div className="overview-rating-heading"><h2>My Rating</h2><span className={`rating-score ${ratingToneClass(personalRating)}`}>{personalRating != null ? `${personalRating} / 100` : "Unrated"}</span></div><div className="overview-rating-scale" role="group" aria-label="Set your rating">{Array.from({ length: 20 }, (_, index) => { const value = (index + 1) * 5; return <button key={value} type="button" disabled={saving} aria-label={`Rate ${value} out of 100`} aria-pressed={personalRating === value} className={personalRating != null && personalRating >= value ? "filled" : ""} onClick={() => void saveChanges(() => api.editPersonal(game.id, { notes: game.notes, rating: Math.round(value / 20), ratingPercent: value }), () => {})} />; })}</div>{personalRating != null && <button className="rating-clear" type="button" disabled={saving} onClick={() => void saveChanges(() => api.editPersonal(game.id, { notes: game.notes, rating: null, ratingPercent: null }), () => {})}>Clear rating</button>}</section>
                <section className="glass-panel overview-tags"><h2>Tags</h2><div className="tag-row">{game.tags.length ? game.tags.map(tag => <span key={tag}>{tag}</span>) : <span>No tags</span>}</div></section>
                <section className="glass-panel overview-achievements">
                  <button onClick={() => setDetailView("achievements")} aria-label={`View achievements, ${achievementMetric}`}><strong>Achievements</strong><span>{achievementMetric}<img src={openAchievementsIcon} alt="" /></span></button>
                  {achievements.length > 0 && <div className="overview-achievement-progress" role="progressbar" aria-label="Achievement completion" aria-valuemin={0} aria-valuemax={achievements.length} aria-valuenow={unlockedCount}><i style={{ width: `${unlockedCount / achievements.length * 100}%` }} /></div>}
                  <div className="overview-achievement-list">{achievements.slice(0, 3).map(item => <div className="overview-achievement" key={item.id}><img src={item.unlocked ? unlockedIcon : lockedIcon} alt="" /><span>{item.hidden && !item.unlocked ? "Hidden achievement" : item.name}</span><small>{item.unlocked ? "Unlocked" : "Locked"}</small></div>)}</div>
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

    </main>
  );
}

function Info({ label, value, score }: { label: string; value: string; score?: number | null }) {
  return <div><dt>{label}</dt><dd className={score != null ? `rating-score ${ratingToneClass(score)}` : undefined}>{value}</dd></div>;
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
      <div className="media-grid">
        {images.map((url, index) => (
          <button key={url} onClick={() => onOpen(url)}>
            <img src={url} alt={`${gameName} ${title.toLowerCase()} ${index + 1}`} />
            <span>View image</span>
          </button>
        ))}
      </div>
      <div className="media-group-heading"><strong>{title}</strong></div>
    </div>
  );
}
