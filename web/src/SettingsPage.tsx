import { useEffect, useRef, useState } from "react";
import { api, type MetadataProvider, type SteamMetadataFailure } from "./api/client";
import { ArtworkCredentialForm, ArtworkPreferencesForm } from "./ArtworkSettings";
import StoreSettings from "./StoreSettings";
import NintendoSettings from "./NintendoSettings";
import { getStoreAccount } from "./lib/storeAccounts";
import { useConnections } from "./context/ConnectionsContext";
import { useErrors } from "./context/ErrorContext";
import { useLibrary } from "./context/LibraryContext";
import { useNotifications } from "./context/NotificationsContext";
import Icon from "./Icon";
import { useRoute } from "./routing/RouteContext";
import { steamCopyAppIds } from "./types";

const steamMessages: Record<string, string> = {
  connected: "Steam connected and library synced.",
  private: "Steam connected. Set your Steam game details to public to sync your library.",
  unconfigured: "Steam connected. Configure the Steam Web API key to sync.",
  denied: "Steam sign-in was cancelled or denied.",
  failed: "Nimbi could not complete Steam sign-in.",
};

export default function SettingsPage() {
  const { providers, steam, stores, reload: reloadConnections } = useConnections();
  const { games, reload: reloadLibrary, providerSyncs } = useLibrary();
  const { reportError } = useErrors();
  const { addNotification, setActivity } = useNotifications();
  const { goToLibrary, openMetadata } = useRoute();
  const [busy, setBusy] = useState(false);
  const enrichment = useRef<AbortController | null>(null);
  const [progress, setProgress] = useState<{ provider: MetadataProvider; done: number; total: number } | null>(null);
  const [metadataMessage, setMetadataMessage] = useState<{ provider: MetadataProvider; text: string } | null>(null);
  const [unmatchedTitles, setUnmatchedTitles] = useState<string[]>([]);
  const [steamFailures, setSteamFailures] = useState<SteamMetadataFailure[]>([]);
  const [message, setMessage] = useState(() => {
    const result = new URLSearchParams(window.location.search).get("steam");
    return result ? steamMessages[result] ?? steamMessages.failed : "";
  });

  useEffect(() => {
    const url = new URL(window.location.href);
    if (!url.searchParams.has("steam")) return;
    url.searchParams.delete("steam");
    window.history.replaceState(null, "", url);
  }, []);
  useEffect(() => () => {
    enrichment.current?.abort();
    enrichment.current = null;
  }, []);

  const steamGames = games.filter(game => steamCopyAppIds(game).length === 1);

  async function enrichLibrary(provider: MetadataProvider) {
    const ids = (provider === "steam" ? steamGames : games).map(game => game.id);
    if (enrichment.current || !ids.length) return;
    const controller = new AbortController();
    enrichment.current = controller;
    setProgress({ provider, done: 0, total: ids.length });
    setActivity("metadata", { title: `${provider} metadata download`, message: `0 of ${ids.length} games checked` });
    setMetadataMessage(null);
    setUnmatchedTitles([]);
    setSteamFailures([]);
    let enriched = 0;
    let skipped = 0;
    const unmatched: string[] = [];
    const failures: SteamMetadataFailure[] = [];
    const summary = () => `${enriched} updated · ${skipped} skipped · ${unmatched.length} without a confident match`;
    try {
      const batchSize = provider === "steam" ? 1 : 10;
      for (let offset = 0; offset < ids.length; offset += batchSize) {
        const batch = ids.slice(offset, offset + batchSize);
        const result = await api.enrichMetadata(provider, batch, controller.signal);
        enriched += result.enriched;
        skipped += result.skipped;
        unmatched.push(...result.unmatched);
        failures.push(...(result.failures ?? []));
        if (enrichment.current === controller) {
          setProgress({ provider, done: offset + batch.length, total: ids.length });
          setActivity("metadata", { title: `${provider} metadata download`, message: `${offset + batch.length} of ${ids.length} games checked` });
        }
      }
      if (enrichment.current === controller) setMetadataMessage({ provider, text: summary() });
      addNotification({ kind: "system", title: `${provider} metadata download finished`, message: summary() + (failures.length ? ` · ${failures.length} failures` : "") });
    } catch (error) {
      if (enrichment.current === controller) {
        setMetadataMessage({ provider, text: controller.signal.aborted
          ? `Cancelled. Completed updates were kept. ${summary()}`
          : `Metadata download stopped. ${summary()}` });
        if (!controller.signal.aborted) reportError(error instanceof Error ? error.message : String(error));
      }
    } finally {
      setActivity("metadata", null);
      if (enrichment.current === controller) {
        setUnmatchedTitles(unmatched);
        setSteamFailures(failures);
        setProgress(null);
        enrichment.current = null;
      }
      await reloadLibrary();
    }
  }

  async function runSteamAction(action: "sync" | "disconnect") {
    if (busy) return;
    setBusy(true);
    if (action === "sync") setActivity("steam-sync", { title: "Steam library sync", message: "In progress" });
    setMessage("");
    try {
      if (action === "sync") {
        const result = await api.syncSteam();
        const summary = result.libraryPrivate
          ? "Steam game details are private. Your library was kept."
          : `${result.added} games added and ${result.updated} updated.`;
        setMessage(summary);
        addNotification({ kind: "system", title: "Steam sync", message: summary });
        await reloadLibrary();
      } else {
        await api.disconnectSteam();
        addNotification({
          kind: "account", title: "Steam disconnected", message: "Your imported games are still in the library.",
        });
        setMessage("Steam disconnected. Your imported games are still in the library.");
      }
      await reloadConnections();
    } catch (error) {
      reportError(String(error));
    } finally {
      setActivity("steam-sync", null);
      setBusy(false);
    }
  }

  return (
    <main className="site-shell settings-page">
      <aside className="glass-sidebar settings-sidebar">
        <button className="back-link" onClick={goToLibrary}><Icon name="back" /> Game Library</button>
        <div className="settings-identity"><h2>Settings</h2></div>
        <nav className="settings-nav" aria-label="Settings"><span>Accounts and integrations</span></nav>
      </aside>
      <section className="settings-content">
        <header className="settings-header">
          <div><h1>Accounts and integrations</h1><p>{games.length} games in your library</p></div>
        </header>
        {message && <p className="settings-message" role="status">{message}</p>}
        <section className="glass-panel metadata-settings-link">
          <div><h2>Library metadata</h2><p>Manage tags, categories, platforms, formats, and more.</p></div>
          <button onClick={openMetadata}>Manage metadata</button>
        </section>
        <div className="provider-grid">
          <ArtworkPreferencesForm />
          {providers.map((provider) => {
            const isSteam = provider.id === "steam";
            const isIgdb = provider.id === "igdb";
            const store = getStoreAccount(provider);
            const metadataProvider = isSteam ? "steam" : isIgdb ? "igdb" : null;
            const connected = isSteam && Boolean(steam?.connected);
            const connectedLabel = connected || (store && stores[store]?.connected);
            const launchSync = providerSyncs[provider.id];
            const capabilities = [
              provider.signIn && "Sign-in",
              provider.librarySync && "Library sync",
              provider.achievementSync && (store === "playstation" ? "Trophy sync" : "Achievement sync"),
              provider.metadataEnrichment && "Game metadata",
              provider.artwork?.configured && "Artwork",
            ].filter(Boolean);
            return (
              <article className={`provider-card provider-${provider.id} glass-panel`} key={provider.id}>
                <header><h2>{provider.label}</h2>
                  <span className={`provider-status${connectedLabel ? " connected" : ""}`}>
                    {connectedLabel ? "Connected" : provider.artwork && !provider.artwork.configured ? "Setup required"
                      : provider.installed ? "Available" : "Not installed"}
                  </span>
                </header>
                {capabilities.length > 0 && <p>{capabilities.join(" · ")}</p>}
                {launchSync && launchSync.state !== "skipped" && <p role="status">
                  Launch sync: {launchSync.state === "syncing" ? "in progress" : launchSync.state}
                  {launchSync.message ? ` · ${launchSync.message}` : ""}
                </p>}
                {store && provider.signIn && provider.signInPath && <StoreSettings provider={store} label={provider.label}
                  signInUrl={provider.signInPath} librarySync={provider.librarySync} />}
                {provider.accountFlow === "nintendo" && <NintendoSettings available={provider.librarySync} />}
                {connected && <p>{steam?.personaName ?? "Steam account"} · {steam?.importedGameCount ?? 0} imported games</p>}
                {isSteam && provider.installed && !provider.librarySync && <p>Configure a Steam Web API key on the backend to enable library sync.</p>}
                {isSteam && steam?.libraryPrivate && <p>Steam game details must be public for library sync.</p>}
                {(provider.id === "igdb" || provider.id === "steamgriddb") && <ArtworkCredentialForm provider={provider.id} />}
                {isIgdb && provider.metadataEnrichment && <p>Nimbi automatically fills in missing metadata for games without a Steam copy.</p>}
                {isSteam && <p>Download public store metadata for games with a Steam App ID. A Steam account is optional for metadata.</p>}
                {progress?.provider === provider.id && (
                  <p role="status">Checked {progress.done} of {progress.total} games…</p>
                )}
                {metadataMessage?.provider === provider.id && <p role="status">{metadataMessage.text}</p>}
                {metadataMessage?.provider === provider.id && unmatchedTitles.length > 0 && (
                  <details>
                    <summary>Games without a match ({unmatchedTitles.length})</summary>
                    <ul>{unmatchedTitles.map((title, index) => <li key={index}>{title}</li>)}</ul>
                  </details>
                )}
                {isSteam && metadataMessage?.provider === "steam" && steamFailures.length > 0 && (
                  <details open>
                    <summary>Skipped Steam Store lookups ({steamFailures.length})</summary>
                    <ul>{steamFailures.map(({ title, appId, reason }, index) =>
                      <li key={index}><strong>{title} (App ID {appId})</strong>. {reason}</li>)}</ul>
                  </details>
                )}
                {!store && <footer>
                  {metadataProvider && provider.metadataEnrichment && (
                    progress?.provider === provider.id
                      ? <button className="glass-button" onClick={() => enrichment.current?.abort()}>Cancel</button>
                      : <button className="glass-button" disabled={Boolean(progress) || !(isSteam ? steamGames.length : games.length)}
                        onClick={() => void enrichLibrary(metadataProvider)}>Download metadata</button>
                  )}
                  {isSteam && provider.installed && provider.signIn && provider.signInPath && !connected &&
                    <a className="glass-button" href={provider.signInPath}>Connect {provider.label}</a>}
                  {connected && provider.librarySync &&
                    <button className="glass-button" disabled={busy} onClick={() => void runSteamAction("sync")}>Sync library</button>}
                  {connected &&
                    <button className="glass-button" disabled={busy} onClick={() => void runSteamAction("disconnect")}>Disconnect</button>}
                </footer>}
              </article>
            );
          })}
        </div>
      </section>
    </main>
  );
}
