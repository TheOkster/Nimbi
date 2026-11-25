import { useEffect, useState } from "react";
import { api } from "./api/client";
import { useConnections } from "./context/ConnectionsContext";
import { useErrors } from "./context/ErrorContext";
import { useLibrary } from "./context/LibraryContext";
import { useNotifications } from "./context/NotificationsContext";
import Icon from "./Icon";
import { useRoute } from "./routing/RouteContext";

const steamMessages: Record<string, string> = {
  connected: "Steam connected and library synced.",
  private: "Steam connected. Set your Steam game details to public to sync your library.",
  unconfigured: "Steam connected. Configure the Steam Web API key to sync.",
  denied: "Steam sign-in was cancelled or denied.",
  failed: "Nimbi could not complete Steam sign-in.",
};

export default function SettingsPage() {
  const { providers, steam, reload: reloadConnections } = useConnections();
  const { games, reload: reloadLibrary } = useLibrary();
  const { reportError } = useErrors();
  const { addNotification } = useNotifications();
  const { goToLibrary } = useRoute();
  const [busy, setBusy] = useState(false);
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

  async function runSteamAction(action: "sync" | "disconnect") {
    if (busy) return;
    setBusy(true);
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
        <div className="provider-grid">
          {providers.map((provider) => {
            const isSteam = provider.id === "steam";
            const connected = isSteam && Boolean(steam?.connected);
            const capabilities = [
              provider.signIn && "Sign-in",
              provider.librarySync && "Library sync",
              provider.achievementSync && "Achievement sync",
            ].filter(Boolean);
            return (
              <article className={`provider-card provider-${provider.id} glass-panel`} key={provider.id}>
                <header><h2>{provider.label}</h2>
                  <span className={`provider-status${connected ? " connected" : ""}`}>
                    {connected ? "Connected" : provider.installed ? "Available" : "Not installed"}
                  </span>
                </header>
                {capabilities.length > 0 && <p>{capabilities.join(" · ")}</p>}
                {connected && <p>{steam?.personaName ?? "Steam account"} · {steam?.importedGameCount ?? 0} imported games</p>}
                {isSteam && provider.installed && !provider.librarySync && <p>Configure a Steam Web API key on the backend to enable library sync.</p>}
                {isSteam && steam?.libraryPrivate && <p>Steam game details must be public for library sync.</p>}
                <footer>
                  {provider.installed && provider.signIn && provider.signInPath && !connected &&
                    <a className="glass-button" href={provider.signInPath}>Connect {provider.label}</a>}
                  {connected && provider.librarySync &&
                    <button className="glass-button" disabled={busy} onClick={() => void runSteamAction("sync")}>Sync library</button>}
                  {connected &&
                    <button className="glass-button" disabled={busy} onClick={() => void runSteamAction("disconnect")}>Disconnect</button>}
                </footer>
              </article>
            );
          })}
        </div>
      </section>
    </main>
  );
}
