import { useEffect, useState } from "react";
import { disconnectSteam, fetchSteamStatus, syncSteamLibrary } from "../api/client";
import type { SteamConnectionStatus } from "../types/game";

const messages: Record<string, string> = {
  connected: "Steam connected. Public games were imported.",
  private:
    "Steam is connected, but the game list is hidden. Set Game details to Public in Steam privacy settings, then sync.",
  unconfigured: "Steam sign-in worked, but this server has no Steam Web API key configured.",
  denied: "Steam sign-in was cancelled.",
  failed: "Steam sign-in could not be verified.",
  rate_limited: "Steam was just synced. Try again in a minute."
};

interface SteamConnectProps {
  onLibraryChanged: () => void;
}

export function SteamConnect({ onLibraryChanged }: SteamConnectProps) {
  const [status, setStatus] = useState<SteamConnectionStatus | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const code = params.get("steam");
    if (code && messages[code]) {
      setNotice(messages[code]);
      params.delete("steam");
      const next = `${window.location.pathname}${params.toString() ? `?${params}` : ""}`;
      window.history.replaceState({}, "", next);
    }

    fetchSteamStatus()
      .then(setStatus)
      .catch(() => setNotice("Unable to load Steam connection."));
  }, []);

  const onSync = async () => {
    setBusy(true);
    try {
      const result = await syncSteamLibrary();
      setStatus(await fetchSteamStatus());
      setNotice(
        result.libraryPrivate
          ? messages.private
          : `Imported ${result.imported} Steam games (${result.added} new, ${result.updated} updated).`
      );
      onLibraryChanged();
    } catch (reason) {
      setNotice(reason instanceof Error ? reason.message : messages.failed);
    } finally {
      setBusy(false);
    }
  };

  const onDisconnect = async () => {
    if (!window.confirm("Disconnect Steam? Imported games stay in your library.")) return;
    setBusy(true);
    try {
      await disconnectSteam();
      setStatus(await fetchSteamStatus());
      setNotice("Steam disconnected.");
    } catch (reason) {
      setNotice(reason instanceof Error ? reason.message : "Unable to disconnect Steam.");
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="steam-connect">
      <p className="section-label">Steam</p>
      {status?.connected ? (
        <div className="steam-account">
          {status.avatarUrl && <img src={status.avatarUrl} alt="" />}
          <div>
            <strong>{status.personaName}</strong>
            <span>
              {status.libraryPrivate
                ? "Game details are private"
                : `${status.importedGameCount ?? 0} games synced`}
            </span>
          </div>
        </div>
      ) : (
        <p className="steam-copy">
          Sign in through Steam. Nimbi never sees your password and only reads a public game list.
        </p>
      )}
      {notice && <p className="steam-notice">{notice}</p>}
      <div className="steam-actions">
        {status?.connected ? (
          <>
            <button type="button" className="steam-button" onClick={onSync} disabled={busy || !status.importConfigured}>
              {busy ? "Syncing…" : "Sync library"}
            </button>
            <button type="button" className="steam-text-button" onClick={onDisconnect} disabled={busy}>
              Disconnect
            </button>
          </>
        ) : (
          <a className="steam-button" href="/api/sources/steam/connect">
            Connect Steam
          </a>
        )}
      </div>
      {status && !status.importConfigured && (
        <p className="steam-copy">This server still needs an operator Steam Web API key to import games.</p>
      )}
    </section>
  );
}
