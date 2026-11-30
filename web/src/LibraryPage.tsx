import CustomSelect from "./components/CustomSelect";
import { FormEvent, useEffect, useMemo, useState, type SetStateAction } from "react";
import Artwork from "./Artwork";
import CsvImport from "./CsvImport";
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
  const [filtersOpen, setFiltersOpen] = useState(false);
  const [draftFilters, setDraftFilters] = useState({ platforms: [] as string[], sources: [] as string[], formats: [] as string[], statuses: [] as string[] });
  function openFilters() {
    setDraftFilters({ platforms, sources, formats, statuses });
    setFiltersOpen(true);
  }
  function toggleDraft(key: keyof typeof draftFilters, value: string) {
    setDraftFilters(current => ({ ...current, [key]: current[key].includes(value) ? current[key].filter(item => item !== value) : [...current[key], value] }));
  }
  function applyFilters() {
    setLibraryView(current => ({ ...current, ...draftFilters }));
    setFiltersOpen(false);
  }
  const [manualOpen, setManualOpen] = useState(false);
  const [csvOpen, setCsvOpen] = useState(false);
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
  const draftMatchCount = games.filter(game =>
    game.name.toLowerCase().includes(query.toLowerCase())
    && (!draftFilters.platforms.length || gamePlatforms(game).some(({ id }) => draftFilters.platforms.includes(id)))
    && (!draftFilters.sources.length || gameSources(game).some(({ id }) => draftFilters.sources.includes(id)))
    && (!draftFilters.formats.length || draftFilters.formats.includes(game.format ?? "Unknown"))
    && (!draftFilters.statuses.length || draftFilters.statuses.includes(game.statusId))).length;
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
      <aside className="glass-sidebar library-rail">
        <strong className="library-brand">Nimbi</strong>
        <button className="rail-link active" aria-current="page"><Icon name="book" /><span>Library</span></button>
        <button className="rail-link rail-settings" onClick={openSettings}><Icon name="settings" /><span>Settings</span></button>
      </aside>

      <section className="library-content">
        <div className="ambient-art" aria-hidden="true" />
        <header className="library-header">
          <div className="title-line">
            <h1>Game Library</h1>
            <span aria-live="polite">
              {hasActiveFilters ? `${filtered.length} of ${games.length} games` : `${games.length} ${games.length === 1 ? "game" : "games"}`}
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
              <Icon name="check-square" />Select games
            </button>
            <LibraryActivityCenter />
            <button className="glass-button" onClick={() => setManualOpen(true)}><Icon name="plus" />Add game</button>

          </div>
        </header>

        <div className="library-browse">
          <label className="glass-input library-search"><Icon name="search" /><input aria-label="Search games" placeholder="Search games" value={query} onChange={event => setQuery(event.target.value)} /></label>
          <div className="filter-anchor">
            <button className="glass-button" aria-expanded={filtersOpen} onClick={() => filtersOpen ? setFiltersOpen(false) : openFilters()}><Icon name="filter" />Filters{platforms.length + sources.length + formats.length + statuses.length > 0 && <span className="filter-count">{platforms.length + sources.length + formats.length + statuses.length}</span>}</button>
            {filtersOpen && <div className="library-filter-popover">
              <div className="filter-heading"><strong>Filters</strong><button aria-label="Close filters" onClick={() => setFiltersOpen(false)}>×</button></div>
              <FilterGroup title="Platform" options={platformOptions} values={draftFilters.platforms} onToggle={value => toggleDraft("platforms", value)} />
              <FilterGroup title="Source" options={sourceOptions} values={draftFilters.sources} onToggle={value => toggleDraft("sources", value)} />
              <FilterGroup title="Format" options={formatOptions} values={draftFilters.formats} onToggle={value => toggleDraft("formats", value)} />
              <FilterGroup title="Status" options={statusOptions} values={draftFilters.statuses} onToggle={value => toggleDraft("statuses", value)} />
              <div className="filter-footer"><span>{draftFilters.platforms.length + draftFilters.sources.length + draftFilters.formats.length + draftFilters.statuses.length} selected</span><button className="glass-button" onClick={applyFilters}>Show {draftMatchCount} {draftMatchCount === 1 ? "game" : "games"}</button></div>
            </div>}
          </div>
          <label className="sort-control">
              <CustomSelect aria-label="Sort games" value={sort} onChange={(event) => setSort(event.target.value as SortMode)}>
                <option>Recently added</option><option>Name A–Z</option><option>Most played</option>
              </CustomSelect>
            </label>
            <div className="library-view-switch" role="group" aria-label="Library view">
              <button className={view === "grid" ? "active" : ""} aria-label="Grid view" aria-pressed={view === "grid"} onClick={() => setView("grid")}><Icon name="grid" /></button>
              <button className={view === "list" ? "active" : ""} aria-label="List view" aria-pressed={view === "list"} onClick={() => setView("list")}><Icon name="list" /></button>
            </div>
        </div>
        {hasActiveFilters && (
          <section className="active-filter-summary" aria-label="Active library filters">
            <div className="active-filter-chips">
              {query.trim() && <FilterChip label={`Search: “${query.trim()}”`} onRemove={() => setQuery("")} />}
              {platforms.map((value) => (
                <FilterChip key={`platform-${value}`} label={`Platform: ${platformOptions.find((option) => option.value === value)?.label ?? value}`} onRemove={() => toggleFilter(value, platforms, setPlatforms)} />
              ))}
              {sources.map((value) => (
                <FilterChip key={`source-${value}`} label={`Source: ${sourceOptions.find((option) => option.value === value)?.label ?? value}`} onRemove={() => toggleFilter(value, sources, setSources)} />
              ))}
              {formats.map((value) => (
                <FilterChip key={`format-${value}`} label={`Format: ${formatOptions.find(option => option.value === value)?.label ?? value}`}
                  onRemove={() => toggleFilter(value, formats, setFormats)} />
              ))}
              {statuses.map((value) => (
                <FilterChip key={`status-${value}`} label={`Status: ${libraryStatus(catalog, value).label}`} onRemove={() => toggleFilter(value, statuses, setStatuses)} />
              ))}
              <button className="clear-all-filters" onClick={clearFilters}>Clear all</button>
            </div>
          </section>
        )}

        <div className="library-divider" />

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

              </div>
              <h2>{game.name}</h2>
              <div className="tile-platform">{platformLabels(game)}{game.format && ` · ${game.format}`}</div>
              <div className="tile-meta">
                <span className="tile-status" data-status={status.id}>{status.label}</span>
                <span className="tile-playtime"> · {formatGamePlaytime(game)}</span>
                {game.achievementProgress && game.achievementProgress.total > 0 && <span className="tile-achievements" aria-label={`${game.achievementProgress.unlocked} of ${game.achievementProgress.total} achievements unlocked`}><Icon name="trophy" />{Math.round(game.achievementProgress.unlocked * 100 / game.achievementProgress.total)}%</span>}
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

      {csvOpen && <CsvImport close={() => setCsvOpen(false)} />}
      {manualOpen && (
        <div className="modal-backdrop" onMouseDown={(event) => event.target === event.currentTarget && setManualOpen(false)}>
          <section className="steam-modal" role="dialog" aria-modal="true">
            <button className="modal-close" onClick={() => setManualOpen(false)}>×</button>
            <p className="side-kicker">Manual import</p>
            <h2>Add a game</h2>
            <button type="button" onClick={() => { setManualOpen(false); setCsvOpen(true); }}>Import CSV</button>
            <form onSubmit={addManualGame}>
              <label>Game title<input required value={manual.name} onChange={(event) => setManual({ ...manual, name: event.target.value })} /></label>
              <div className="manual-row">
                <label>
                  Platform
                  <CustomSelect
                    required
                    value={manual.platform}
                    onChange={(event) => setManual({ ...manual, platform: event.target.value })}
                  >
                    <option value="" disabled>Choose platform</option>
                    {catalog.platforms.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
                  </CustomSelect>
                </label>
                <label>
                  Format
                  <CustomSelect
                    value={manual.format ?? ""}
                    onChange={(event) => setManual({ ...manual, format: (event.target.value || null) as CopyFormat | null })}
                  >
                    <option value="">Unspecified</option>{catalog.formats.map(item => <option key={item.id} value={item.label}>{item.label}</option>)}
                  </CustomSelect>
                </label>
              </div>
              <label>
                Storefront
                <CustomSelect value={manual.storefrontId} onChange={(event) => setManual({ ...manual, storefrontId: event.target.value })}>
                  {catalog.storefronts.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
                </CustomSelect>
              </label>
              <label>
                Cover image URL <small>Optional</small>
                <input type="url" value={manual.cover} onChange={(event) => setManual({ ...manual, cover: event.target.value })} />
              </label>
              <button disabled={saving || !manual.platform}>Add to library</button>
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
      <legend><span>{title}</span></legend>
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
  return <button aria-label={`Remove ${label} filter`} onClick={onRemove}><span>{label}</span></button>;
}
