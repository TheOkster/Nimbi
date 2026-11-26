import { useState } from "react";
import { api, type AccountStore } from "./api/client";
import { useConnections } from "./context/ConnectionsContext";
import { useLibrary } from "./context/LibraryContext";

import { desktopSignIn, hasDesktopSignIn, openDesktopSignInPage } from "./lib/desktopSignIn";

export default function StoreSettings({ provider, label, signInUrl }: {
  provider: AccountStore;
  label: string;
  signInUrl: string;
}) {
  const { stores, reload: reloadConnections } = useConnections();
  const status = stores[provider];
  const { reload: reloadLibrary, gogActivitySyncing } = useLibrary();
  const [code, setCode] = useState("");
  const [reconnect, setReconnect] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [error, setError] = useState("");
  const nativeAvailable = hasDesktopSignIn();

  async function run(action: "connect" | "connect-native" | "sync" | "disconnect") {
    if (busy) return;
    setBusy(true);
    setMessage("");
    setError("");
    try {
      if (action === "disconnect") {
        await api.disconnectStore(provider);
        setMessage(`${label} disconnected.`);
      } else {
        let result;
        if (action === "connect-native") {
          const response = await desktopSignIn(provider);
          if (response.cancelled) return;
          if (!response.import) throw new Error(response.error ?? `Nimbi could not connect your ${label} account.`);
          result = response.import;
        } else {
          result = action === "connect" ? await api.connectStore(provider, code) : await api.syncStore(provider);
        }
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

  const manualSignIn = (
    <form className="artwork-settings-form" autoComplete="off" onSubmit={event => {
      event.preventDefault();
      void run("connect");
    }}>
      <a href={signInUrl} target="_blank" rel="noreferrer" onClick={event => {
        if (openDesktopSignInPage(provider)) event.preventDefault();
      }}>Sign in on {label} ↗</a>
      {provider === "playstation" && <a href="https://ca.account.sony.com/api/v1/ssocookie"
        target="_blank" rel="noreferrer" onClick={event => {
          if (openDesktopSignInPage("playstation-token")) event.preventDefault();
        }}>Get your NPSSO from Sony after signing in ↗</a>}
      <label>{provider === "playstation" ? "Paste the NPSSO value or JSON from Sony"
        : provider === "gog" ? "Paste the URL from your browser after signing in" : "Paste the authorization code from Epic"}
        <input type="password" required value={code} maxLength={4096} disabled={busy}
          onChange={event => setCode(event.target.value)} />
      </label>
      <div className="artwork-actions">
        <button className="glass-button" disabled={busy || !code.trim()}>Connect and sync</button>
      </div>
    </form>
  );

  return (
    <>
      {status?.connected && <p>{status.displayName ?? `${label} account`} · {status.importedGameCount ?? "No"} games synced</p>}
      {provider === "gog" && status?.connected && gogActivitySyncing && <p role="status">Syncing GOG playtime and achievements…</p>}
      {(!status?.connected || reconnect) && (
        <>
          {nativeAvailable ? (
            <div className="artwork-settings-form">
              <button className="glass-button" disabled={busy} onClick={() => void run("connect-native")}>Sign in to {label}</button>
              <details><summary>{provider === "playstation" ? "Sign in with NPSSO" : "Sign in with a code"}</summary>{manualSignIn}</details>
            </div>
          ) : manualSignIn}
          {reconnect && <button className="glass-button" type="button" disabled={busy} onClick={() => setReconnect(false)}>Cancel</button>}
        </>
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
