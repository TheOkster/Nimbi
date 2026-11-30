import CustomSelect from "../components/CustomSelect";
import DatePicker from "../components/DatePicker";
import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties, type FormEvent } from "react";
import { createPortal } from "react-dom";
import { api } from "../api/client";
import Icon from "../Icon";
import { useLibrary } from "../context/LibraryContext";
import { libraryStatus, type CopyFormat, type LibraryCatalog, type LibraryGame } from "../types";
import { ratingToneClass } from "../lib/rating";

export default function GameDetailsEditor({ game, catalog, storefrontLabel, saving, saveChanges, close, openArtwork }: {
  game: LibraryGame;
  catalog: LibraryCatalog;
  storefrontLabel: string;
  saving: boolean;
  saveChanges: (write: () => Promise<void>, onSaved: () => void) => Promise<void>;
  close: () => void;
  openArtwork: () => void;
}) {
  const [draft, setDraft] = useState(() => ({ ...game, tags: [...game.tags], personalRatingPercent: game.personalRatingPercent ?? (game.rating ? game.rating * 20 : null) }));
  const { games } = useLibrary();
  const [matchError, setMatchError] = useState("");
  const [pickerOpen, setPickerOpen] = useState(false);
  const [matchSearch, setMatchSearch] = useState(game.name);
  const [matchLoading, setMatchLoading] = useState(false);
  const [preview, setPreview] = useState<{ id: number; name: string; data: Awaited<ReturnType<typeof api.previewIgdb>> } | null>(null);
  const [previewFields, setPreviewFields] = useState({ description: true, metadata: true });
  const [matches, setMatches] = useState<Awaited<ReturnType<typeof api.findIgdbMatches>> | null>(null);
  const [tagSearch, setTagSearch] = useState("");
  const [createdTags, setCreatedTags] = useState<string[]>([]);
  const platformPicker = useRef<HTMLDetailsElement>(null);
  const tagPicker = useRef<HTMLDetailsElement>(null);
  const tagMenu = useRef<HTMLDivElement>(null);
  const [tagMenuOpen, setTagMenuOpen] = useState(false);
  const [tagMenuPosition, setTagMenuPosition] = useState<CSSProperties>({});
  useLayoutEffect(() => {
    if (!tagMenuOpen) return;
    function positionTagMenu() {
      const rect = tagPicker.current?.querySelector("summary")?.getBoundingClientRect();
      if (!rect) return;
      const scrollBounds = tagPicker.current?.closest(".game-editor-scroll")?.getBoundingClientRect();
      const visibleBottom = Math.min(window.innerHeight, scrollBounds?.bottom ?? window.innerHeight);
      const visibleTop = Math.max(0, scrollBounds?.top ?? 0);
      const above = visibleBottom - rect.bottom < 200 && rect.top - visibleTop > visibleBottom - rect.bottom;
      const width = Math.min(280, window.innerWidth - 16);
      setTagMenuPosition({ width, left: Math.max(8, Math.min(rect.left, window.innerWidth - width - 8)),
        maxHeight: Math.max(0, Math.min(260, above ? rect.top - visibleTop - 5 : visibleBottom - rect.bottom - 5)),
        top: above ? "auto" : rect.bottom + 5, bottom: above ? window.innerHeight - rect.top + 5 : "auto" });
    }
    positionTagMenu();
    window.addEventListener("resize", positionTagMenu);
    window.addEventListener("scroll", positionTagMenu, true);
    return () => { window.removeEventListener("resize", positionTagMenu); window.removeEventListener("scroll", positionTagMenu, true); };
  }, [tagMenuOpen]);
  useEffect(() => {
    function dismissOutside(event: Event) {
      const target = event.target as Node;
      for (const picker of [platformPicker.current, tagPicker.current]) {
        if (picker?.open && !picker.contains(target) && !(picker === tagPicker.current && tagMenu.current?.contains(target))) picker.open = false;
      }
    }
    function dismissOnEscape(event: KeyboardEvent) {
      if (event.key !== "Escape") return;
      const picker = [platformPicker.current, tagPicker.current].find(item => item?.open);
      if (!picker) return;
      event.preventDefault();
      event.stopPropagation();
      picker.open = false;
      picker.querySelector("summary")?.focus();
    }
    document.addEventListener("pointerdown", dismissOutside);
    document.addEventListener("focusin", dismissOutside);
    document.addEventListener("keydown", dismissOnEscape);
    return () => {
      document.removeEventListener("pointerdown", dismissOutside);
      document.removeEventListener("focusin", dismissOutside);
      document.removeEventListener("keydown", dismissOnEscape);
    };
  }, []);
  const tagOptions = [...new Set([...catalog.tags.map(item => item.label), ...games.flatMap(item => item.tags), ...game.tags, ...createdTags])]
    .sort((a, b) => a.localeCompare(b));
  const filteredTags = tagOptions.filter(tag => tag.toLocaleLowerCase().includes(tagSearch.trim().toLocaleLowerCase()));
  const canCreateTag = tagSearch.trim() && !tagOptions.some(tag => tag.toLocaleLowerCase() === tagSearch.trim().toLocaleLowerCase());
  const [platformIds, setPlatformIds] = useState(() => game.copyPlatforms.map(({ id }) => id));
  const [playtimeMode, setPlaytimeMode] = useState<"synced" | "fixed" | "adjustment">(game.manualPlaytimeSeconds != null ? "fixed" : game.playtimeAdjustmentSeconds != null ? "adjustment" : "synced");
  const initialPlaytime = Math.abs(game.manualPlaytimeSeconds ?? game.playtimeAdjustmentSeconds ?? game.playtimeSeconds);
  const [playtimeHours, setPlaytimeHours] = useState(String(Math.floor(initialPlaytime / 3600)));
  const [playtimeMinutes, setPlaytimeMinutes] = useState(String(Math.floor(initialPlaytime % 3600 / 60)));
  const [playtimeSeconds, setPlaytimeSeconds] = useState(String(initialPlaytime % 60));
  const [playtimeDirection, setPlaytimeDirection] = useState(game.playtimeAdjustmentSeconds != null && game.playtimeAdjustmentSeconds < 0 ? "subtract" : "add");
  function changePlaytimeMode(mode: typeof playtimeMode) {
    setPlaytimeMode(mode);
    if (mode === "synced") return;
    const amount = Math.abs(mode === "fixed" ? game.manualPlaytimeSeconds ?? game.playtimeSeconds : game.playtimeAdjustmentSeconds ?? 0);
    setPlaytimeHours(String(Math.floor(amount / 3600)));
    setPlaytimeMinutes(String(Math.floor(amount % 3600 / 60)));
    setPlaytimeSeconds(String(amount % 60));
    setPlaytimeDirection(mode === "adjustment" && (game.playtimeAdjustmentSeconds ?? 0) < 0 ? "subtract" : "add");
  }
  const draftStatus = libraryStatus(catalog, draft.statusId);
  const platformOptions = [...catalog.platforms, ...game.copyPlatforms.filter(
    platform => !catalog.platforms.some(({ id }) => id === platform.id))];

  function saveEditor(event: FormEvent) {
    event.preventDefault();
    const platformsChanged = platformIds.length !== game.copyPlatforms.length ||
      game.copyPlatforms.some(({ id }) => !platformIds.includes(id));
    const split = (value?: string | null) => value?.split(",").map(item => item.trim()).filter(Boolean) ?? [];
    const playtime = Number(playtimeHours) * 3600 + Number(playtimeMinutes) * 60 + Number(playtimeSeconds);
    if (!Number.isSafeInteger(playtime) || playtime < 0) return;
    void saveChanges(() => api.editFull(game.id, {
      details: {
        copyId: draft.primaryCopyId ?? null,
        platformIds: platformsChanged ? platformIds : undefined,
        storefrontId: draft.storefrontId, format: draft.format,
        statusId: draft.statusId, category: draft.category, tags: draft.tags, sortTitle: draft.sortTitle,
      },
      title: draft.name, description: draft.description || null, releaseDate: draft.releaseDate || null,
      developers: split(draft.developer), publishers: split(draft.publisher), genres: split(draft.genre),
      series: draft.series || null, ageRating: draft.ageRating || null,
      criticRating: draft.criticRating ?? null, communityRating: draft.communityRating ?? null,
      notes: draft.notes, ratingPercent: draft.personalRatingPercent ?? null,
      playtimeSeconds: playtimeMode === "fixed" ? playtime : null,
      playtimeAdjustmentSeconds: playtimeMode === "adjustment" ? (playtimeDirection === "subtract" ? -playtime : playtime) : null, igdbId: draft.igdbId ?? null,
    }), close);
  }

  function findMatches() {
    setPickerOpen(true);
    setMatchLoading(true);
    setMatchError("");
    void api.findIgdbMatches(game.id, matchSearch).then(setMatches)
      .catch(() => setMatchError("Could not find IGDB matches. Check your provider settings."))
      .finally(() => setMatchLoading(false));
  }

  if (pickerOpen) return (
    <section className="game-editor-page">
      <header className="game-editor-header"><button type="button" onClick={() => setPickerOpen(false)}>‹ Edit game</button><div><h1>Match a game</h1><span>{game.name}</span></div></header>
      <div className="game-editor-scroll">
        <div className="picker-search"><input aria-label="Game title" value={matchSearch} onChange={event => setMatchSearch(event.target.value)} /><span>IGDB</span><button className="editor-action" onClick={findMatches}>Search</button></div>
        <div className="picker-columns">
          <section className="game-editor-card"><h2>Search results</h2>
            {matchLoading && <p>Searching…</p>}
            {matchError && <p role="alert">{matchError}</p>}
            {matches && matches.length === 0 && <p>No IGDB matches found.</p>}
            {matches?.map(match => <button className="picker-result" type="button" key={match.id} onClick={() => {
              setMatchError("");
              void api.previewIgdb(game.id, match.id).then(data => setPreview({ id: match.id, name: match.name, data }))
                .catch(() => setMatchError("Could not load the selected IGDB game."));
            }}><strong>{match.name}</strong><small>{match.year ?? "Unknown year"} · {match.platforms.join(", ")}</small></button>)}
          </section>
          <section className="game-editor-card">
            {preview ? <><h2>{preview.name}</h2><p>{preview.data.description || "No description available."}</p><h2>Autofill selected fields</h2>
              <label className="picker-check"><input type="checkbox" checked={previewFields.description} onChange={event => setPreviewFields({ ...previewFields, description: event.target.checked })} /> Description</label>
              <label className="picker-check"><input type="checkbox" checked={previewFields.metadata} onChange={event => setPreviewFields({ ...previewFields, metadata: event.target.checked })} /> Release date, developers, publishers and genres</label>
            </> : <p>Select a match to preview its metadata.</p>}
          </section>
        </div>
      </div>
      <footer className="game-editor-footer"><button className="editor-action" type="button" onClick={() => setPickerOpen(false)}>Cancel</button>
        <button className="editor-action primary" type="button" disabled={!preview} onClick={() => {
          if (!preview) return;
          const data = preview.data;
          setDraft(current => ({ ...current, igdbId: preview.id, description: previewFields.description ? data.description ?? current.description : current.description,
            releaseDate: previewFields.metadata ? data.releaseDate ?? current.releaseDate : current.releaseDate,
            developer: previewFields.metadata ? data.developers.join(", ") || current.developer : current.developer,
            publisher: previewFields.metadata ? data.publishers.join(", ") || current.publisher : current.publisher,
            genre: previewFields.metadata ? data.genres.join(", ") || current.genre : current.genre }));
          setPickerOpen(false);
        }}>Use selected fields</button>
      </footer>
    </section>
  );

  return (
    <section className="game-editor-page">
      <header className="game-editor-header">
        <button type="button" onClick={close}>‹ Game overview</button>
        <div><h1>Edit game</h1><span>{game.name}</span></div>
      </header>
      <form className="game-editor-form" onSubmit={saveEditor}>
        <div className="game-editor-scroll"><div className="game-editor-columns">
          <div className="game-editor-fields">
          <section className="game-editor-card"><h2>Game &amp; library</h2>
          <div className="edit-row"><label>Title<input required value={draft.name} onChange={event => setDraft({ ...draft, name: event.target.value })} /></label>
          <label>
            Sort name
            <input value={draft.sortTitle ?? ""} onChange={event => setDraft({ ...draft, sortTitle: event.target.value })} placeholder={game.name} />
          </label></div>
          {draft.primaryCopyId && <>
            <div className="edit-row">
            <fieldset className="edit-platforms">
              <legend>Platform</legend>
              <details ref={platformPicker} className="platform-picker"><summary><span>{platformIds.length ? platformOptions.filter(option => platformIds.includes(option.id)).map(option => option.label).join(", ") : "Select platforms"}</span><Icon name="chevron-down" /></summary>
              <div className="platform-picker-options">
                {platformOptions.map(({ id, label }) => (
                  <label key={id}>
                    <input type="checkbox" aria-label={label} checked={platformIds.includes(id)}
                      onChange={event => {
                        const checked = event.target.checked;
                        setPlatformIds(ids => checked ? [...ids, id] : ids.length > 1 ? ids.filter(value => value !== id) : ids);
                      }} />
                    <span>{label}</span>
                  </label>
                ))}
              </div></details>
            </fieldset>
            <label>
              Format
              <CustomSelect
                value={draft.format ?? ""}
                onChange={(event) => setDraft({ ...draft, format: (event.target.value || null) as CopyFormat | null })}
              >
                <option value="">Unspecified</option>
                {draft.format && !catalog.formats.some(item => item.label === draft.format) && <option>{draft.format}</option>}
                {catalog.formats.map(item => <option key={item.id} value={item.label}>{item.label}</option>)}
              </CustomSelect>
            </label></div>
          </>}
          <div className="edit-row">{draft.primaryCopyId && <label>
            Storefront
            <CustomSelect value={draft.storefrontId} onChange={(event) => setDraft({ ...draft, storefrontId: event.target.value })}>
              {!catalog.storefronts.some(({ id }) => id === game.storefrontId) && (
                <option value={game.storefrontId}>{storefrontLabel}</option>
              )}
              {catalog.storefronts.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
            </CustomSelect>
          </label>}
            <label>
              Status
              <CustomSelect
                value={draft.statusId}
                onChange={(event) => setDraft({ ...draft, statusId: event.target.value })}
              >
                {!catalog.statuses.some(({ id }) => id === draft.statusId) && (
                  <option value={draft.statusId}>{draftStatus.label}</option>
                )}
                {catalog.statuses.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
              </CustomSelect>
            </label>
          </div>
          <div className="edit-row">
            <label>
              Category
              <CustomSelect value={draft.category} onChange={event => setDraft({ ...draft, category: event.target.value })}>
                {[...new Set(["Uncategorized", ...catalog.categories.map(item => item.label), ...games.map(item => item.category), draft.category])]
                  .map(category => <option key={category} value={category}>{category}</option>)}
              </CustomSelect>
            </label>
            <label>My rating<div className="editor-rating-input"><input className={ratingToneClass(draft.personalRatingPercent)} aria-label="My rating out of 100" type="number" min="0" max="100" step="5" placeholder="Unrated" value={draft.personalRatingPercent ?? ""} onChange={event => setDraft({ ...draft, personalRatingPercent: event.target.value === "" ? null : Number(event.target.value) })} /><span>/ 100</span></div></label>
          </div>
          <fieldset className="edit-tags">
            <legend>Tags</legend>
            <div className="editor-tag-field">{draft.tags.map(tag => <span className="editor-tag" key={tag}>{tag}<button type="button" aria-label={`Remove ${tag}`} onClick={() => setDraft(current => ({ ...current, tags: current.tags.filter(value => value !== tag) }))}>×</button></span>)}<details ref={tagPicker} className="tag-picker" onToggle={event => setTagMenuOpen(event.currentTarget.open)}>
              <summary><span aria-hidden="true">＋</span> Add tag</summary>
              {tagMenuOpen && createPortal(<div ref={tagMenu} className="tag-picker-menu editor-tag-menu" style={tagMenuPosition}>
                <div className="tag-search-field"><Icon name="search" /><input aria-label="Search tags" value={tagSearch} onChange={event => setTagSearch(event.target.value)} placeholder="Search tags" /></div>
                <div className="tag-picker-options">
                  {filteredTags.map(tag => <label key={tag}>
                    <input type="checkbox" aria-label={tag} checked={draft.tags.includes(tag)} onChange={event => {
                      const checked = event.target.checked;
                      setDraft(current => ({ ...current, tags: checked ? [...current.tags, tag] : current.tags.filter(value => value !== tag) }));
                    }} />
                    <span>{tag}</span>
                  </label>)}
                  {!filteredTags.length && !canCreateTag && <p className="tag-picker-empty">{tagSearch.trim() ? "No matching tags" : "No tags yet"}</p>}
                </div>
                {canCreateTag && <button type="button" onClick={() => {
                  const tag = tagSearch.trim();
                  setCreatedTags(current => [...current, tag]);
                  setDraft(current => ({ ...current, tags: [...current.tags, tag] }));
                  setTagSearch("");
                }}><Icon name="plus" />Create “{tagSearch.trim()}”</button>}
              </div>, document.body)}
            </details></div>
          </fieldset>
          </section><section className="game-editor-card"><h2>Game metadata</h2>
          <label>Description<textarea value={draft.description ?? ""} onChange={event => setDraft({ ...draft, description: event.target.value })} /></label>
          <div className="edit-row"><label>Developer<input value={draft.developer ?? ""} onChange={event => setDraft({ ...draft, developer: event.target.value })} /></label><label>Publisher<input value={draft.publisher ?? ""} onChange={event => setDraft({ ...draft, publisher: event.target.value })} /></label></div>
          <div className="edit-row"><label>Genre<input value={draft.genre ?? ""} onChange={event => setDraft({ ...draft, genre: event.target.value })} /></label><div className="editor-date-field"><span>Release date</span><DatePicker label="Release date" value={draft.releaseDate?.slice(0, 10) ?? ""} onChange={value => setDraft({ ...draft, releaseDate: value })} /></div></div>
          <div className="edit-row"><label>Series<input value={draft.series ?? ""} onChange={event => setDraft({ ...draft, series: event.target.value })} /></label><label>Age rating<input value={draft.ageRating ?? ""} onChange={event => setDraft({ ...draft, ageRating: event.target.value })} /></label></div>
          <div className="edit-row"><label>Critic rating<input className={ratingToneClass(draft.criticRating)} type="number" min="0" max="100" value={draft.criticRating ?? ""} onChange={event => setDraft({ ...draft, criticRating: event.target.value === "" ? null : Number(event.target.value) })} /></label><label>Community rating<input className={ratingToneClass(draft.communityRating)} type="number" min="0" max="100" value={draft.communityRating ?? ""} onChange={event => setDraft({ ...draft, communityRating: event.target.value === "" ? null : Number(event.target.value) })} /></label></div>
          </section><section className="game-editor-card"><h2>Playtime &amp; notes</h2>
          <label>Playtime<CustomSelect value={playtimeMode} onChange={event => changePlaytimeMode(event.target.value as typeof playtimeMode)}><option value="synced">Use synced playtime</option><option value="fixed">Set total playtime</option><option value="adjustment">Adjust synced playtime</option></CustomSelect></label>
          {playtimeMode !== "synced" && <div className="editor-playtime-fields">{playtimeMode === "adjustment" && <label>Adjustment<CustomSelect value={playtimeDirection} onChange={event => setPlaytimeDirection(event.target.value)}><option value="add">Add</option><option value="subtract">Subtract</option></CustomSelect></label>}<label>Hours<input type="number" min="0" step="1" required value={playtimeHours} onChange={event => setPlaytimeHours(event.target.value)} /></label><label>Minutes<input type="number" min="0" max="59" step="1" required value={playtimeMinutes} onChange={event => setPlaytimeMinutes(event.target.value)} /></label><label>Seconds<input type="number" min="0" max="59" step="1" required value={playtimeSeconds} onChange={event => setPlaytimeSeconds(event.target.value)} /></label></div>}
          <label>Notes<textarea value={draft.notes} onChange={event => setDraft({ ...draft, notes: event.target.value })} /></label>
          </section></div>
          <aside className="game-editor-side">
            <section className="game-editor-card"><h2>Metadata &amp; artwork</h2>
              <p>Find this game in a provider’s catalog and autofill the fields you choose.</p>
              <button className="editor-action primary" type="button" onClick={findMatches}>Find a match</button>
            </section>
            <section className="game-editor-card"><h2>Artwork</h2>
              <div className="editor-artwork"><div>{game.cover ? <img src={game.cover} alt="Current cover" /> : <div className="editor-art-placeholder">No cover</div>}<small>Cover</small></div>{game.hero && <div><img src={game.hero} alt="Current background" /><small>Background</small></div>}</div>
              <button className="editor-action" type="button" onClick={openArtwork}>Choose artwork</button>
            </section>
            <section className="game-editor-card"><h2>Source</h2><p>{game.source}</p></section>
          </aside>
        </div></div>
        <footer className="game-editor-footer"><button className="editor-action" type="button" onClick={close}>Cancel</button><button className="editor-action primary" type="submit" disabled={saving || Boolean(draft.primaryCopyId && !platformIds.length)}>Save changes</button></footer>
      </form>
    </section>
  );
}
