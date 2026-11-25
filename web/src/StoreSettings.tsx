import { useState } from "react";
import { api, type AccountStore } from "./api/client";
import { useConnections } from "./context/ConnectionsContext";
import { useLibrary } from "./context/LibraryContext";

export default function StoreSettings({ provider, label, signInUrl }: {
  provider: AccountStore;
  label: string;
  signInUrl: string;
}) {
  const { stores, reload: reloadConnections } = useConnections();
  const status = stores[provider];
  const { reload: reloadLibrary } = useLibrary();
  const [code, setCode] = useState("");
  const [reconnect, setReconnect] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [error, setError] = useState("");

  async function run(action: "connect" | "sync" | "disconnect") {
    if (busy) return;
    setBusy(true);
    setMessage("");
    setError("");
    try {
      if (action === "disconnect") {
        await api.disconnectStore(provider);
        setMessage(`${label} disconnected.`);
      } else {
        const result = action === "connect" ? await api.connectStore(provider, code) : await api.syncStore(provider);
        setMessage(`${result.added} games added · ${result.updated} updated`);
        await reloadLibrary();
      }
      setReconnect(false);
    } catch (error) {
      setError(error instanceof Error ? error.message : String(error));
    } finally {
      setCode("");
      await reloadConnections();
      setBusy(false);
    }
  }

  return (
    <>
      {status?.connected && <p>{status.displayName ?? `${label} account`} · {status.importedGameCount ?? "No"} games synced</p>}
      {(!status?.connected || reconnect) && (
        <form className="artwork-settings-form" autoComplete="off" onSubmit={event => {
          event.preventDefault();
          void run("connect");
        }}>
          <a href={signInUrl} target="_blank" rel="noreferrer" onClick={event => {
            const bridge = window.external as External & { sendMessage?: (message: string) => void };
            if (bridge?.sendMessage) {
              event.preventDefault();
              bridge.sendMessage(`sign-in:${provider}`);
            }
          }}>Sign in on {label} ↗</a>
          <label>{provider === "gog" ? "Paste the URL from your browser after signing in" : "Paste the authorization code from Epic"}
            <input type="password" required value={code} maxLength={4096} disabled={busy}
              onChange={event => setCode(event.target.value)} />
          </label>
          <div className="artwork-actions">
            <button className="glass-button" disabled={busy || !code.trim()}>Connect and sync</button>
            {reconnect && <button className="glass-button" type="button" disabled={busy} onClick={() => setReconnect(false)}>Cancel</button>}
          </div>
        </form>
      )}
      {message && <p role="status">{message}</p>}
      {error && <p role="alert">{error}</p>}
      {busy && <p role="status">Working with {label}…</p>}
      {status?.connected && !reconnect && <footer>
        <button className="glass-button" disabled={busy} onClick={() => void run("sync")}>Sync library</button>
        <button className="glass-button" disabled={busy} onClick={() => setReconnect(true)}>Reconnect</button>
        <button className="glass-button" disabled={busy} onClick={() => void run("disconnect")}>Disconnect</button>
      </footer>}
    </>
  );
}
