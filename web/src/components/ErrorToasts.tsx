import { useErrors } from "../context/ErrorContext";

export default function ErrorToasts() {
  const { userErrors, dismissError } = useErrors();

  if (!userErrors.length) return null;

  return (
    <div className="error-toast-stack" aria-live="polite">
      {userErrors.map((entry) => (
        <button
          key={entry.id}
          type="button"
          className="native-error"
          onClick={() => dismissError(entry.id)}
        >
          {entry.message}
        </button>
      ))}
    </div>
  );
}
