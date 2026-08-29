import type { LibraryFacets } from "../types/game";
import { FilterGroup } from "./FilterGroup";
import { SteamConnect } from "./SteamConnect";

type FilterGroupId = "platforms" | "sources" | "formats" | "statuses";

interface SidebarProps {
  search: string;
  onSearchChange: (value: string) => void;
  facets: LibraryFacets | null;
  platforms: string[];
  sources: string[];
  formats: string[];
  statuses: string[];
  onToggle: (group: FilterGroupId, id: string) => void;
  onClear: () => void;
  onLibraryChanged: () => void;
}

export function Sidebar({
  search,
  onSearchChange,
  facets,
  platforms,
  sources,
  formats,
  statuses,
  onToggle,
  onClear,
  onLibraryChanged
}: SidebarProps) {
  const hasFilters =
    search.length > 0 ||
    platforms.length > 0 ||
    sources.length > 0 ||
    formats.length > 0 ||
    statuses.length > 0;

  return (
    <aside className="sidebar">
      <p className="eyebrow">Search</p>
      <label className="search-field">
        <span className="search-icon" aria-hidden>
          ⌕
        </span>
        <input
          value={search}
          onChange={(event) => onSearchChange(event.target.value)}
          placeholder="Search games"
          type="search"
        />
      </label>

      {facets && (
        <>
          <FilterGroup
            label="Platform"
            options={facets.platforms}
            selected={platforms}
            onToggle={(id) => onToggle("platforms", id)}
          />
          <FilterGroup
            label="Source"
            options={facets.sources}
            selected={sources}
            onToggle={(id) => onToggle("sources", id)}
          />
          <FilterGroup
            label="Type"
            options={facets.formats}
            selected={formats}
            onToggle={(id) => onToggle("formats", id)}
          />
          <FilterGroup
            label="Completion"
            options={facets.statuses}
            selected={statuses}
            onToggle={(id) => onToggle("statuses", id)}
          />
        </>
      )}

      <SteamConnect onLibraryChanged={onLibraryChanged} />

      <button className="clear-filters" type="button" onClick={onClear} disabled={!hasFilters}>
        Clear filters
      </button>
    </aside>
  );
}
