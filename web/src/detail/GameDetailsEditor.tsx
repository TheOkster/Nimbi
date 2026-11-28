import { useState, type FormEvent } from "react";
import { api } from "../api/client";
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
      statusId: draft.statusId, category: draft.category, tags: draft.tags,
    }), close);
  }

  return (
    <div className="modal-backdrop" onMouseDown={(event) => event.target === event.currentTarget && close()}>
      <section className="steam-modal edit-modal" role="dialog" aria-modal="true">
        <button className="modal-close" onClick={close}>×</button>
        <p className="side-kicker">Library record</p>
        <h2>Edit {game.name}</h2>
        <form onSubmit={saveEditor}>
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
                <option value="">Unspecified</option><option>Digital</option><option>Physical</option>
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
          <button type="submit" disabled={saving || Boolean(draft.primaryCopyId && !platformIds.length)}>Save library details</button>
        </form>
      </section>
    </div>
  );
}
