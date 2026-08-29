import type { LibrarySort, LibraryView } from "../types/game";

interface LibraryHeaderProps {
  total: number;
  sort: LibrarySort;
  view: LibraryView;
  onSortChange: (sort: LibrarySort) => void;
  onViewChange: (view: LibraryView) => void;
}

export function LibraryHeader({ total, sort, view, onSortChange, onViewChange }: LibraryHeaderProps) {
  return (
    <header className="library-header">
      <div className="title-group">
        <h1>Game Library</h1>
        <span className="library-count">{total} {total === 1 ? "game" : "games"}</span>
      </div>
      <div className="header-tools">
        <select
          className="sort-control"
          value={sort}
          onChange={(event) => onSortChange(event.target.value as LibrarySort)}
          aria-label="Sort games"
        >
          <option value="RecentlyAdded">Sort: Recently added</option>
          <option value="Title">Sort: Title</option>
          <option value="Playtime">Sort: Playtime</option>
          <option value="LastPlayed">Sort: Last played</option>
        </select>
        <div className="view-toggle" role="group" aria-label="Library view">
          <button
            type="button"
            className={view === "grid" ? "is-active" : ""}
            onClick={() => onViewChange("grid")}
            aria-label="Grid view"
          >
            ▦
          </button>
          <button
            type="button"
            className={view === "list" ? "is-active" : ""}
            onClick={() => onViewChange("list")}
            aria-label="List view"
          >
            ☷
          </button>
        </div>
      </div>
    </header>
  );
}
