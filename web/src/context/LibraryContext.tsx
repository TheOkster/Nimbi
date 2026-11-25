import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import { api } from "../api/client";
import type { LibraryCatalog, LibraryGame } from "../types";

type LibraryContextValue = {
  games: LibraryGame[];
  catalog: LibraryCatalog;
  ready: boolean;
  loadError: string | null;
  reload: () => Promise<void>;
};

const LibraryContext = createContext<LibraryContextValue | null>(null);

export function LibraryProvider({ children }: { children: ReactNode }) {
  const [games, setGames] = useState<LibraryGame[]>([]);
  const [catalog, setCatalog] = useState<LibraryCatalog>({ platforms: [], sources: [], storefronts: [], statuses: [] });
  const [ready, setReady] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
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

  return <LibraryContext.Provider value={{ games, catalog, ready, loadError, reload }}>
    {children}
  </LibraryContext.Provider>;
}

export function useLibrary() {
  const value = useContext(LibraryContext);
  if (!value) throw new Error("useLibrary must be used within LibraryProvider");
  return value;
}
