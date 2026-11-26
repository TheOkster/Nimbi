import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from "react";
import { api, type AccountStore, type StoreStatus, type ProviderCapability, type SteamStatus } from "../api/client";

type Connections = {
  providers: ProviderCapability[];
  steam: SteamStatus | null;
  stores: Record<AccountStore, StoreStatus | null>;
  ready: boolean;
  loadError: string | null;
  reload: () => Promise<void>;
};

const ConnectionsContext = createContext<Connections | null>(null);

export function ConnectionsProvider({ children }: { children: ReactNode }) {
  const [providers, setProviders] = useState<ProviderCapability[]>([]);
  const [steam, setSteam] = useState<SteamStatus | null>(null);
  const [stores, setStores] = useState<Connections["stores"]>({ epic: null, gog: null, playstation: null });
  const [ready, setReady] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);

  const reload = useCallback(async () => {
    try {
      const [providers, steam, epic, gog, playstation] = await Promise.all([
        api.loadProviders(), api.loadSteam(), api.loadStore("epic").catch(() => null), api.loadStore("gog").catch(() => null),
        api.loadStore("playstation").catch(() => null),
      ]);
      setProviders(providers);
      setSteam(steam);
      setStores({ epic, gog, playstation });
      setLoadError(null);
    } catch (error) {
      setLoadError(String(error));
    } finally {
      setReady(true);
    }
  }, []);

  useEffect(() => { void reload(); }, [reload]);
  return <ConnectionsContext.Provider value={{ providers, steam, stores, ready, loadError, reload }}>
    {children}
  </ConnectionsContext.Provider>;
}

export function useConnections() {
  const value = useContext(ConnectionsContext);
  if (!value) throw new Error("useConnections must be used within ConnectionsProvider");
  return value;
}
