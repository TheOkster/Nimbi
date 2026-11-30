import CustomSelect from "./components/CustomSelect";
import { useEffect, useRef, useState } from "react";
import { api, artworkProviders, type ArtworkCandidate, type ArtworkPreferences, type ArtworkProvider, type ArtworkSlot, type IgdbMatch } from "./api/client";
import { useNotifications } from "./context/NotificationsContext";
import { useConnections } from "./context/ConnectionsContext";
import { useRoute } from "./routing/RouteContext";
import type { LibraryGame } from "./types";

const slots: Record<ArtworkSlot, string> = { cover: "Cover", background: "Background" };
const defaultPreferences: ArtworkPreferences = { cover: "steamgriddb", background: "steamgriddb" };

export default function ArtworkPicker({ game, close, refresh }: {
  game: LibraryGame;
  close: () => void;
  refresh: () => Promise<unknown>;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const uploader = useRef<HTMLInputElement>(null);
  const { addNotification } = useNotifications();
  const { providers, ready } = useConnections();
  const { openSettings } = useRoute();
  const [slot, setSlot] = useState<ArtworkSlot>("cover");
  const [preferences, setPreferences] = useState<ArtworkPreferences | null>(null);
  const [providerChoice, setProviderChoice] = useState<Partial<ArtworkPreferences>>({});
  const [candidates, setCandidates] = useState<ArtworkCandidate[]>([]);
  const [loading, setLoading] = useState(false);
  const [galleryError, setGalleryError] = useState("");
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState("");
  const [message, setMessage] = useState("");
  const [matches, setMatches] = useState<IgdbMatch[] | null>(null);
  const [retry, setRetry] = useState(0);

  const available = (Object.keys(artworkProviders) as ArtworkProvider[]).filter(id =>
    providers.some(provider => provider.id === id && provider.artwork?.configured));
  const preferred = preferences?.[slot];
  const provider = providerChoice[slot] ?? (preferred && available.includes(preferred) ? preferred : available[0]);
  const current = slot === "cover" ? game.cover : game.hero;
  const selected = slot === "cover" ? game.selectedArtwork?.coverUrl : game.selectedArtwork?.heroUrl;

  useEffect(() => {
    const element = dialog.current;
    element?.showModal();
    return () => element?.close();
  }, []);
  useEffect(() => {
    const controller = new AbortController();
    api.loadArtworkPreferences(controller.signal).then(setPreferences).catch(() => {
      if (!controller.signal.aborted) setPreferences(defaultPreferences);
    });
    return () => controller.abort();
  }, []);
  useEffect(() => {
    if (!preferences || !provider) return;
    const controller = new AbortController();
    setCandidates([]);
    setGalleryError("");
    setLoading(true);
    api.findArtwork(game.id, slot, provider, controller.signal)
      .then(setCandidates)
      .catch((error) => {
        if (!controller.signal.aborted) {
          setGalleryError(error instanceof Error ? error.message : String(error));
          addNotification({ kind: "system", title: "Artwork lookup failed", message: "Check the artwork provider settings and try again." });
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, [game.id, slot, provider, preferences, retry, addNotification]);

  async function apply(write: () => Promise<void>, description: string) {
    if (saving) return;
    setSaving(true);
    setSaveError("");
    setMessage("");
    try {
      await write();
      await refresh();
      setMessage(description);
    } catch (error) {
      setSaveError(error instanceof Error ? error.message : String(error));
      addNotification({ kind: "system", title: "Artwork operation failed", message: "Check the artwork provider settings and try again." });
    } finally {
      setSaving(false);
    }
  }

  return (
    <dialog ref={dialog} className="steam-modal artwork-dialog" aria-labelledby="artwork-title" onCancel={(event) => {
      event.preventDefault();
      if (!saving) close();
    }}>
      <button className="modal-close" aria-label="Close artwork picker" disabled={saving} onClick={close}>×</button>
      <h2 id="artwork-title">Artwork for {game.name}</h2>
      <div className="artwork-actions" role="group" aria-label="Artwork type">
        {(Object.keys(slots) as ArtworkSlot[]).map((value) => <button key={value} className="glass-button"
          aria-pressed={slot === value} disabled={saving} onClick={() => {
            if (slot === value) return;
            setCandidates([]);
            setGalleryError("");
            setMessage("");
            setSaveError("");
            setSlot(value);
          }}>{slots[value]}</button>)}
      </div>
      <section className="artwork-current">
        {current && <img src={current} className={`artwork-current-${slot}`}
          alt={`Current ${slot}`} referrerPolicy="no-referrer" />}
        <div>
          <h3>Current {slot}</h3>
          <p>{selected ? "Custom selection" : current ? "Library default" : "No image set"}</p>
          <div className="artwork-actions">
            <button className="glass-button" disabled={saving} onClick={() => uploader.current?.click()}>Upload image</button>
            {selected && <button className="glass-button" disabled={saving}
              onClick={() => void apply(() => api.resetArtwork(game.id, slot), `${slots[slot]} reset.`)}>Reset to default</button>}
          </div>
          <input ref={uploader} type="file" accept="image/jpeg,image/png,image/webp" hidden onChange={(event) => {
            const file = event.currentTarget.files?.[0];
            event.currentTarget.value = "";
            if (file) void apply(() => api.uploadArtwork(game.id, slot, file), `${slots[slot]} saved.`);
          }} />
        </div>
      </section>
      {saveError && <p role="alert">{saveError}</p>}
      {message && <p role="status">{message}</p>}
      {!ready || !preferences ? <p role="status">Loading artwork settings…</p> : available.length === 0 ? (
        <div className="artwork-actions">
          <p>Set up IGDB or SteamGridDB to browse images.</p>
          <button className="glass-button" disabled={saving} onClick={() => { close(); openSettings(); }}>Open Settings</button>
        </div>
      ) : (
        <>
          <label className="artwork-source">Browse provider
            <CustomSelect value={provider} disabled={saving} onChange={(event) => {
              setCandidates([]);
              setGalleryError("");
              setProviderChoice({ ...providerChoice, [slot]: event.target.value as ArtworkProvider });
            }}>
              {available.map(id => <option key={id} value={id}>{artworkProviders[id]}</option>)}
            </CustomSelect>
          </label>
          {provider === "igdb" && <div className="artwork-actions">
            <button className="glass-button" disabled={saving} onClick={() => void apply(async () => {
              setMatches(await api.findIgdbMatches(game.id));
            }, "Select the correct IGDB game below.")}>Choose IGDB game</button>
            {game.igdbId && <button className="glass-button" disabled={saving} onClick={() => void apply(async () => {
              await api.setIgdbMatch(game.id, null); setMatches(null); setRetry(value => value + 1);
            }, "IGDB match cleared.")}>Clear IGDB match</button>}
          </div>}
          {provider === "igdb" && matches && <section aria-label="IGDB game matches">
            <p>Choose the correct game. Existing downloaded metadata is kept.</p>
            {matches.length === 0 && <p>No IGDB games found.</p>}
            {matches.map(match => <button key={match.id} type="button" className="glass-button" disabled={saving}
              onClick={() => void apply(async () => {
                await api.setIgdbMatch(game.id, match.id); setMatches(null); setRetry(value => value + 1);
              }, "IGDB match saved.")}>
              {match.coverUrl && <img src={match.coverUrl} alt="" width="44" referrerPolicy="no-referrer" />}
              {match.name} {match.year ? `(${match.year})` : "(year unknown)"} · {match.platforms.join(", ")}
            </button>)}
          </section>}
          {loading ? <p role="status">Looking for artwork…</p> : galleryError ? (
            <div className="artwork-actions">
              <p role="alert">{galleryError}</p>
              <button className="glass-button" onClick={() => setRetry(retry + 1)}>Retry</button>
            </div>
          ) : candidates.length === 0 ? <p>No matching {slot === "cover" ? "covers" : "backgrounds"} found.</p> : (
            <div className={`artwork-candidates artwork-candidates-${slot}`}>
              {candidates.map(({ url, previewUrl }, index) => <button key={url} type="button"
                disabled={saving || selected === url} className="glass-button"
                aria-label={selected === url ? `Selected ${slot}` : `Use ${slot} ${index + 1}`}
                onClick={() => {
                  if (provider) void apply(() => api.selectArtwork(game.id, slot, provider, url), `${slots[slot]} saved.`);
                }}>
                <img src={previewUrl} alt="" loading="lazy" referrerPolicy="no-referrer" />
                <span>{selected === url ? "Selected" : current === url ? "Keep this image" : "Use image"}</span>
              </button>)}
            </div>
          )}
        </>
      )}
    </dialog>
  );
}
