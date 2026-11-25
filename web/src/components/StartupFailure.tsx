type StartupFailureProps = {
  title: string;
  message: string;
  onRetry: () => void;
};

export default function StartupFailure({ title, message, onRetry }: StartupFailureProps) {
  return (
    <main className="detail-missing" aria-label={title}>
      <section className="glass-panel">
        <p>Startup</p>
        <h1>{title}</h1>
        <p>{message}</p>
        <button type="button" className="startup-retry" onClick={onRetry}>
          Try again
        </button>
      </section>
    </main>
  );
}
