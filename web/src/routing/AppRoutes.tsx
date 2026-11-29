import { useCallback, useEffect, useRef, useState } from "react";
import { api, ApiError } from "../api/client";
import DetailPage from "../DetailPage";
import LibraryPage from "../LibraryPage";
import MissingGame from "../components/MissingGame";
import StartupFailure from "../components/StartupFailure";
import SettingsPage from "../SettingsPage";
import MetadataManager from "../MetadataManager";
import { useConnections } from "../context/ConnectionsContext";
import { useLibrary } from "../context/LibraryContext";
import type { LibraryGame } from "../types";
import { useRoute } from "./RouteContext";

export default function AppRoutes() {
  const { route } = useRoute();
  const {
    ready: libraryReady,
    loadError: libraryLoadError,
    reload: reloadLibrary,
  } = useLibrary();
  const {
    ready: connectionsReady,
    loadError: connectionsLoadError,
    reload: reloadConnections,
  } = useConnections();

  const loading = !libraryReady || !connectionsReady;
  const startupError = libraryLoadError || connectionsLoadError;

  if (loading) {
    return <main className="detail-loading" aria-label="Loading library"><span /></main>;
  }

  if (startupError) {
    return (
      <StartupFailure
        title="Nimbi could not start"
        message={startupError}
        onRetry={() => {
          reloadLibrary();
          reloadConnections();
        }}
      />
    );
  }

  switch (route.view) {
    case "library":
      return (
        <div className="route-screen">
          <LibraryPage />
        </div>
      );
    case "settings":
      return (
        <div className="route-screen">
          <SettingsPage />
        </div>
      );
    case "metadata":
      return <div className="route-screen"><MetadataManager /></div>;
    case "detail":
      return <GameDetailRoute key={route.gameId} id={route.gameId} />;
    default:
      return (
        <div className="route-screen">
          <LibraryPage />
        </div>
      );
  }
}

function GameDetailRoute({ id }: { id: string }) {
  const [game, setGame] = useState<LibraryGame | null>(null);
  const [failure, setFailure] = useState<{ message: string; missing: boolean } | null>(null);
  const revision = useRef(0);
  const { goToLibrary } = useRoute();
  const { libraryRevision } = useLibrary();
  const refresh = useCallback(async () => {
    const request = ++revision.current;
    try {
      const detail = await api.loadGame(id);
      if (request === revision.current) {
        setGame(detail);
        setFailure(null);
      }
    } catch (error) {
      if (request === revision.current) setFailure({
        message: String(error), missing: error instanceof ApiError && error.status === 404,
      });
    }
  }, [id]);

  useEffect(() => {
    void refresh();
    return () => { revision.current++; };
  }, [refresh, libraryRevision]);

  return <div className="route-screen">
    {failure?.missing ? <MissingGame /> : failure ? (
      <main className="detail-missing">
        <section className="glass-panel">
          <h1>Could not load this game</h1>
          <p role="alert">{failure.message}</p>
          <button className="startup-retry" onClick={() => void refresh()}>Try again</button>
          <button className="startup-retry" onClick={goToLibrary}>Back to library</button>
        </section>
      </main>
    ) : game ? <DetailPage game={game} refresh={refresh} />
      : <main className="detail-loading" aria-label="Loading game"><span /></main>}
  </div>;
}
