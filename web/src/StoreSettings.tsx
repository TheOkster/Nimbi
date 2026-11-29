import { useState } from "react";
import { api, type AccountStore } from "./api/client";
import { useConnections } from "./context/ConnectionsContext";
import { useNotifications } from "./context/NotificationsContext";
import { useLibrary } from "./context/LibraryContext";

import { desktopSignIn, forgetHumbleSignIn, forgetBattleNetSignIn, hasDesktopSignIn, openDesktopSignInPage, openIntegrationLogs } from "./lib/desktopSignIn";
import { storeAccountActions } from "./lib/storeAccounts";

export default function StoreSettings({ provider, label, signInUrl, librarySync }: {
  provider: AccountStore;
  label: string;
  signInUrl: string;
  librarySync: boolean;
}) {
  const { addNotification, setActivity } = useNotifications();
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
    setActivity(`store-${provider}`, { title: `${label} ${action === "disconnect" ? "disconnect" : "library sync"}`, message: "In progress" });
    setMessage("");
    setError("");
    try {
      if (action === "disconnect") {
          if ((provider === "humble" || provider === "battlenet") && nativeAvailable) {
            const cleared = await (provider === "humble" ? forgetHumbleSignIn() : forgetBattleNetSignIn());
            if (cleared.error) throw new Error(cleared.error);
          }
        await api.disconnectStore(provider);
        setMessage(`${label} disconnected.`);
      } else {
        let result;
        if (action === "connect-native" || ((provider === "humble" || provider === "battlenet") && action === "sync")) {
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
      addNotification({ kind: "system", title: `${label} operation failed`, message: "Check the provider settings and integration logs for details." });
    } finally {
      setActivity(`store-${provider}`, null);
      setCode("");
      await reloadConnections();
      setBusy(false);
    }
  }

  const manualSignIn = provider === "humble" || provider === "amazon" || provider === "battlenet" ? null : (
    <form className="artwork-settings-form" autoComplete="off" onSubmit={event => {
      event.preventDefault();
      void run("connect");
    }}>
      <a href={signInUrl} target="_blank" rel="noreferrer" onClick={event => {
        if (provider !== "ea" && provider !== "ubisoft" && openDesktopSignInPage(provider)) event.preventDefault();
      }}>Sign in on {label} ↗</a>
      {provider === "playstation" && <a href="https://ca.account.sony.com/api/v1/ssocookie"
        target="_blank" rel="noreferrer" onClick={event => {
          if (openDesktopSignInPage("playstation-token")) event.preventDefault();
        }}>Get your NPSSO from Sony after signing in ↗</a>}
      <label>{storeAccountActions(provider).codeLabel}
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
          {nativeAvailable && provider !== "ea" ? (
            <div className="artwork-settings-form">
              <button className="glass-button" disabled={busy} onClick={() => void run("connect-native")}>Sign in to {label}</button>
              {provider !== "humble" && provider !== "amazon" && provider !== "battlenet" && <details><summary>{provider === "playstation" ? "Sign in with NPSSO" : "Sign in with a code"}</summary>{manualSignIn}</details>}
            </div>
          ) : manualSignIn}
          {reconnect && <button className="glass-button" type="button" disabled={busy} onClick={() => setReconnect(false)}>Cancel</button>}
        </>
      )}
      {message && <p role="status">{message}</p>}
      {provider === "ea" && <p>EA access tokens expire; reconnect with a fresh token if sync is rejected.</p>}
      {provider === "ubisoft" && <p>Unofficial integration. Enable Remember me for background sync. Without it, the connection lasts only until the session expires or Nimbi closes. Nimbi never saves your password.</p>}
      {provider === "humble" && <p>Humble sign-in uses a persistent macOS WebKit session. Nimbi imports only games with a direct DRM-free download and never stores your Humble password.</p>}
      {error && <p role="alert">{error}</p>}
      {nativeAvailable && ["humble", "xbox", "amazon", "battlenet"].includes(provider) &&
        <button className="glass-button" type="button" onClick={openIntegrationLogs}>Open integration logs</button>}
      {busy && <p role="status">Working with {label}…</p>}
      {status?.connected && !reconnect && <footer>
        {librarySync && <button className="glass-button" disabled={busy} onClick={() => void run("sync")}>Sync library</button>}
        <button className="glass-button" disabled={busy} onClick={() => setReconnect(true)}>Reconnect</button>
        <button className="glass-button" disabled={busy} onClick={() => void run("disconnect")}>Disconnect</button>
      </footer>}
    </>
  );
}
