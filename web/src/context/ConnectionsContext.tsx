import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from "react";
import { api, type AccountStore, type StoreStatus, type ProviderCapability, type SteamStatus } from "../api/client";
import { getStoreAccount } from "../lib/storeAccounts";
import { useLibrary } from "./LibraryContext";

type Connections = {
  providers: ProviderCapability[];
  steam: SteamStatus | null;
  stores: Partial<Record<AccountStore, StoreStatus | null>>;
  ready: boolean;
  loadError: string | null;
  reload: () => Promise<void>;
};

const ConnectionsContext = createContext<Connections | null>(null);

export function ConnectionsProvider({ children }: { children: ReactNode }) {
  const { libraryRevision } = useLibrary();
  const [providers, setProviders] = useState<ProviderCapability[]>([]);
  const [steam, setSteam] = useState<SteamStatus | null>(null);
  const [stores, setStores] = useState<Connections["stores"]>({});
  const [ready, setReady] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);

  const reload = useCallback(async () => {
    try {
      const [providers, steam] = await Promise.all([
        api.loadProviders(), api.loadSteam(),
      ]);
      const stores = await Promise.all(providers.flatMap(provider => {
        const store = getStoreAccount(provider);
        return store ? [api.loadStore(store).catch(() => null).then(status => [store, status] as const)] : [];
      }));
      setProviders(providers);
      setSteam(steam);
      setStores(Object.fromEntries(stores));
      setLoadError(null);
    } catch (error) {
      setLoadError(String(error));
    } finally {
      setReady(true);
    }
  }, []);

  useEffect(() => { void reload(); }, [reload]);
  useEffect(() => {
    if (libraryRevision > 0) void reload();
  }, [libraryRevision, reload]);
  return <ConnectionsContext.Provider value={{ providers, steam, stores, ready, loadError, reload }}>
    {children}
  </ConnectionsContext.Provider>;
}

export function useConnections() {
  const value = useContext(ConnectionsContext);
  if (!value) throw new Error("useConnections must be used within ConnectionsProvider");
  return value;
}
