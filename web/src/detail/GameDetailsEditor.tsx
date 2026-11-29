import { useState, type FormEvent } from "react";
import { api } from "../api/client";
import { useLibrary } from "../context/LibraryContext";
import { libraryStatus, type CopyFormat, type LibraryCatalog, type LibraryGame } from "../types";

export default function GameDetailsEditor({ game, catalog, storefrontLabel, saving, saveChanges, close }: {
  game: LibraryGame;
  catalog: LibraryCatalog;
  storefrontLabel: string;
  saving: boolean;
  saveChanges: (write: () => Promise<void>, onSaved: () => void) => Promise<void>;
  close: () => void;
}) {
  const [draft, setDraft] = useState(() => ({ ...game, tags: [...game.tags] }));
  const { games } = useLibrary();
  const [tagSearch, setTagSearch] = useState("");
  const [createdTags, setCreatedTags] = useState<string[]>([]);
  const tagOptions = [...new Set([...catalog.tags.map(item => item.label), ...games.flatMap(item => item.tags), ...game.tags, ...createdTags])]
    .sort((a, b) => a.localeCompare(b));
  const filteredTags = tagOptions.filter(tag => tag.toLocaleLowerCase().includes(tagSearch.trim().toLocaleLowerCase()));
  const canCreateTag = tagSearch.trim() && !tagOptions.some(tag => tag.toLocaleLowerCase() === tagSearch.trim().toLocaleLowerCase());
  const [platformIds, setPlatformIds] = useState(() => game.copyPlatforms.map(({ id }) => id));
  const draftStatus = libraryStatus(catalog, draft.statusId);
  const platformOptions = [...catalog.platforms, ...game.copyPlatforms.filter(
    platform => !catalog.platforms.some(({ id }) => id === platform.id))];

  function saveEditor(event: FormEvent) {
    event.preventDefault();
    const platformsChanged = platformIds.length !== game.copyPlatforms.length ||
      game.copyPlatforms.some(({ id }) => !platformIds.includes(id));
    void saveChanges(() => api.editGame(game.id, {
      copyId: draft.primaryCopyId ?? null,
      platformIds: platformsChanged ? platformIds : undefined,
      storefrontId: draft.storefrontId, format: draft.format,
      statusId: draft.statusId, category: draft.category, tags: draft.tags, sortTitle: draft.sortTitle,
    }), close);
  }

  return (
    <div className="modal-backdrop" onMouseDown={(event) => event.target === event.currentTarget && close()}>
      <section className="steam-modal edit-modal" role="dialog" aria-modal="true">
        <button className="modal-close" onClick={close}>×</button>
        <p className="side-kicker">Library record</p>
        <h2>Edit {game.name}</h2>
        <form onSubmit={saveEditor}>
          <label>
            Sort name
            <input value={draft.sortTitle ?? ""} onChange={event => setDraft({ ...draft, sortTitle: event.target.value })} placeholder={game.name} />
            <small>Optional. Used for name sorting; leave blank to use the game title.</small>
          </label>
          {draft.primaryCopyId && <>
            <fieldset className="edit-platforms">
              <legend>Platforms</legend>
              <div className="edit-row">
                {platformOptions.map(({ id, label }) => (
                  <label key={id}>
                    <input type="checkbox" checked={platformIds.includes(id)}
                      onChange={event => {
                        const checked = event.target.checked;
                        setPlatformIds(ids => checked ? [...ids, id] : ids.filter(value => value !== id));
                      }} />
                    {label}
                  </label>
                ))}
              </div>
              {platformIds.length === 0 && <p role="status">Select at least one platform.</p>}
            </fieldset>
            <label>
              Format
              <select
                value={draft.format ?? ""}
                onChange={(event) => setDraft({ ...draft, format: (event.target.value || null) as CopyFormat | null })}
              >
                <option value="">Unspecified</option>
                {draft.format && !catalog.formats.some(item => item.label === draft.format) && <option>{draft.format}</option>}
                {catalog.formats.map(item => <option key={item.id} value={item.label}>{item.label}</option>)}
              </select>
            </label>
          </>}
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
              <select value={draft.category} onChange={event => setDraft({ ...draft, category: event.target.value })}>
                {[...new Set(["Uncategorized", ...catalog.categories.map(item => item.label), ...games.map(item => item.category), draft.category])]
                  .map(category => <option key={category} value={category}>{category}</option>)}
              </select>
            </label>
          </div>
          <fieldset className="edit-tags">
            <legend>Tags</legend>
            <details className="tag-picker" onKeyDown={event => {
              if (event.key === "Escape") {
                event.currentTarget.open = false;
                event.currentTarget.querySelector("summary")?.focus();
                event.stopPropagation();
              }
            }}>
              <summary>{draft.tags.length ? draft.tags.join(", ") : "Select tags"}</summary>
              <div className="tag-picker-menu">
                <input aria-label="Search tags" value={tagSearch} onChange={event => setTagSearch(event.target.value)} placeholder="Search tags" />
                <div className="tag-picker-options">
                  {filteredTags.map(tag => <label key={tag}>
                    <input type="checkbox" checked={draft.tags.includes(tag)} onChange={event => {
                      const checked = event.target.checked;
                      setDraft(current => ({ ...current, tags: checked ? [...current.tags, tag] : current.tags.filter(value => value !== tag) }));
                    }} />
                    {tag}
                  </label>)}
                  {!filteredTags.length && !canCreateTag && <p>No tags available</p>}
                </div>
                {canCreateTag && <button type="button" onClick={() => {
                  const tag = tagSearch.trim();
                  setCreatedTags(current => [...current, tag]);
                  setDraft(current => ({ ...current, tags: [...current.tags, tag] }));
                  setTagSearch("");
                }}>Add “{tagSearch.trim()}”</button>}
              </div>
            </details>
          </fieldset>
          <button type="submit" disabled={saving || Boolean(draft.primaryCopyId && !platformIds.length)}>Save library details</button>
        </form>
      </section>
    </div>
  );
}
