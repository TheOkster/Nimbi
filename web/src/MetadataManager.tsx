import { useState, type FormEvent } from "react";
import { api } from "./api/client";
import { useErrors } from "./context/ErrorContext";
import { useLibrary } from "./context/LibraryContext";
import Icon from "./Icon";
import { useRoute } from "./routing/RouteContext";

type Kind = "tags" | "categories" | "platforms" | "formats" | "statuses" | "storefronts" | "sources";
const kinds: { id: Kind; label: string; singular: string }[] = [
  { id: "tags", label: "Tags", singular: "tag" },
  { id: "categories", label: "Categories", singular: "category" },
  { id: "platforms", label: "Platforms", singular: "platform" },
  { id: "formats", label: "Formats", singular: "format" },
  { id: "statuses", label: "Statuses", singular: "status" },
  { id: "storefronts", label: "Storefronts", singular: "storefront" },
  { id: "sources", label: "Sources", singular: "source" },
];

export default function MetadataManager() {
  const { catalog, games, reload } = useLibrary();
  const { reportError } = useErrors();
  const { openSettings } = useRoute();
  const [labels, setLabels] = useState<Partial<Record<Kind, string>>>({});
  const [saving, setSaving] = useState<Kind | null>(null);
  const [message, setMessage] = useState("");

  function namesFor(kind: Kind) {
    const existing = catalog[kind].map(item => item.label);
    const used = kind === "tags" ? games.flatMap(game => game.tags)
      : kind === "categories" ? games.map(game => game.category) : [];
    const names = new Map<string, string>();
    for (const name of [...existing, ...used]) {
      const key = name.toLocaleLowerCase();
      if (!names.has(key)) names.set(key, name);
    }
    return [...names.values()].sort((a, b) => a.localeCompare(b));
  }

  async function add(event: FormEvent, kind: Kind) {
    event.preventDefault();
    const value = (labels[kind] ?? "").trim();
    if (!value || saving) return;
    if (namesFor(kind).some(name => name.toLocaleLowerCase() === value.toLocaleLowerCase())) {
      setMessage(`${value} already exists.`);
      return;
    }
    setSaving(kind);
    setMessage("");
    try {
      await api.createCatalogItem(kind, value);
      await reload();
      setLabels(current => ({ ...current, [kind]: "" }));
      setMessage(`Added ${value}.`);
    } catch (error) {
      reportError(String(error));
    } finally {
      setSaving(null);
    }
  }

  return <main className="site-shell settings-page metadata-page">
    <aside className="glass-sidebar settings-sidebar">
      <button className="back-link" onClick={openSettings}><Icon name="back" /> Settings</button>
      <div className="settings-identity"><h2>Library metadata</h2></div>
      <nav className="metadata-navigation" aria-label="Metadata types">
        {kinds.map(kind => <a key={kind.id} href={`#metadata-${kind.id}`}>{kind.label}</a>)}
      </nav>
    </aside>
    <section className="settings-content metadata-content">
      <header className="settings-header"><div><h1>Library metadata</h1><p>Choose the values available for your games.</p></div></header>
      {message && <p className="settings-message" role="status">{message}</p>}
      <div className="metadata-sections">
        {kinds.map(({ id, label, singular }) => {
          const names = namesFor(id);
          return <section className="glass-panel metadata-section" id={`metadata-${id}`} key={id}>
            <header><h2>{label}</h2><span>{names.length}</span></header>
            <form onSubmit={event => void add(event, id)}>
              <input aria-label={`New ${singular}`} placeholder={`Add ${singular}`} value={labels[id] ?? ""}
                onChange={event => setLabels(current => ({ ...current, [id]: event.target.value }))} />
              <button type="submit" disabled={saving !== null || !(labels[id] ?? "").trim()}>Add</button>
            </form>
            {names.length ? <ul>{names.map(name => <li key={name}>{name}</li>)}</ul>
              : <p className="metadata-empty">No {label.toLowerCase()} yet.</p>}
          </section>;
        })}
      </div>
    </section>
  </main>;
}
