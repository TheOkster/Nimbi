import { useSyncExternalStore } from "react";
import { useNotifications } from "./context/NotificationsContext";
import { useLibrary } from "./context/LibraryContext";
import { controlNintendoImport, desktopSignIn, forgetNintendoSignIn, hasDesktopSignIn, type NintendoImportResult } from "./lib/desktopSignIn";

type ImportState = { action?: "import" | "forget"; error?: string; result?: NintendoImportResult; message?: string };
let state: ImportState = {};
const listeners = new Set<() => void>();

function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

function publish(next: ImportState) {
  state = next;
  listeners.forEach(listener => listener());
}

async function importLibrary(reload: () => Promise<void>) {
  if (state.action) return;
  publish({ action: "import" });
  try {
    const response = await desktopSignIn("nintendo");
    if (response.cancelled) {
      publish({});
      return;
    }
    if (!response.import) throw new Error(response.error ?? "The Nintendo import could not finish.");
    await reload();
    publish({ result: response.import });
  } catch (error) {
    publish({ error: error instanceof Error ? error.message : "The Nintendo import could not finish." });
  }
}

async function forgetSignIn() {
  if (state.action) return;
  publish({ action: "forget" });
  try {
    const response = await forgetNintendoSignIn();
    if (response.error) throw new Error(response.error);
    publish({ message: "Saved Nintendo sign-in cleared." });
  } catch (error) {
    publish({ error: error instanceof Error ? error.message : "Nimbi could not clear the Nintendo sign-in." });
  }
}

export default function NintendoSettings({ available }: { available: boolean }) {
  const { reload } = useLibrary();
  const { addNotification, setActivity } = useNotifications();
  const { action, error, result, message } = useSyncExternalStore(subscribe, () => state);
  function startImport() {
    setActivity("nintendo-import", { title: "Nintendo library import", message: "In progress" });
    void importLibrary(reload).finally(() => {
      setActivity("nintendo-import", null);
      if (state.error) addNotification({ kind: "system", title: "Nintendo import failed", message: "Check Nintendo settings and integration logs for details." });
    });
  }

  if (!available || !hasDesktopSignIn()) return <p>Nintendo library import is available in the macOS app.</p>;

  return (
    <>
      <p>Import owned digital Switch and Switch 2 games from your Nintendo Account. Playtime is unavailable.</p>
      <p>Nimbi tries to sync at launch using your saved Nintendo sign-in. If Nintendo asks you to sign in again, use Import Nintendo library.</p>
      {action === "import" ? (
        <>
          <p role="status">Waiting for Nintendo. You can keep using Nimbi while the import runs.</p>
          <footer>
            <button className="glass-button" onClick={() => controlNintendoImport("show")}>Show Nintendo window</button>
            <button className="glass-button" onClick={() => controlNintendoImport("reload")}>Reload Nintendo page</button>
            <button className="glass-button" onClick={() => controlNintendoImport("cancel")}>Cancel import</button>
          </footer>
        </>
      ) : (
        <footer>
          <button className="glass-button" disabled={action === "forget"} onClick={startImport}>Import Nintendo library</button>
          <button className="glass-button" disabled={action === "forget"} onClick={() => void forgetSignIn()}>Forget Nintendo sign-in</button>
        </footer>
      )}
      {action === "forget" && <p role="status">Clearing Nintendo sign-in…</p>}
      {message && <p role="status">{message}</p>}
      {error && <p role="alert">{error}</p>}
      {result && (
        <>
          <p role="status">
            {result.added} games added{result.inferredBaseAdded > 0 && ` (${result.inferredBaseAdded} inferred base games)`} · {result.updated} existing games synced
            {result.linkedContent > 0 && ` · DLC or upgrades linked to ${result.linkedContent} copies`}
            {result.borrowed > 0 && ` · ${result.borrowed} borrowed cards skipped`}
          </p>
          {result.issues.length > 0 && (
            <details>
              <summary>{result.issues.length} cards need review</summary>
              <ul>
                {result.issues.map(({ title, reason }, index) => <li key={index}>{title} — {reason}</li>)}
              </ul>
            </details>
          )}
        </>
      )}
    </>
  );
}
