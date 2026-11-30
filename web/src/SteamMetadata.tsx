import CustomSelect from "./components/CustomSelect";
import { useState, type FormEvent } from "react";
import { api } from "./api/client";
import Icon from "./Icon";
import { steamCopyAppIds, type LibraryGame } from "./types";

export default function SteamMetadata({ game, refresh }: { game: LibraryGame; refresh: () => Promise<unknown> }) {
  const [reference, setReference] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [error, setError] = useState("");
  const ownedIds = steamCopyAppIds(game);

  async function download(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    setBusy(true);
    setMessage("");
    setError("");
    try {
      const result = await api.enrichGameFromSteam(game.id, ownedIds.length === 1 ? undefined : reference.trim());
      const failure = result.failures?.[0];
      if (failure) {
        setError(`App ID ${failure.appId}. ${failure.reason}`);
        return;
      }
      if (result.unmatched.length) {
        setError("Steam has no public metadata for that App ID.");
        return;
      }
      await refresh();
      setMessage(result.enriched ? "Steam metadata downloaded." : "Steam metadata was already downloaded.");
    } catch (error) {
      setError(error instanceof Error ? error.message : String(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <div className="source-record">
        <span className="source-record-mark"><Icon name="steam" /></span>
        <div>
          <strong>Steam Store metadata</strong>
          <small>{game.steamAppId ? `App ID ${game.steamAppId}` : "Description, release date, credits, genres and screenshots"}</small>
          {game.steamMetadataAppId && <small>Steam redirects to store listing {game.steamMetadataAppId}</small>}
        </div>
      </div>
      {!game.steamAppId && <form className="steam-metadata-form" onSubmit={(event) => void download(event)}>
        {ownedIds.length === 0 && <label>Steam store link or App ID
          <input required value={reference} maxLength={2048} autoComplete="off" spellCheck={false}
            disabled={busy} onChange={(event) => setReference(event.target.value)} />
        </label>}
        {ownedIds.length > 1 && <label>Steam App ID
          <CustomSelect required value={reference} disabled={busy} onChange={(event) => setReference(event.target.value)}>
            <option value="">Choose an App ID</option>
            {ownedIds.map(id => <option key={id} value={id}>{id}</option>)}
          </CustomSelect>
        </label>}
        <button className="glass-button" disabled={busy || (ownedIds.length !== 1 && !reference.trim())}>
          {busy ? "Downloading…" : "Download Steam metadata"}
        </button>
      </form>}
      {message && <p role="status">{message}</p>}
      {error && <p role="alert">{error}</p>}
    </>
  );
}
