import { useEffect, useMemo, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { fetchGame } from "../api/client";
import { CoverArt } from "../components/CoverArt";
import { StatusPill } from "../components/StatusPill";
import {
  formatLastPlayed,
  formatPlaytimeLong,
  formatRating,
  formatReleaseDate
} from "../lib/format";
import type { DetailsTab, GameCopy, GameDetails } from "../types/game";
import { joinList, primaryCopy, releaseYear } from "../types/game";

const tabs: { id: DetailsTab; label: string }[] = [
  { id: "overview", label: "Overview" },
  { id: "progress", label: "Progress" },
  { id: "sessions", label: "Play sessions" },
  { id: "achievements", label: "Achievements" },
  { id: "notes", label: "Notes" }
];

export function GameDetailsPage() {
  const { id } = useParams();
  const [game, setGame] = useState<GameDetails | null>(null);
  const [tab, setTab] = useState<DetailsTab>("overview");
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!id) return;
    let cancelled = false;
    fetchGame(id)
      .then((result) => {
        if (!cancelled) {
          setGame(result);
          setError(null);
        }
      })
      .catch((reason: Error) => {
        if (!cancelled) setError(reason.message);
      });
    return () => {
      cancelled = true;
    };
  }, [id]);

  if (error) {
    return (
      <div className="app-shell">
        <main className="details-content">
          <p className="error-state">{error}</p>
          <Link className="back-link" to="/">
            ←  Game Library
          </Link>
        </main>
      </div>
    );
  }

  if (!game) {
    return (
      <div className="app-shell">
        <main className="details-content">
          <p className="loading-state">Loading game…</p>
        </main>
      </div>
    );
  }

  const copy = primaryCopy(game);
  const year = releaseYear(game.releaseDate);
  const platforms = [...new Set(game.copies.map((item) => item.platform.label))];
  const formats = [...new Set(game.copies.map((item) => item.format).filter(Boolean))];
  const hero = game.artwork.heroUrl ?? game.artwork.coverUrl;
  const completion = game.completionPercent ?? 0;

  return (
    <div className="app-shell">
      <aside className="details-sidebar">
        <Link className="back-link" to="/">
          ←  Game Library
        </Link>
        <div className="details-cover">
          <CoverArt game={game} />
        </div>
        <div className="game-identity">
          <h2>{game.title}</h2>
          <p>
            {[copy?.platform.label, year].filter(Boolean).join("  ·  ")}
          </p>
        </div>
        <StatusPill status={game.status} />
        <nav className="details-nav" aria-label="Game details">
          <p>GAME DETAILS</p>
          {tabs.map((item) => (
            <button
              key={item.id}
              type="button"
              className={tab === item.id ? "is-active" : ""}
              onClick={() => setTab(item.id)}
            >
              {item.label}
            </button>
          ))}
        </nav>
      </aside>
      <main className="details-content">
        <section className="hero">
          {hero ? <img src={hero} alt="" /> : <CoverArt game={game} className="hero-fallback" />}
          <div className="hero-gradient" />
          <div className="hero-content">
            <div className="hero-identity">
              <p className="hero-kicker">
                {[game.publishers[0]?.toUpperCase(), year].filter(Boolean).join("  ·  ")}
              </p>
              <h1>{game.title}</h1>
              <div className="hero-tags">
                {platforms.map((label) => (
                  <span className="pill" key={label}>
                    {label}
                  </span>
                ))}
                {game.genres[0] && <span className="pill">{game.genres[0]}</span>}
                {formats.map((label) => (
                  <span className="pill" key={label}>
                    {label}
                  </span>
                ))}
              </div>
            </div>
            <div className="hero-actions">
              <button className="primary-btn" type="button">
                Continue Playing
              </button>
              <button className="ghost-btn" type="button">
                Edit Game
              </button>
              <button className="ghost-btn" type="button" aria-label="More actions">
                •••
              </button>
            </div>
          </div>
        </section>

        {(tab === "overview" || tab === "progress") && (
          <div className="details-body">
            <div className="stack">
              <section className="panel">
                <div className="panel-header">
                  <h2>Progress Overview</h2>
                  <button className="panel-link" type="button" onClick={() => setTab("progress")}>
                    View progress
                  </button>
                </div>
                <div className="metrics">
                  <div className="metric">
                    <strong>{game.completionPercent == null ? "—" : `${game.completionPercent}%`}</strong>
                    <span>Completion</span>
                  </div>
                  <div className="metric">
                    <strong>{formatPlaytimeLong(game.playtimeMinutes)}</strong>
                    <span>Playtime</span>
                  </div>
                  <div className="metric">
                    <strong>
                      {game.achievements
                        ? `${game.achievements.unlocked} / ${game.achievements.total}`
                        : "—"}
                    </strong>
                    <span>Trophies</span>
                  </div>
                  <div className="metric">
                    <strong>{formatLastPlayed(game.lastPlayed)}</strong>
                    <span>Last played</span>
                  </div>
                </div>
                <div className="progress-bar">
                  <span style={{ width: `${completion}%` }} />
                </div>
              </section>
              {tab === "overview" && (
                <section className="panel">
                  <div className="panel-header">
                    <h2>Game Information</h2>
                  </div>
                  <dl className="info-grid">
                    <div className="info-row">
                      <dt>Developer</dt>
                      <dd>{joinList(game.developers) || "—"}</dd>
                    </div>
                    <div className="info-row">
                      <dt>Publisher</dt>
                      <dd>{joinList(game.publishers) || "—"}</dd>
                    </div>
                    <div className="info-row">
                      <dt>Release date</dt>
                      <dd>{formatReleaseDate(game.releaseDate)}</dd>
                    </div>
                    <div className="info-row">
                      <dt>Genre</dt>
                      <dd>{joinList(game.genres) || "—"}</dd>
                    </div>
                    <div className="info-row">
                      <dt>Platform</dt>
                      <dd>{platforms.join(", ") || "—"}</dd>
                    </div>
                    <div className="info-row">
                      <dt>Format</dt>
                      <dd>{formats.join(", ") || "Unknown"}</dd>
                    </div>
                  </dl>
                </section>
              )}
            </div>
            {tab === "overview" && (
              <div className="stack">
                <NotesPanel game={game} />
                <CopiesPanel copies={game.copies} />
                <AchievementsPanel game={game} />
              </div>
            )}
          </div>
        )}

        {tab === "sessions" && <SessionsPanel copies={game.copies} />}
        {tab === "achievements" && <AchievementsPanel game={game} />}
        {tab === "notes" && <NotesPanel game={game} />}
      </main>
    </div>
  );
}

