import { useState } from "react";
import Icon from "../Icon";
import { useNotifications } from "../context/NotificationsContext";

export default function LibraryActivityCenter() {
  const { notifications, markAllRead, clearAll } = useNotifications();
  const [open, setOpen] = useState(false);
  const unread = notifications.filter((item) => !item.read).length;

  return (
    <aside className={`notification-center ${open ? "open" : ""}`} aria-label="Activity">
      <button className="notification-toggle" aria-label={unread ? `Activity, ${unread} unread` : "Activity"}
        aria-expanded={open} onClick={() => {
          if (!open) markAllRead();
          setOpen(!open);
        }}>
        <Icon name="bell" />
        {unread > 0 && <b>{unread > 9 ? "9+" : unread}</b>}
      </button>
      {open && (
        <section className="notification-panel">
          <header>
            <h2>Activity</h2>
            {notifications.length > 0 && <button onClick={clearAll}>Clear notices</button>}
          </header>
          <div className="notification-list">
            {notifications.map((item) => (
              <article className={`notification-row notice-${item.kind}`} key={item.id}>
                <span className="notification-symbol">{item.kind === "account" ? "!" : "•"}</span>
                <div>
                  <div className="notification-heading">
                    <strong>{item.title}</strong>
                    <time dateTime={new Date(item.createdAt).toISOString()}>{new Date(item.createdAt).toLocaleString()}</time>
                  </div>
                  <p>{item.message}</p>
                </div>
              </article>
            ))}
            {notifications.length === 0 && <div className="notification-empty"><strong>No activity yet</strong></div>}
          </div>
        </section>
      )}
    </aside>
  );
}
