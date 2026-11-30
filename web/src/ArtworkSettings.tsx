import CustomSelect from "./components/CustomSelect";
import { useEffect, useState, type FormEvent } from "react";
import { api, artworkProviders, type ArtworkPreferences, type ArtworkProvider } from "./api/client";
import { useConnections } from "./context/ConnectionsContext";

const providerSetup = {
  igdb: { url: "https://dev.twitch.tv/console/apps", label: "Open Twitch Developer Console" },
  steamgriddb: { url: "https://www.steamgriddb.com/profile/preferences/api", label: "Get a SteamGridDB API key" },
};

export function ArtworkCredentialForm({ provider }: { provider: ArtworkProvider }) {
  const { providers, reload } = useConnections();
  const status = providers.find(({ id }) => id === provider)?.artwork;
  const [clientId, setClientId] = useState("");
  const [secret, setSecret] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const isIgdb = provider === "igdb";

  async function update(remove: boolean) {
    setBusy(true);
    setError("");
    setMessage("");
    try {
      if (remove) await api.removeArtworkCredentials(provider);
      else await api.saveArtworkCredentials(provider, secret, isIgdb ? clientId : undefined);
      setSecret("");
      setClientId("");
      await reload();
      setMessage(remove ? "Saved credentials removed." : "Credentials saved.");
    } catch (error) {
      setError(error instanceof Error ? error.message : String(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="artwork-settings-form" autoComplete="off" onSubmit={(event) => {
      event.preventDefault();
      if (!busy) void update(false);
    }}>
      <p>{isIgdb ? "Create a confidential Twitch application to use IGDB artwork and metadata."
        : "Use a SteamGridDB API key to browse community-made covers and backgrounds."}</p>
      <a href={providerSetup[provider].url} target="_blank" rel="noreferrer" onClick={(event) => {
        const bridge = window.external as External & { sendMessage?: (message: string) => void };
        if (bridge?.sendMessage) {
          event.preventDefault();
          bridge.sendMessage(`artwork-setup:${provider}`);
        }
      }}>{providerSetup[provider].label} ↗</a>
      {isIgdb && <label>Twitch client ID
        <input required value={clientId} onChange={(event) => setClientId(event.target.value)} maxLength={256} spellCheck={false} />
      </label>}
      <label>{isIgdb ? "Twitch client secret" : "SteamGridDB API key"}
        <input type="password" autoComplete="new-password" required value={secret}
          onChange={(event) => setSecret(event.target.value)} maxLength={256} />
      </label>
      <div className="artwork-actions">
        <button className="glass-button" disabled={busy} type="submit">{status?.saved ? "Replace credentials" : "Save credentials"}</button>
        {status?.saved && <button className="glass-button" disabled={busy} type="button" onClick={() => void update(true)}>Remove</button>}
      </div>
      {(error || status?.error) && <p role="alert">{error || status?.error}</p>}
      {message && <p role="status">{message}</p>}
    </form>
  );
}

export function ArtworkPreferencesForm() {
  const [preferences, setPreferences] = useState<ArtworkPreferences | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [saved, setSaved] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    api.loadArtworkPreferences(controller.signal).then(setPreferences).catch((error) => {
      if (!controller.signal.aborted) setError(String(error));
    });
    return () => controller.abort();
  }, []);

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!preferences || busy) return;
    setBusy(true);
    setError("");
    try {
      await api.saveArtworkPreferences(preferences);
      setSaved(true);
    } catch (error) {
      setError(error instanceof Error ? error.message : String(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <article className="provider-card glass-panel">
      <header><h2>Artwork preferences</h2></header>
      <p>Choose which provider opens first for each artwork type.</p>
      {preferences && <form className="artwork-settings-form" onSubmit={(event) => void save(event)}>
        {(["cover", "background"] as const).map((slot) => <label key={slot}>
          {slot === "cover" ? "Cover provider" : "Background provider"}
          <CustomSelect value={preferences[slot]} disabled={busy} onChange={(event) => {
            setSaved(false);
            setPreferences({ ...preferences, [slot]: event.target.value as ArtworkProvider });
          }}>
            {Object.entries(artworkProviders).map(([id, label]) => <option key={id} value={id}>{label}</option>)}
          </CustomSelect>
        </label>)}
        <div className="artwork-actions"><button className="glass-button" disabled={busy}>Save preferences</button></div>
      </form>}
      {error && <p role="alert">{error}</p>}
      {saved && <p role="status">Preferences saved.</p>}
    </article>
  );
}
