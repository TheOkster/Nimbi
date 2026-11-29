import { FormEvent, useEffect, useMemo, useState, type SetStateAction } from "react";
import Artwork from "./Artwork";
import { api } from "./api/client";
import LibraryActivityCenter from "./components/LibraryActivityCenter";
import { useLibrary } from "./context/LibraryContext";
import Icon from "./Icon";
import { useErrors } from "./context/ErrorContext";
import { formatGamePlaytime } from "./lib/formatPlaytime";
import { useRoute, type LibraryViewState } from "./routing/RouteContext";
import { gameKey, libraryStatus, platformLabels, UNKNOWN_STOREFRONT_ID, type CopyFormat, type LibraryGame } from "./types";

type SortMode = "Recently added" | "Name A–Z" | "Most played";
type ViewMode = "grid" | "list";
type FilterOption = {
  value: string;
  label: string;
  count: number;
};

function gamePlatforms(game: LibraryGame) {
  return game.platforms;
}

function gameSources(game: LibraryGame) {
  return [{ id: game.source, label: game.source }, ...(game.otherCopies ?? [])
    .map((copy) => ({ id: copy.sourceId, label: copy.sourceLabel }))];
}

function catalogOptions(
  games: LibraryGame[],
  entries: (game: LibraryGame) => { id: string; label: string }[],
  catalog: { id: string; label: string; sortOrder?: number }[],
  orderByLabel = false,
): FilterOption[] {
  const labels = new Map(catalog.map((item) => [item.id, item.label]));
  const orders = new Map(catalog.map((item) => [item.id, item.sortOrder]));
  const counts = optionCounts(games.flatMap((game) => {
    const ids = new Set<string>();
    for (const { id, label } of entries(game)) {
      if (!labels.has(id)) labels.set(id, label);
      ids.add(id);
    }
    return [...ids];
  }));
  return Array.from(counts, ([value, count]) => ({ value, label: labels.get(value) ?? value, count }))
    .sort((a, b) => orderByLabel
      ? a.label.localeCompare(b.label)
      : (orders.get(a.value) ?? Infinity) - (orders.get(b.value) ?? Infinity)
        || a.label.localeCompare(b.label));
}

function optionCounts(values: string[]) {
  const counts = new Map<string, number>();
  values.forEach((value) => counts.set(value, (counts.get(value) || 0) + 1));
  return counts;
}

