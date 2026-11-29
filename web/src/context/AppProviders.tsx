import type { ReactNode } from "react";
import { ConnectionsProvider } from "./ConnectionsContext";
import { ErrorProvider } from "./ErrorContext";
import { LibraryProvider } from "./LibraryContext";
import { NotificationsProvider } from "./NotificationsContext";

export function AppProviders({ children }: { children: ReactNode }) {
  return (
    <NotificationsProvider>
      <ErrorProvider>
        <LibraryProvider>
          <ConnectionsProvider>
            {children}
          </ConnectionsProvider>
        </LibraryProvider>
      </ErrorProvider>
    </NotificationsProvider>
  );
}
