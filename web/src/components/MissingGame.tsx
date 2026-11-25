import { useRoute } from "../routing/RouteContext";

export default function MissingGame() {
  const { goToLibrary } = useRoute();

  return (
    <main className="detail-missing" aria-label="Game not found">
      <section className="glass-panel">
        <p>Game record</p>
        <h1>Game not found</h1>
        <p>This entry is no longer in your library. It may have been removed or renamed during a sync.</p>
        <button type="button" className="startup-retry" onClick={goToLibrary}>
          Back to library
        </button>
      </section>
    </main>
  );
}
