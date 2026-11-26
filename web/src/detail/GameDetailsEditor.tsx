import { useState, type FormEvent } from "react";
import { api } from "../api/client";
import { libraryStatus, platformKey, type CopyFormat, type LibraryCatalog, type LibraryGame } from "../types";

export default function GameDetailsEditor({ game, catalog, storefrontLabel, saving, saveChanges, close }: {
  game: LibraryGame;
  catalog: LibraryCatalog;
  storefrontLabel: string;
  saving: boolean;
  saveChanges: (write: () => Promise<void>, onSaved: () => void) => Promise<void>;
  close: () => void;
}) {
  const [draft, setDraft] = useState(() => ({ ...game, tags: [...game.tags] }));
  const draftStatus = libraryStatus(catalog, draft.statusId);

  function saveEditor(event: FormEvent) {
    event.preventDefault();
    void saveChanges(() => api.editGame(game.id, {
      copyId: draft.primaryCopyId ?? null, platformId: draft.platformId ?? "",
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
          {draft.primaryCopyId && <div className="edit-row">
            <label>
              Platform
              <select
                value={platformKey(draft)}
                onChange={(event) => {
                  const platform = catalog.platforms.find(({ id }) => id === event.target.value);
                  if (platform) setDraft({ ...draft, platformId: platform.id, platform: platform.label });
                  else setDraft({ ...draft, platformId: game.platformId, platform: game.platform });
                }}
              >
                {!catalog.platforms.some(({ id }) => id === game.platformId) && (
                  <option value={platformKey(game)}>{game.platform}</option>
                )}
                {catalog.platforms.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
              </select>
            </label>
            <label>
              Format
              <select
                value={draft.format ?? ""}
                onChange={(event) => setDraft({ ...draft, format: (event.target.value || null) as CopyFormat | null })}
              >
                <option value="">Unspecified</option><option>Digital</option><option>Physical</option>
              </select>
            </label>
          </div>}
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
          <button type="submit" disabled={saving}>Save library details</button>
        </form>
      </section>
    </div>
  );
}
