import {
  createContext,
  useCallback,
  useContext,
  useState,
  type ReactNode,
} from "react";

export type Route =
  | { view: "library" }
  | { view: "settings" }
  | { view: "detail"; gameId: string };

type RouteContextValue = {
  route: Route;
  openSettings: () => void;
  openGame: (gameId: string) => void;
  goToLibrary: () => void;
};

const RouteContext = createContext<RouteContextValue | null>(null);

export function RouteProvider({ children }: { children: ReactNode }) {
  const [route, setRoute] = useState<Route>(() => ({
    view: new URLSearchParams(window.location.search).has("steam") ? "settings" : "library",
  }));

  const openSettings = useCallback(() => setRoute({ view: "settings" }), []);
  const openGame = useCallback((gameId: string) => setRoute({ view: "detail", gameId }), []);
  const goToLibrary = useCallback(() => setRoute({ view: "library" }), []);

  return (
    <RouteContext.Provider value={{ route, openSettings, openGame, goToLibrary }}>
      {children}
    </RouteContext.Provider>
  );
}

export function useRoute() {
  const value = useContext(RouteContext);
  if (!value) {
    throw new Error("useRoute must be used within RouteProvider");
  }
  return value;
}
