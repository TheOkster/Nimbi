import { AppProviders } from "./context/AppProviders";
import ErrorToasts from "./components/ErrorToasts";
import AppRoutes from "./routing/AppRoutes";
import { RouteProvider } from "./routing/RouteContext";

function AppShell() {
  const isPhotino = new URLSearchParams(window.location.search).get("desktop") === "photino";
  return (
    <div className={`tauri-shell${isPhotino ? " photino-shell" : ""}`}>
      {!isPhotino && <div className="tauri-titlebar" data-tauri-drag-region>
        <span data-tauri-drag-region>Nimbi</span>
      </div>}
      <RouteProvider>
        <AppRoutes />
      </RouteProvider>
      <ErrorToasts />
    </div>
  );
}

export default function App() {
  return (
    <AppProviders>
      <AppShell />
    </AppProviders>
  );
}
