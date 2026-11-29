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
  active: Record<string, { title: string; message: string }>;
  setActivity: (id: string, activity: { title: string; message: string } | null) => void;
  addNotification: (notification: Omit<AppNotification, "id" | "createdAt" | "read">) => void;
  markAllRead: () => void;
  clearAll: () => void;
};

const NotificationsContext = createContext<NotificationsContextValue | null>(null);

export function NotificationsProvider({ children }: { children: ReactNode }) {
  const [notifications, setNotifications] = useState<AppNotification[]>(() =>
    notificationsPersistence.load());

  const [active, setActive] = useState<Record<string, { title: string; message: string }>>({});
  const setActivity = useCallback((id: string, activity: { title: string; message: string } | null) => {
    setActive(current => { const next = { ...current }; if (activity) next[id] = activity; else delete next[id]; return next; });
  }, []);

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
      active,
      setActivity,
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
