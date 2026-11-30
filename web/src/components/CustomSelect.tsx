import { Children, isValidElement, useEffect, useId, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent, type ReactNode } from "react";
import { createPortal } from "react-dom";
import Icon from "../Icon";

type Option = { value: string; label: ReactNode; text: string; disabled: boolean };
type SelectChange = { target: { value: string } };

export default function CustomSelect({ value, onChange, children, disabled = false, required = false, "aria-label": ariaLabel }: {
  value: string;
  onChange: (event: SelectChange) => void;
  children: ReactNode;
  disabled?: boolean;
  required?: boolean;
  "aria-label"?: string;
}) {
  const id = useId();
  const trigger = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  const search = useRef({ text: "", time: 0 });
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const [placement, setPlacement] = useState<CSSProperties>({});
  const options = useMemo(() => Children.toArray(children).flatMap(child => {
    if (!isValidElement<{ value?: string | number; disabled?: boolean; children?: ReactNode }>(child) || child.type !== "option") return [];
    const label = child.props.children;
    const text = Children.toArray(label).filter(part => typeof part === "string" || typeof part === "number").join("");
    return [{ value: String(child.props.value ?? text), label, text, disabled: !!child.props.disabled } satisfies Option];
  }), [children]);
  const selected = options.find(option => option.value === value);

  function positionMenu() {
    if (!trigger.current) return;
    const rect = trigger.current.getBoundingClientRect();
    const bottomSpace = window.innerHeight - rect.bottom - 8;
    const topSpace = rect.top - 8;
    const above = bottomSpace < 180 && topSpace > bottomSpace;
    const available = Math.max(0, above ? topSpace : bottomSpace);
    const width = Math.min(Math.max(rect.width, 180), window.innerWidth - 16);
    setPlacement({ left: Math.max(8, Math.min(rect.left, window.innerWidth - width - 8)), width,
      maxHeight: Math.min(260, available), ...(above ? { bottom: window.innerHeight - rect.top + 5 } : { top: rect.bottom + 5 }) });
  }

  useLayoutEffect(() => {
    if (!open) return;
    positionMenu();
    window.addEventListener("resize", positionMenu);
    window.addEventListener("scroll", positionMenu, true);
    return () => { window.removeEventListener("resize", positionMenu); window.removeEventListener("scroll", positionMenu, true); };
  }, [open]);

  useEffect(() => {
    if (!open) return;
    function outside(event: PointerEvent) {
      const target = event.target as Node;
      if (!trigger.current?.contains(target) && !menu.current?.contains(target)) setOpen(false);
    }
    document.addEventListener("pointerdown", outside);
    return () => document.removeEventListener("pointerdown", outside);
  }, [open]);

  useEffect(() => { if (disabled) setOpen(false); }, [disabled]);
  useEffect(() => { if (open) menu.current?.querySelector<HTMLElement>(`[data-index="${active}"]`)?.scrollIntoView({ block: "nearest" }); }, [active, open]);

  function showMenu() {
    const index = options.findIndex(option => option.value === value && !option.disabled);
    setActive(index >= 0 ? index : Math.max(0, options.findIndex(option => !option.disabled)));
    setOpen(true);
  }
  function choose(index: number) {
    const option = options[index];
    if (!option || option.disabled) return;
    if (option.value !== value) onChange({ target: { value: option.value } });
    setOpen(false);
    trigger.current?.focus();
  }
  function move(start: number, direction: number) {
    for (let i = start; i >= 0 && i < options.length; i += direction) {
      if (!options[i].disabled) { setActive(i); return; }
    }
  }
  function onKeyDown(event: KeyboardEvent<HTMLButtonElement>) {
    if (event.key === "Escape" && open) { event.preventDefault(); event.stopPropagation(); setOpen(false); return; }
    if (event.key === "Tab") { setOpen(false); return; }
    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      if (!open) showMenu(); else move(active + (event.key === "ArrowDown" ? 1 : -1), event.key === "ArrowDown" ? 1 : -1);
      return;
    }
    if (open && (event.key === "Home" || event.key === "End")) { event.preventDefault(); move(event.key === "Home" ? 0 : options.length - 1, event.key === "Home" ? 1 : -1); return; }
    if (event.key === "Enter" || event.key === " ") { event.preventDefault(); if (open) choose(active); else showMenu(); return; }
    if (event.key.length === 1 && !event.ctrlKey && !event.metaKey && !event.altKey) {
      const now = Date.now();
      search.current.text = (now - search.current.time > 700 ? "" : search.current.text) + event.key.toLocaleLowerCase();
      search.current.time = now;
      const index = options.findIndex(option => !option.disabled && option.text.toLocaleLowerCase().startsWith(search.current.text));
      if (index >= 0) { event.preventDefault(); if (!open) setOpen(true); setActive(index); }
    }
  }

  const portalTarget = trigger.current?.closest("dialog[open]") ?? document.body;
  return <>
    <button ref={trigger} type="button" className="custom-select-trigger" role="combobox" aria-label={ariaLabel}
      aria-required={required || undefined} aria-expanded={open} aria-controls={open ? `${id}-list` : undefined}
      aria-activedescendant={open && options[active] ? `${id}-option-${active}` : undefined}
      disabled={disabled} onKeyDown={onKeyDown} onClick={() => open ? setOpen(false) : showMenu()}>
      <span className="custom-select-value">{selected?.label ?? value}</span><Icon name="chevron-down" />
    </button>
    {open && createPortal(<div ref={menu} id={`${id}-list`} role="listbox" className="custom-select-menu" style={placement}>
      {options.map((option, index) => <div key={`${option.value}-${index}`} id={`${id}-option-${index}`} data-index={index}
        role="option" aria-selected={option.value === value} aria-disabled={option.disabled || undefined}
        className={`custom-select-option${index === active ? " active" : ""}${option.value === value ? " selected" : ""}`}
        onPointerMove={() => { if (!option.disabled) setActive(index); }} onMouseDown={event => event.preventDefault()}
        onClick={() => choose(index)}><span>{option.label}</span>{option.value === value && <span aria-hidden="true" className="custom-select-check">✓</span>}</div>)}
    </div>, portalTarget)}
  </>;
}
