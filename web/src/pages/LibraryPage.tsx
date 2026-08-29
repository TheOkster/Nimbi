import { useEffect, useMemo, useState } from "react";
import { fetchLibrary } from "../api/client";
import { GameCard } from "../components/GameCard";
import { GlassGameCard } from "../components/GlassGameCard";
import { LibraryHeader } from "../components/LibraryHeader";
import { Sidebar } from "../components/Sidebar";
import type { LibraryFacets, LibrarySort, LibraryView, GameSummary } from "../types/game";

function toggleValue(values: string[], id: string): string[] {
  return values.includes(id) ? values.filter((value) => value !== id) : [...values, id];
}

export function LibraryPage() {
  const [search, setSearch] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");
  const [platforms, setPlatforms] = useState<string[]>([]);
  const [sources, setSources] = useState<string[]>([]);
  const [formats, setFormats] = useState<string[]>([]);
  const [statuses, setStatuses] = useState<string[]>([]);
  const [sort, setSort] = useState<LibrarySort>("RecentlyAdded");
  const [view, setView] = useState<LibraryView>("grid");
  const [games, setGames] = useState<GameSummary[]>([]);
  const [facets, setFacets] = useState<LibraryFacets | null>(null);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    const handle = window.setTimeout(() => setDebouncedSearch(search), 180);
    return () => window.clearTimeout(handle);
  }, [search]);

  const query = useMemo(
    () => ({ search: debouncedSearch, platforms, sources, formats, statuses, sort }),
    [debouncedSearch, platforms, sources, formats, statuses, sort]
  );

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    fetchLibrary(query)
      .then((result) => {
        if (cancelled) return;
        setGames(result.games);
        setFacets(result.facets);
        setTotal(result.total);
        setError(null);
      })
      .catch((reason: Error) => {
        if (!cancelled) setError(reason.message);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [query, reloadToken]);

  const onToggle = (group: "platforms" | "sources" | "formats" | "statuses", id: string) => {
    if (group === "platforms") setPlatforms((current) => toggleValue(current, id));
    if (group === "sources") setSources((current) => toggleValue(current, id));
    if (group === "formats") setFormats((current) => toggleValue(current, id));
    if (group === "statuses") setStatuses((current) => toggleValue(current, id));
  };

  const onClear = () => {
    setSearch("");
    setPlatforms([]);
    setSources([]);
    setFormats([]);
    setStatuses([]);
  };

  return (
    <div className="app-shell">
      <Sidebar
        search={search}
        onSearchChange={setSearch}
        facets={facets}
        platforms={platforms}
        sources={sources}
        formats={formats}
        statuses={statuses}
        onToggle={onToggle}
        onClear={onClear}
        onLibraryChanged={() => setReloadToken((value) => value + 1)}
      />
      <main className="library-content">
        <LibraryHeader
          total={total}
          sort={sort}
          view={view}
          onSortChange={setSort}
          onViewChange={setView}
        />
        <div className="header-divider" />
        {error && <p className="error-state">{error}</p>}
        {!error && loading && <p className="loading-state">Loading library…</p>}
        {!error && !loading && games.length === 0 && (
          <p className="empty-state">
            {debouncedSearch.trim() ||
            platforms.length > 0 ||
            sources.length > 0 ||
            formats.length > 0 ||
            statuses.length > 0
              ? "No games match these filters."
              : "Your library is empty. Connect Steam in the sidebar to import games."}
          </p>
        )}
        {!error && !loading && games.length > 0 && view === "grid" && (
          <section className="game-grid">
            {games.map((game) => (
              <GameCard key={game.id} game={game} />
            ))}
          </section>
        )}
        {!error && !loading && games.length > 0 && view === "list" && (
          <section className="game-list">
            {games.map((game) => (
              <GlassGameCard key={game.id} game={game} />
            ))}
          </section>
        )}
      </main>
    </div>
  );
}
