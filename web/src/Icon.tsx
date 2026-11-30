export type IconName =
  | "chevron-down"
  | "list"
  | "filter"
  | "check-square"
  | "book"
  | "search"
  | "grid"
  | "steam"
  | "sort"
  | "back"
  | "clock"
  | "trophy"
  | "plus"
  | "edit"
  | "settings"
  | "external"
  | "link"
  | "bell"
  | "calendar";

export default function Icon({ name }: { name: IconName }) {
  const paths = {
    "chevron-down": <path d="m7 10 5 5 5-5" />,
    list: <><path d="M8 6h12M8 12h12M8 18h12" /><path d="M4 6h.01M4 12h.01M4 18h.01" /></>,
    filter: <><path d="M4 7h16M4 12h16M4 17h16" /><path d="M8 5v4m8 1v4m-6 1v4" /></>,
    "check-square": <><rect x="4" y="4" width="16" height="16" rx="3" /><path d="m8 12 3 3 5-6" /></>,
    book: <><path d="M12 6.5C9.4 4.5 6.1 4.3 3 5.4v13.4c3.1-1.1 6.4-.9 9 1.1 2.6-2 5.9-2.2 9-1.1V5.4c-3.1-1.1-6.4-.9-9 1.1Z" /><path d="M12 6.5v13.4" /></>,
    search: <><circle cx="11" cy="11" r="6" /><path d="m16 16 4 4" /></>,
    grid: <><rect x="4" y="4" width="6" height="6" rx="1" /><rect x="14" y="4" width="6" height="6" rx="1" /><rect x="4" y="14" width="6" height="6" rx="1" /><rect x="14" y="14" width="6" height="6" rx="1" /></>,
    steam: <><circle cx="12" cy="12" r="9" /><circle cx="15.5" cy="8.5" r="2.4" /><circle cx="8.3" cy="15.6" r="2" /><path d="m10 14.5 3.9-4M3.4 13.3l3.2 1.4" /></>,
    sort: <><path d="M8 7h10M8 12h7M8 17h4" /><path d="m4 6 2 2 2-2" /></>,
    back: <path d="m15 18-6-6 6-6" />,
    clock: <><circle cx="12" cy="12" r="8" /><path d="M12 8v4l3 2" /></>,
    trophy: <><path d="M8 4h8v4a4 4 0 0 1-8 0V4Z" /><path d="M8 6H5v1a4 4 0 0 0 4 4M16 6h3v1a4 4 0 0 1-4 4M12 12v4M9 20h6M10 16h4" /></>,
    plus: <><path d="M12 5v14M5 12h14" /></>,
    edit: <><path d="m14 5 5 5M4 20l4.5-1 10-10a2 2 0 0 0-5-5l-10 10L3 19Z" /></>,
    settings: <><circle cx="12" cy="12" r="3" /><path d="M19.4 15a1.7 1.7 0 0 0 .34 1.88l.06.06-2.83 2.83-.06-.06A1.7 1.7 0 0 0 15 19.4a1.7 1.7 0 0 0-1 .6 1.7 1.7 0 0 0-.4 1v.09h-4V21a1.7 1.7 0 0 0-1.1-1.6 1.7 1.7 0 0 0-1.88.34l-.06.06-2.83-2.83.06-.06A1.7 1.7 0 0 0 4.6 15a1.7 1.7 0 0 0-.6-1 1.7 1.7 0 0 0-1-.4h-.09v-4H3a1.7 1.7 0 0 0 1.6-1.1 1.7 1.7 0 0 0-.34-1.88l-.06-.06 2.83-2.83.06.06A1.7 1.7 0 0 0 9 4.6a1.7 1.7 0 0 0 1-.6 1.7 1.7 0 0 0 .4-1v-.09h4V3a1.7 1.7 0 0 0 1.1 1.6 1.7 1.7 0 0 0 1.88-.34l.06-.06 2.83 2.83-.06.06A1.7 1.7 0 0 0 19.4 9c.13.37.34.72.6 1 .28.27.63.41 1 .4h.09v4H21a1.7 1.7 0 0 0-1.6.6Z" /></>,
    external: <><path d="M14 5h5v5M19 5l-8 8" /><path d="M17 13v5a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V8a1 1 0 0 1 1-1h5" /></>,
    link: <><path d="m10 13.5 4-3" /><path d="M7.5 15.5 6 17a3.5 3.5 0 0 1-5-5l3-3a3.5 3.5 0 0 1 5 0M16.5 8.5 18 7a3.5 3.5 0 0 1 5 5l-3 3a3.5 3.5 0 0 1-5 0" /></>,
    bell: <><path d="M18 9a6 6 0 0 0-12 0c0 7-3 7-3 8h18c0-1-3-1-3-8" /><path d="M10 21h4" /></>,
    calendar: <><rect x="3" y="5" width="18" height="16" rx="2" /><path d="M7 3v4M17 3v4M3 10h18" /></>,
  };

  return <svg viewBox="0 0 24 24" aria-hidden="true">{paths[name]}</svg>;
}
