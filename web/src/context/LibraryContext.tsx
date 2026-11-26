import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import { api } from "../api/client";
import type { LibraryCatalog, LibraryGame } from "../types";

type LibraryContextValue = {
  games: LibraryGame[];
  catalog: LibraryCatalog;
  ready: boolean;
  loadError: string | null;
  gogActivityRevision: number;
  gogActivitySyncing: boolean;
  reload: () => Promise<void>;
};

const LibraryContext = createContext<LibraryContextValue | null>(null);

export function LibraryProvider({ children }: { children: ReactNode }) {
  const [games, setGames] = useState<LibraryGame[]>([]);
  const [catalog, setCatalog] = useState<LibraryCatalog>({ platforms: [], sources: [], storefronts: [], statuses: [] });
  const [ready, setReady] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [gogActivityRevision, setGogActivityRevision] = useState(0);
  const [gogActivitySyncing, setGogActivitySyncing] = useState(false);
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
        const { revision: activityRevision, syncing } = await api.loadGogActivityRevision(controller.signal);
        if (controller.signal.aborted) return;
        setGogActivitySyncing(syncing);
        if (activityRevision !== lastRevision) {
          lastRevision = activityRevision;
          setGogActivityRevision(activityRevision);
          void reload();
        }
      } catch { /* A temporary sync status failure should not replace the library. */ }
      finally {
        if (!controller.signal.aborted) timer = setTimeout(() => void poll(), 5000);
      }
    }
    void poll();
    return () => { controller.abort(); clearTimeout(timer); };
  }, [reload]);

  return <LibraryContext.Provider value={{ games, catalog, ready, loadError, reload, gogActivityRevision, gogActivitySyncing }}>
    {children}
  </LibraryContext.Provider>;
}

export function useLibrary() {
  const value = useContext(LibraryContext);
  if (!value) throw new Error("useLibrary must be used within LibraryProvider");
  return value;
}