export default function LibraryPage() {
  const { games, catalog, reload } = useLibrary();
  const { reportError } = useErrors();
  const [saving, setSaving] = useState(false);
  const { openSettings, openGame, libraryView, setLibraryView } = useRoute();
  const { query, platforms, sources, formats, statuses, sort, view } = libraryView;
  function updateView<K extends keyof LibraryViewState>(key: K, value: SetStateAction<LibraryViewState[K]>) {
    setLibraryView(current => ({ ...current, [key]: typeof value === "function" ? value(current[key]) : value }));
  }
  const setQuery = (value: SetStateAction<string>) => updateView("query", value);
  const setPlatforms = (value: SetStateAction<string[]>) => updateView("platforms", value);
  const setSources = (value: SetStateAction<string[]>) => updateView("sources", value);
  const setFormats = (value: SetStateAction<string[]>) => updateView("formats", value);
  const setStatuses = (value: SetStateAction<string[]>) => updateView("statuses", value);
  const setSort = (value: SortMode) => updateView("sort", value);
  const setView = (value: ViewMode) => updateView("view", value);
  const [manualOpen, setManualOpen] = useState(false);
  const [manual, setManual] = useState({
    name: "",
    platform: "",
    storefrontId: UNKNOWN_STOREFRONT_ID,
    format: "Physical" as CopyFormat | null,
    cover: "",
  });
  const [bulkMode, setBulkMode] = useState(false);
  const [selectedGames, setSelectedGames] = useState<Set<string>>(new Set());
  const [bulkCategory, setBulkCategory] = useState("");

  const platformOptions = useMemo(() => catalogOptions(games, gamePlatforms, catalog.platforms, true), [games, catalog]);
  const sourceOptions = useMemo(() => catalogOptions(games, gameSources, catalog.sources), [games, catalog]);
  const formatOptions = useMemo(() => {
    const counts = optionCounts(games.map((game) => game.format ?? "Unknown"));
    return [...counts.keys()].sort((a, b) => a.localeCompare(b))
      .map((value) => ({ value, label: value === "Unknown" ? "Unspecified" : value, count: counts.get(value) || 0 }));
  }, [games]);
  const statusOptions = useMemo(() => catalogOptions(
    games, (game) => [libraryStatus(catalog, game.statusId)], catalog.statuses,
  ), [games, catalog]);
  const categoryOptions = useMemo(
    () => Array.from(new Set(games.map((game) => game.category).filter((category) => category !== "Uncategorized"))).sort(),
    [games],
  );
  const filtered = useMemo(() => {
    const matches = games.filter((game) =>
      game.name.toLowerCase().includes(query.toLowerCase())
      && (!platforms.length || gamePlatforms(game).some(({ id }) => platforms.includes(id)))
      && (!sources.length || gameSources(game).some(({ id }) => sources.includes(id)))
      && (!formats.length || formats.includes(game.format ?? "Unknown"))
      && (!statuses.length || statuses.includes(game.statusId)));
    return [...matches].sort((left, right) => {
      if (sort === "Name A–Z") return (left.sortTitle || left.name).localeCompare(right.sortTitle || right.name) || left.name.localeCompare(right.name);
      if (sort === "Most played") return right.playtimeSeconds - left.playtimeSeconds;
      return new Date(right.addedAt || 0).getTime() - new Date(left.addedAt || 0).getTime();
    });
  }, [formats, games, platforms, sources, query, sort, statuses]);
  const hasActiveFilters = Boolean(query.trim())
    || platforms.length > 0
    || sources.length > 0
    || formats.length > 0
    || statuses.length > 0;

  useEffect(() => {
    const available = new Set(platformOptions.map((option) => option.value));
    setPlatforms((current) => {
      const next = current.filter((value) => available.has(value));
      return next.length === current.length ? current : next;
    });
  }, [platformOptions]);

  useEffect(() => {
    const available = new Set(sourceOptions.map((option) => option.value));
    setSources((current) => {
      const next = current.filter((value) => available.has(value));
      return next.length === current.length ? current : next;
    });
  }, [sourceOptions]);

  useEffect(() => {
    const available = new Set<string>(formatOptions.map((option) => option.value));
    setFormats((current) => {
      const next = current.filter((value) => available.has(value));
      return next.length === current.length ? current : next;
    });
  }, [formatOptions]);

  useEffect(() => {
    const available = new Set<string>(statusOptions.map((option) => option.value));
    setStatuses((current) => {
      const next = current.filter((value) => available.has(value));
      return next.length === current.length ? current : next;
    });
  }, [statusOptions]);

  function toggleFilter(value: string, current: string[], update: (values: string[]) => void) {
    update(current.includes(value)
      ? current.filter((item) => item !== value)
      : [...current, value]);
  }

  async function addManualGame(event: FormEvent) {
    event.preventDefault();
    const platform = catalog.platforms.find((item) => item.id === manual.platform);
    if (!manual.name.trim() || !platform || saving) return;
    setSaving(true);
    try {
      await api.createGame({
        title: manual.name, platformId: platform.id, storefrontId: manual.storefrontId,
        format: manual.format, coverUrl: manual.cover.trim(),
      });
      setManual({ name: "", platform: "", storefrontId: UNKNOWN_STOREFRONT_ID, format: "Physical", cover: "" });
      setManualOpen(false);
      await reload();
    } catch (error) {
      reportError(String(error));
    } finally {
      setSaving(false);
    }
  }

  function toggleSelected(gameId: string) {
    setSelectedGames((current) => {
      const next = new Set(current);
      if (next.has(gameId)) next.delete(gameId);
      else next.add(gameId);
      return next;
    });
  }

  async function applyBulkCategory(categoryOverride?: string) {
    const category = categoryOverride || bulkCategory.trim();
    if (!category || !selectedGames.size || saving) return;
    setSaving(true);
    try {
      await api.categorizeGames([...selectedGames], category);
      setSelectedGames(new Set());
      setBulkCategory("");
      await reload();
    } catch (error) {
      reportError(String(error));
    } finally {
      setSaving(false);
    }
  }

  function clearFilters() {
    setQuery("");
    setPlatforms([]);
    setSources([]);
    setFormats([]);
    setStatuses([]);
  }

  return (
    <main className="site-shell library-page">
      <aside className="glass-sidebar">
        <div>
          <p className="side-kicker">Search</p>
          <label className="glass-input">
            <Icon name="search" />
            <input
              aria-label="Search games"
              placeholder="Search games"
              value={query}
              onChange={(event) => setQuery(event.target.value)}
            />
          </label>
        </div>

        <FilterGroup
          title="Platform"
          options={platformOptions}
          values={platforms}
          onToggle={(value) => toggleFilter(value, platforms, setPlatforms)}
        />
        <FilterGroup
          title="Source"
          options={sourceOptions}
          values={sources}
          onToggle={(value) => toggleFilter(value, sources, setSources)}
        />
        <FilterGroup
          title="Type"
          options={formatOptions}
          values={formats}
          onToggle={(value) => toggleFilter(value, formats, setFormats)}
        />
        <FilterGroup
          title="Status"
          options={statusOptions}
          values={statuses}
          onToggle={(value) => toggleFilter(value, statuses, setStatuses)}
        />

        <button className="clear-button" disabled={!hasActiveFilters} onClick={clearFilters}>Clear filters</button>
        <button className="steam-connect" onClick={openSettings}>
          <Icon name="settings" />
          <span><strong>Settings</strong><small>Accounts & integrations</small></span>
        </button>
        <button className="platform-connect" onClick={() => setManualOpen(true)}>
          <Icon name="plus" />
          <span><strong>Add a game manually</strong><small>Physical and digital copies</small></span>
        </button>
      </aside>

      <section className="library-content">
        <div className="ambient-art" aria-hidden="true" />
        <header className="library-header">
          <div className="title-line">
            <h1>Game Library</h1>
            <span aria-live="polite">
              {hasActiveFilters ? `${filtered.length} of ${games.length} games` : `${games.length} games`}
            </span>
          </div>
          <div className="header-actions">
            <button
              className={`glass-button ${bulkMode ? "active" : ""}`}
              onClick={() => {
                setBulkMode(!bulkMode);
                setSelectedGames(new Set());
              }}
            >
              Select games
            </button>
            <LibraryActivityCenter />
            <button className="glass-button" onClick={() => setManualOpen(true)}><Icon name="plus" />Add game</button>
            <label className="sort-control">
              <Icon name="sort" />
              <select value={sort} onChange={(event) => setSort(event.target.value as SortMode)}>
                <option>Recently added</option><option>Name A–Z</option><option>Most played</option>
              </select>
            </label>
            <button
              className={`icon-button ${view === "list" ? "active" : ""}`}
              aria-label="Toggle library view"
              onClick={() => setView(view === "grid" ? "list" : "grid")}
            >
              <Icon name="grid" />
            </button>
          </div>
        </header>

        <div className="library-divider" />

        {hasActiveFilters && (
          <section className="active-filter-summary" aria-label="Active library filters">
            <div>
              <strong>{filtered.length} {filtered.length === 1 ? "match" : "matches"}</strong>
              <span>Filters are applied to your library</span>
            </div>
            <div className="active-filter-chips">
              {query.trim() && <FilterChip label={`Search: “${query.trim()}”`} onRemove={() => setQuery("")} />}
              {platforms.map((value) => (
                <FilterChip key={`platform-${value}`} label={platformOptions.find((option) => option.value === value)?.label ?? value} onRemove={() => toggleFilter(value, platforms, setPlatforms)} />
              ))}
              {sources.map((value) => (
                <FilterChip key={`source-${value}`} label={sourceOptions.find((option) => option.value === value)?.label ?? value} onRemove={() => toggleFilter(value, sources, setSources)} />
              ))}
              {formats.map((value) => (
                <FilterChip key={`format-${value}`} label={formatOptions.find(option => option.value === value)?.label ?? value}
                  onRemove={() => toggleFilter(value, formats, setFormats)} />
              ))}
              {statuses.map((value) => (
                <FilterChip key={`status-${value}`} label={libraryStatus(catalog, value).label} onRemove={() => toggleFilter(value, statuses, setStatuses)} />
              ))}
              <button className="clear-all-filters" onClick={clearFilters}>Clear all</button>
            </div>
          </section>
        )}

        {bulkMode && (
          <section className="bulk-toolbar glass-panel">
            <div>
              <strong>{selectedGames.size} selected</strong>
              <button onClick={() => setSelectedGames(new Set(filtered.map(gameKey)))}>
                Select all {filtered.length} results
              </button>
            </div>
            <label>
              Category
              <input
                list="tauri-library-categories"
                value={bulkCategory}
                onChange={(event) => setBulkCategory(event.target.value)}
                placeholder="e.g. Favorites"
              />
            </label>
            <datalist id="tauri-library-categories">
              {categoryOptions.map((category) => <option key={category} value={category} />)}
            </datalist>
            <button className="bulk-clear" disabled={saving || !selectedGames.size} onClick={() => applyBulkCategory("Uncategorized")}>
              Clear category
            </button>
            <button
              className="bulk-apply"
              disabled={saving || !selectedGames.size || !bulkCategory.trim()}
              onClick={() => applyBulkCategory()}
            >
              Apply category
            </button>
          </section>
        )}

        <section className={`games-grid ${view === "list" ? "list-view" : ""}`}>
          {filtered.map((game) => {
            const id = gameKey(game);
            const status = libraryStatus(catalog, game.statusId);
            return (
            <button
              className={`game-tile ${selectedGames.has(id) ? "selected" : ""}`}
              key={id}
              onClick={() => bulkMode ? toggleSelected(id) : openGame(id)}
            >
              <div className="game-cover">
                <Artwork game={game} />
                {bulkMode && <span className="bulk-check">{selectedGames.has(id) ? "✓" : ""}</span>}
                <span className={`source-badge ${game.source === "steam" ? "steam" : ""}`} title={platformLabels(game)}>
                  {game.source === "steam" ? <Icon name="steam" /> : game.platforms.length > 1
                    ? game.platforms.map(({ shortLabel }) => shortLabel).join(" · ") : platformLabels(game)}
                </span>
              </div>
              <h2>{game.name}</h2>
              <div className="tile-meta">
                <span style={{ color: status.accent }}>{status.label}</span>
                {game.category !== "Uncategorized" && game.category !== status.label && (
                  <><i /><span>{game.category}</span></>
                )}
                <i />
                <span><Icon name="clock" />{formatGamePlaytime(game)}</span>
              </div>
            </button>
            );
          })}
        </section>

        {!games.length && (
          <div className="empty steam-empty">
            <span className="steam-mark"><Icon name="steam" /></span>
            <h2>Your library is empty</h2>
            <p>Connect a game account in Settings or add a physical game to begin.</p>
            <button onClick={openSettings}>Open Settings</button>
          </div>
        )}
        {!!games.length && !filtered.length && <div className="empty"><h2>No games found</h2><p>Try another filter.</p></div>}
      </section>

      {manualOpen && (
        <div className="modal-backdrop" onMouseDown={(event) => event.target === event.currentTarget && setManualOpen(false)}>
          <section className="steam-modal" role="dialog" aria-modal="true">
            <button className="modal-close" onClick={() => setManualOpen(false)}>×</button>
            <p className="side-kicker">Manual import</p>
            <h2>Add a game</h2>
            <form onSubmit={addManualGame}>
              <label>Game title<input required value={manual.name} onChange={(event) => setManual({ ...manual, name: event.target.value })} /></label>
              <div className="manual-row">
                <label>
                  Platform
                  <select
                    required
                    value={manual.platform}
                    onChange={(event) => setManual({ ...manual, platform: event.target.value })}
                  >
                    <option value="" disabled>Choose platform</option>
                    {catalog.platforms.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
                  </select>
                </label>
                <label>
                  Format
                  <select
                    value={manual.format ?? ""}
                    onChange={(event) => setManual({ ...manual, format: (event.target.value || null) as CopyFormat | null })}
                  >
                    <option value="">Unspecified</option>{catalog.formats.map(item => <option key={item.id} value={item.label}>{item.label}</option>)}
                  </select>
                </label>
              </div>
              <label>
                Storefront
                <select value={manual.storefrontId} onChange={(event) => setManual({ ...manual, storefrontId: event.target.value })}>
                  {catalog.storefronts.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
                </select>
              </label>
              <label>
                Cover image URL <small>Optional</small>
                <input type="url" value={manual.cover} onChange={(event) => setManual({ ...manual, cover: event.target.value })} />
              </label>
              <button disabled={saving}>Add to library</button>
            </form>
          </section>
        </div>
      )}
    </main>
  );
}

function FilterGroup({
  title,
  options,
  values,
  onToggle,
}: {
  title: string;
  options: FilterOption[];
  values: string[];
  onToggle: (value: string) => void;
}) {
  return (
    <fieldset className="filter-group">
      <legend><span>{title}</span><small>{values.length ? `${values.length} selected` : "Any"}</small></legend>
      {options.map((option) => (
        <button
          type="button"
          role="checkbox"
          aria-checked={values.includes(option.value)}
          className={values.includes(option.value) ? "selected" : ""}
          key={option.value}
          onClick={() => onToggle(option.value)}
        >
          <span className="check" />
          <span className="filter-option-label">{option.label}</span>
          <small>{option.count}</small>
        </button>
      ))}
    </fieldset>
  );
}

function FilterChip({ label, onRemove }: { label: string; onRemove: () => void }) {
  return <button onClick={onRemove}><span>{label}</span><b aria-hidden="true">×</b></button>;
}
