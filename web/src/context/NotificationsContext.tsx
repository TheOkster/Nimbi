import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useState,
  type ReactNode,
} from "react";
import { newId } from "../id";
import { createLocalStoragePersistence } from "../lib/clientPersistence";
import type { AppNotification } from "../types";

const notificationsPersistence = createLocalStoragePersistence<AppNotification[]>(
  "glassbox.notifications.v1",
  () => [],
  (value) => JSON.stringify(value.slice(0, 50)),
  (raw) => {
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? parsed.slice(0, 50) as AppNotification[] : null;
  },
);

type NotificationsContextValue = {
  notifications: AppNotification[];
  addNotification: (notification: Omit<AppNotification, "id" | "createdAt" | "read">) => void;
  markAllRead: () => void;
  clearAll: () => void;
};

const NotificationsContext = createContext<NotificationsContextValue | null>(null);

export function NotificationsProvider({ children }: { children: ReactNode }) {
  const [notifications, setNotifications] = useState<AppNotification[]>(() =>
    notificationsPersistence.load());

  useEffect(() => {
    notificationsPersistence.save(notifications);
    return () => notificationsPersistence.flush();
  }, [notifications]);

  const addNotification = useCallback((
    notification: Omit<AppNotification, "id" | "createdAt" | "read">,
  ) => {
    setNotifications((current) => [{
      ...notification,
      id: newId(),
      createdAt: Date.now(),
      read: false,
    }, ...current].slice(0, 50));
  }, []);

  const markAllRead = useCallback(() => {
    setNotifications((current) => current.map((item) => ({ ...item, read: true })));
  }, []);

  const clearAll = useCallback(() => {
    setNotifications([]);
  }, []);

  return (
    <NotificationsContext.Provider value={{
      notifications,
      addNotification,
      markAllRead,
      clearAll,
    }}>
      {children}
    </NotificationsContext.Provider>
  );
}

export function useNotifications() {
  const value = useContext(NotificationsContext);
  if (!value) {
    throw new Error("useNotifications must be used within NotificationsProvider");
  }
  return value;
}