function NotesPanel({ game }: { game: GameDetails }) {
  return (
    <section className="panel">
      <div className="panel-header">
        <h2>Personal Notes</h2>
      </div>
      <p className="notes-copy">{game.notes ?? "No notes yet."}</p>
      {game.rating !== null && (
        <div className="rating-row">
          <span>MY RATING</span>
          <strong>{formatRating(game.rating)}</strong>
        </div>
      )}
      <div className="personal-tags">
        {game.tags.map((tag) => (
          <span className="pill" key={tag}>
            {tag}
          </span>
        ))}
      </div>
    </section>
  );
}

function CopiesPanel({ copies }: { copies: GameCopy[] }) {
  return (
    <section className="panel">
      <div className="panel-header">
        <h2>Owned copies</h2>
      </div>
      {copies.map((copy) => (
        <div className="achievement-row" key={copy.id}>
          <div>
            <p>
              {copy.platform.label} · {copy.storefront.label}
            </p>
            <small>
              {copy.source.label}
              {copy.externalId ? ` · ${copy.externalId}` : ""}
              {copy.format ? ` · ${copy.format}` : ""}
            </small>
          </div>
        </div>
      ))}
    </section>
  );
}

function SessionsPanel({ copies }: { copies: GameCopy[] }) {
  const sessions = copies.flatMap((copy) => copy.playSessions);

  return (
    <section className="panel">
      <div className="panel-header">
        <h2>Play sessions</h2>
      </div>
      {sessions.length === 0 && <p className="notes-copy">No play sessions logged yet.</p>}
      {sessions.map((session) => (
        <div className="achievement-row" key={`${session.copyId}-${session.startedAt}`}>
          <div>
            <p>{formatLastPlayed(session.startedAt)}</p>
            <small>
              {session.sourceLabel} · {formatPlaytimeLong(session.durationMinutes)}
              {session.note ? ` — ${session.note}` : ""}
            </small>
          </div>
        </div>
      ))}
    </section>
  );
}

function AchievementsPanel({ game }: { game: GameDetails }) {
  const achievements = useMemo(
    () => game.copies.flatMap((copy) => copy.achievementList.map((item) => ({ copy, item }))),
    [game.copies]
  );
  const percent = game.achievements
    ? Math.round((game.achievements.unlocked / game.achievements.total) * 100)
    : 0;

  return (
    <section className="panel">
      <div className="panel-header">
        <h2>Achievements</h2>
        <span className="panel-link">
          {game.achievements
            ? `${game.achievements.unlocked} / ${game.achievements.total}`
            : "—"}
        </span>
      </div>
      <div className="progress-bar thin">
        <span style={{ width: `${percent}%` }} />
      </div>
      {achievements.map(({ copy, item }) => (
        <div className="achievement-row" key={`${copy.id}-${item.id}`}>
          <span className="achievement-icon">{item.unlocked ? "🏆" : "◇"}</span>
          <div>
            <p>{item.name}</p>
            <small>
              {copy.source.label}
              {" · "}
              {item.unlocked
                ? `Unlocked ${item.unlockedAt ? formatLastPlayed(item.unlockedAt) : ""}`.trim()
                : `${item.percentComplete}% complete`}
            </small>
          </div>
        </div>
      ))}
    </section>
  );
}
