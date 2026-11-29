import {
  createContext,
  useCallback,
  useContext,
  useState,
  type Dispatch,
  type ReactNode,
  type SetStateAction,
} from "react";

export type LibraryViewState = {
  query: string;
  platforms: string[];
  sources: string[];
  formats: string[];
  statuses: string[];
  sort: "Recently added" | "Name A–Z" | "Most played";
  view: "grid" | "list";
};

export type Route =
  | { view: "library" }
  | { view: "settings" }
  | { view: "metadata" }
  | { view: "detail"; gameId: string };

type RouteContextValue = {
  route: Route;
  openSettings: () => void;
  openMetadata: () => void;
  openGame: (gameId: string) => void;
  goToLibrary: () => void;
  libraryView: LibraryViewState;
  setLibraryView: Dispatch<SetStateAction<LibraryViewState>>;
};

const RouteContext = createContext<RouteContextValue | null>(null);

export function RouteProvider({ children }: { children: ReactNode }) {
  const [route, setRoute] = useState<Route>(() => ({
    view: new URLSearchParams(window.location.search).has("steam") ? "settings" : "library",
  }));
  const [libraryView, setLibraryView] = useState<LibraryViewState>({
    query: "", platforms: [], sources: [], formats: [], statuses: [], sort: "Recently added", view: "grid",
  });

  const openSettings = useCallback(() => setRoute({ view: "settings" }), []);
  const openMetadata = useCallback(() => setRoute({ view: "metadata" }), []);
  const openGame = useCallback((gameId: string) => setRoute({ view: "detail", gameId }), []);
  const goToLibrary = useCallback(() => setRoute({ view: "library" }), []);

  return (
    <RouteContext.Provider value={{ route, openSettings, openMetadata, openGame, goToLibrary, libraryView, setLibraryView }}>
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
