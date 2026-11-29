import {
  createContext,
  useCallback,
  useContext,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import { useNotifications } from "./NotificationsContext";
import { newId } from "../id";

export type ErrorScope = "user" | "background";

export type AppError = {
  id: string;
  message: string;
  scope: ErrorScope;
};

type ReportErrorOptions = {
  scope?: ErrorScope;
};

type ErrorContextValue = {
  userErrors: AppError[];
  reportError: (message: string, options?: ReportErrorOptions) => void;
  dismissError: (id: string) => void;
  clearErrors: () => void;
};

const ErrorContext = createContext<ErrorContextValue | null>(null);
const MAX_USER_ERRORS = 5;

export function ErrorProvider({ children }: { children: ReactNode }) {
  const { addNotification } = useNotifications();
  const [errors, setErrors] = useState<AppError[]>([]);

  const reportError = useCallback((message: string, options?: ReportErrorOptions) => {
    const scope = options?.scope ?? "user";
    const trimmed = message.trim();
    if (!trimmed) return;
    addNotification({ kind: "system", title: "Issue", message: trimmed });

    setErrors((current) => {
      const entry: AppError = { id: newId(), message: trimmed, scope };
      const next = scope === "user"
        ? [entry, ...current.filter((item) => item.scope === "user")].slice(0, MAX_USER_ERRORS)
        : current;
      return scope === "user"
        ? [...next, ...current.filter((item) => item.scope === "background")]
        : [...current, entry].slice(-20);
    });
  }, [addNotification]);

  const dismissError = useCallback((id: string) => {
    setErrors((current) => current.filter((entry) => entry.id !== id));
  }, []);

  const clearErrors = useCallback(() => {
    setErrors([]);
  }, []);

  const userErrors = useMemo(
    () => errors.filter((entry) => entry.scope === "user"),
    [errors],
  );

  return (
    <ErrorContext.Provider value={{ userErrors, reportError, dismissError, clearErrors }}>
      {children}
    </ErrorContext.Provider>
  );
}

export function useErrors() {
  const value = useContext(ErrorContext);
  if (!value) {
    throw new Error("useErrors must be used within ErrorProvider");
  }
  return value;
}
