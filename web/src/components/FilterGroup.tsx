import type { FilterOption } from "../types/game";

interface FilterGroupProps {
  label: string;
  options: FilterOption[];
  selected: string[];
  onToggle: (id: string) => void;
}

export function FilterGroup({ label, options, selected, onToggle }: FilterGroupProps) {
  return (
    <section className="filter-group">
      <h2 className="section-label">{label}</h2>
      <div className="section-divider" />
      {options.map((option) => {
        const active = selected.includes(option.id);
        return (
          <button
            key={option.id}
            type="button"
            className={`filter-row${active ? " is-active" : ""}`}
            onClick={() => onToggle(option.id)}
            aria-pressed={active}
          >
            <span className="checkbox" aria-hidden>
              {active ? "✓" : ""}
            </span>
            {option.label}
          </button>
        );
      })}
    </section>
  );
}
