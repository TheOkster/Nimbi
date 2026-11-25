import type { ReactNode } from "react";
import { ConnectionsProvider } from "./ConnectionsContext";
import { ErrorProvider } from "./ErrorContext";
import { LibraryProvider } from "./LibraryContext";
import { NotificationsProvider } from "./NotificationsContext";

export function AppProviders({ children }: { children: ReactNode }) {
  return (
    <ErrorProvider>
      <NotificationsProvider>
        <LibraryProvider>
          <ConnectionsProvider>
            {children}
          </ConnectionsProvider>
        </LibraryProvider>
      </NotificationsProvider>
    </ErrorProvider>
  );
}
