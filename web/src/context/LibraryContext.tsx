import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import { useNotifications } from "./NotificationsContext";
import { api } from "../api/client";
import type { LibraryCatalog, LibraryGame } from "../types";

type LibraryContextValue = {
  games: LibraryGame[];
  catalog: LibraryCatalog;
  ready: boolean;
  loadError: string | null;
  libraryRevision: number;
  gogActivitySyncing: boolean;
  providerSyncs: Record<string, { state: string; changedAt: string; message: string | null }>;
  reload: () => Promise<void>;
};

const LibraryContext = createContext<LibraryContextValue | null>(null);

export function LibraryProvider({ children }: { children: ReactNode }) {
  const { addNotification } = useNotifications();
  const seenSyncs = useRef<Record<string, string>>({});
  const [games, setGames] = useState<LibraryGame[]>([]);
  const [catalog, setCatalog] = useState<LibraryCatalog>({ platforms: [], sources: [], storefronts: [], statuses: [], formats: [], tags: [], categories: [] });
  const [ready, setReady] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [libraryRevision, setLibraryRevision] = useState(0);
  const [gogActivitySyncing, setGogActivitySyncing] = useState(false);
  const [providerSyncs, setProviderSyncs] = useState<LibraryContextValue["providerSyncs"]>({});
  const revision = useRef(0);

  const reload = useCallback(async () => {
    const request = ++revision.current;
    try {
      const { games, catalog } = await api.loadLibrary();
      if (request !== revision.current) return;
      setGames(games);
      setCatalog(catalog);
      setLoadError(null);
    } catch (error) {
      if (request === revision.current) setLoadError(String(error));
    } finally {
      if (request === revision.current) setReady(true);
    }
  }, []);

  useEffect(() => {
    void reload();
    return () => { revision.current++; };
  }, [reload]);

  useEffect(() => {
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout>;
    let lastRevision = 0;
    async function poll() {
      try {
        const { revision: currentRevision, gogActivitySyncing, providerSyncs } = await api.loadLibraryRevision(controller.signal);
        if (controller.signal.aborted) return;
        setGogActivitySyncing(gogActivitySyncing);
        setProviderSyncs(providerSyncs);
        for (const [provider, sync] of Object.entries(providerSyncs)) {
          if (sync.state === "failed" && seenSyncs.current[provider] !== sync.changedAt)
            addNotification({ kind: "system", title: `${provider} sync failed`, message: sync.message ?? "Check the integration logs for details." });
          seenSyncs.current[provider] = sync.changedAt;
        }
        if (currentRevision !== lastRevision) {
          lastRevision = currentRevision;
          setLibraryRevision(currentRevision);
          void reload();
        }
      } catch { /* A temporary sync status failure should not replace the library. */ }
      finally {
        if (!controller.signal.aborted) timer = setTimeout(() => void poll(), 5000);
      }
    }
    void poll();
    return () => { controller.abort(); clearTimeout(timer); };
  }, [reload, addNotification]);

  return <LibraryContext.Provider value={{ games, catalog, ready, loadError, reload, libraryRevision, gogActivitySyncing, providerSyncs }}>
    {children}
  </LibraryContext.Provider>;
}

export function useLibrary() {
  const value = useContext(LibraryContext);
  if (!value) throw new Error("useLibrary must be used within LibraryProvider");
  return value;
}
