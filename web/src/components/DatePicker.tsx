import { useEffect, useId, useLayoutEffect, useRef, useState, type CSSProperties, type KeyboardEvent } from "react";
import { createPortal } from "react-dom";
import Icon from "../Icon";

function dateAt(year: number, month: number, day: number) {
  const date = new Date(0);
  date.setHours(12, 0, 0, 0);
  date.setFullYear(year, month, day);
  return date;
}
function parseDate(value: string) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) return null;
  const year = Number(match[1]), month = Number(match[2]) - 1, day = Number(match[3]);
  const date = dateAt(year, month, day);
  return year > 0 && date.getFullYear() === year && date.getMonth() === month && date.getDate() === day ? date : null;
}
function isoDate(date: Date) {
  return `${String(date.getFullYear()).padStart(4, "0")}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
}
const longDate = new Intl.DateTimeFormat(undefined, { year: "numeric", month: "long", day: "numeric" });
const monthName = new Intl.DateTimeFormat(undefined, { month: "long" });

export default function DatePicker({ value, onChange, label }: { value: string; onChange: (value: string) => void; label: string }) {
  const id = useId();
  const trigger = useRef<HTMLButtonElement>(null);
  const popup = useRef<HTMLDivElement>(null);
  const [open, setOpen] = useState(false);
  const initial = parseDate(value) ?? new Date();
  const [view, setView] = useState(() => ({ year: initial.getFullYear(), month: initial.getMonth() }));
  const [yearText, setYearText] = useState(String(initial.getFullYear()));
  const [focusDate, setFocusDate] = useState(isoDate(initial));
  const [focusRequested, setFocusRequested] = useState(false);
  const [placement, setPlacement] = useState<CSSProperties>({});
  const selected = parseDate(value);
  const firstDay = dateAt(view.year, view.month, 1).getDay();
  const daysInMonth = dateAt(view.year, view.month + 1, 0).getDate();
  const today = isoDate(new Date());

  function position() {
    const rect = trigger.current?.getBoundingClientRect();
    if (!rect) return;
    const width = Math.min(300, window.innerWidth - 16);
    const above = window.innerHeight - rect.bottom < 340 && rect.top > window.innerHeight - rect.bottom;
    setPlacement({ width, left: Math.max(8, Math.min(rect.left, window.innerWidth - width - 8)),
      maxHeight: Math.max(0, above ? rect.top - 8 : window.innerHeight - rect.bottom - 8),
      ...(above ? { bottom: window.innerHeight - rect.top + 5 } : { top: rect.bottom + 5 }) });
  }
  useLayoutEffect(() => {
    if (!open) return;
    position();
    window.addEventListener("resize", position);
    window.addEventListener("scroll", position, true);
    return () => { window.removeEventListener("resize", position); window.removeEventListener("scroll", position, true); };
  }, [open]);
  useEffect(() => {
    if (!open) return;
    function outside(event: Event) {
      const target = event.target as Node;
      if (!trigger.current?.contains(target) && !popup.current?.contains(target)) setOpen(false);
    }
    document.addEventListener("pointerdown", outside);
    document.addEventListener("focusin", outside);
    return () => { document.removeEventListener("pointerdown", outside); document.removeEventListener("focusin", outside); };
  }, [open]);
  useEffect(() => {
    if (!open || !focusRequested) return;
    popup.current?.querySelector<HTMLButtonElement>(`[data-date="${focusDate}"]`)?.focus();
    setFocusRequested(false);
  }, [open, focusDate, view, focusRequested]);

  function show() {
    const date = parseDate(value) ?? new Date();
    setView({ year: date.getFullYear(), month: date.getMonth() });
    setYearText(String(date.getFullYear()));
    setFocusDate(isoDate(date));
    setOpen(true);
    setFocusRequested(true);
  }
  function close(returnFocus = true) {
    setOpen(false);
    if (returnFocus) trigger.current?.focus();
  }
  function navigateMonth(delta: number) {
    const date = dateAt(view.year, view.month + delta, 1);
    if (date.getFullYear() < 1 || date.getFullYear() > 9999) return;
    setView({ year: date.getFullYear(), month: date.getMonth() });
    setYearText(String(date.getFullYear()));
    setFocusDate(isoDate(date));
  }
  function commitYear() {
    const next = Number(yearText);
    if (!Number.isInteger(next) || next < 1 || next > 9999) { setYearText(String(view.year)); return; }
    setView({ ...view, year: next });
    setYearText(String(next));
    setFocusDate(isoDate(dateAt(next, view.month, 1)));
  }
  function dayKey(event: KeyboardEvent<HTMLButtonElement>, date: Date) {
    const offsets: Record<string, number> = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 };
    if (!(event.key in offsets)) return;
    event.preventDefault();
    const next = dateAt(date.getFullYear(), date.getMonth(), date.getDate() + offsets[event.key]);
    if (next.getFullYear() < 1 || next.getFullYear() > 9999) return;
    setView({ year: next.getFullYear(), month: next.getMonth() });
    setYearText(String(next.getFullYear()));
    setFocusDate(isoDate(next));
    setFocusRequested(true);
  }
  function escape(event: KeyboardEvent) {
    if (event.key === "Escape") { event.preventDefault(); event.stopPropagation(); close(); }
  }

  return <>
    <button ref={trigger} type="button" className="custom-select-trigger date-picker-trigger" aria-label={`${label}: ${selected ? longDate.format(selected) : "not set"}`}
      aria-haspopup="dialog" aria-expanded={open} aria-controls={open ? id : undefined} onKeyDown={escape} onClick={() => open ? close() : show()}>
      <span className={selected ? "custom-select-value" : "date-placeholder"}>{selected ? longDate.format(selected) : "Select date"}</span><Icon name="calendar" />
    </button>
    {open && createPortal(<div ref={popup} id={id} role="dialog" aria-label={`Choose ${label.toLowerCase()}`} className="date-picker-menu" style={placement} onKeyDown={escape}>
      <div className="date-picker-header">
        <button type="button" className="date-picker-nav" aria-label="Previous month" onClick={() => navigateMonth(-1)}><Icon name="back" /></button>
        <div className="date-picker-heading">
          <span className="date-picker-month">{monthName.format(dateAt(view.year, view.month, 1))}</span>
          <input aria-label="Year" type="number" min="1" max="9999" value={yearText} onChange={event => { const text = event.target.value; setYearText(text); const year = Number(text); if (text.length === 4 && year >= 1 && year <= 9999) { setView(current => ({ ...current, year })); setFocusDate(isoDate(dateAt(year, view.month, 1))); } }} onBlur={commitYear} onKeyDown={event => { if (event.key === "Enter") { event.preventDefault(); commitYear(); } }} />
        </div>
        <button type="button" className="date-picker-nav next" aria-label="Next month" onClick={() => navigateMonth(1)}><Icon name="back" /></button>
      </div>
      <div className="date-picker-weekdays" aria-hidden="true">{["S", "M", "T", "W", "T", "F", "S"].map((day, i) => <span key={i}>{day}</span>)}</div>
      <div className="date-picker-grid" role="group" aria-label={`${monthName.format(dateAt(view.year, view.month, 1))} ${view.year}`}>
        {Array.from({ length: firstDay }, (_, i) => <span key={`blank-${i}`} />)}
        {Array.from({ length: daysInMonth }, (_, i) => {
          const date = dateAt(view.year, view.month, i + 1), iso = isoDate(date);
          return <button type="button" key={iso} data-date={iso} tabIndex={iso === focusDate ? 0 : -1} aria-label={longDate.format(date)} aria-pressed={value === iso}
            className={`${value === iso ? "selected" : ""}${today === iso ? " today" : ""}`}
            onFocus={() => setFocusDate(iso)} onKeyDown={event => dayKey(event, date)} onClick={() => { onChange(iso); close(); }}>{i + 1}</button>;
        })}
      </div>
      <div className="date-picker-footer"><button type="button" onClick={() => { onChange(""); close(); }} disabled={!value}>Clear date</button><button type="button" onClick={() => { onChange(today); close(); }}>Today</button></div>
    </div>, trigger.current?.closest("dialog[open]") ?? document.body)}
  </>;
}
