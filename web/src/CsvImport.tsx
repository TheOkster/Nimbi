import CustomSelect from "./components/CustomSelect";
import { useState } from "react";
import { api } from "./api/client";
import { useLibrary } from "./context/LibraryContext";
import { UNKNOWN_STOREFRONT_ID } from "./types";

type Row = { title: string; platform: string; format: string; selected: boolean; duplicate: boolean };

function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [], cell = "", quoted = false, closed = false;
  text = text.replace(/^\uFEFF/, "");
  for (let i = 0; i < text.length; i++) {
    const char = text[i];
    if (quoted) {
      if (char === '"' && text[i + 1] === '"') { cell += '"'; i++; }
      else if (char === '"') { quoted = false; closed = true; }
      else cell += char;
    } else if (char === '"' && !cell && !closed) quoted = true;
    else if (char === ',' || char === '\n' || char === '\r') {
      row.push(cell); cell = ""; closed = false;
      if (char !== ',') {
        if (char === '\r' && text[i + 1] === '\n') i++;
        rows.push(row); row = [];
      }
    } else if (closed) throw new Error("Unexpected character after a quoted field.");
    else cell += char;
  }
  if (quoted) throw new Error("A quoted field is incomplete.");
  if (row.length || cell) { row.push(cell); rows.push(row); }
  return rows.filter(values => values.some(value => value.trim()));
}

export default function CsvImport({ close }: { close: () => void }) {
  const { catalog, games, reload } = useLibrary();
  const [rows, setRows] = useState<Row[]>([]);
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [bulkFormat, setBulkFormat] = useState("");
  const [extraColumns, setExtraColumns] = useState(false);
  const aliases: Record<string, string> = { switch: "Nintendo Switch", "switch 2": "Nintendo Switch 2", ps4: "PlayStation 4", ps5: "PlayStation 5", "3ds": "Nintendo 3DS", ds: "Nintendo DS", wii: "Wii" };
  const platformName = (value: string) => aliases[value.trim().toLowerCase()] ?? value.trim();
  const findPlatform = (value: string) => catalog.platforms.find(item => item.label.toLowerCase() === platformName(value).toLowerCase() || item.id.toLowerCase() === value.toLowerCase());
  const update = (index: number, patch: Partial<Row>) => setRows(current => current.map((row, i) => i === index ? { ...row, ...patch } : row));

  async function readFile(file: File) {
    try {
      const data = parseCsv(await file.text());
      const headers = (data.shift() ?? []).map(value => value.trim().toLowerCase());
      const name = headers.findIndex(value => value === "name" || value === "title");
      const platform = headers.indexOf("platform"), format = headers.indexOf("format");
      if (name < 0 || platform < 0) throw new Error("CSV needs Name and Platform columns.");
      setExtraColumns(data.some(row => row.some((value, i) => ![name, platform, format].includes(i) && value.trim())));
      const seen = new Set<string>();
      const parsed = data.map(values => {
        const title = (values[name] ?? "").trim(), platformValue = (values[platform] ?? "").trim();
        const formatValue = (values[format] ?? "").trim();
        const resolvedFormat = catalog.formats.find(item => item.label.toLowerCase() === formatValue.toLowerCase())?.label ?? formatValue;
        const key = [title, platformName(platformValue), resolvedFormat].join("\u0000").toLowerCase();
        const existing = games.some(game => game.name.toLowerCase() === title.toLowerCase() && game.storeCopies.some(copy => copy.sourceId === "manual") && game.platforms.some(p => p.id === findPlatform(platformValue)?.id) && (game.format ?? "").toLowerCase() === resolvedFormat.toLowerCase());
        const duplicate = seen.has(key) || existing;
        seen.add(key);
        return { title, platform: platformValue, format: resolvedFormat, selected: !duplicate, duplicate };
      });
      setRows(parsed); setMessage(`${parsed.length} rows loaded.`);
    } catch (error) { setRows([]); setMessage(error instanceof Error ? error.message : "Could not read CSV."); }
  }

  async function save() {
    const selected = rows.filter(row => row.selected);
    if (!selected.length || selected.some(row => !row.title || !row.platform)) { setMessage("Select games with a title and platform."); return; }
    const unknownFormats = selected.some(row => row.format && !catalog.formats.some(item => item.label === row.format));
    if (unknownFormats) { setMessage("Choose a format for each highlighted row."); return; }
    setBusy(true);
    try {
      const platformIds = new Map(catalog.platforms.map(item => [item.label.toLowerCase(), item.id]));
      for (const row of selected) {
        const name = platformName(row.platform);
        if (!findPlatform(row.platform) && !platformIds.has(name.toLowerCase())) {
          await api.createCatalogItem("platforms", name);
          await reload();
          const loaded = await api.loadLibrary();
          const created = loaded.catalog.platforms.find(item => item.label.toLowerCase() === name.toLowerCase());
          if (!created) throw new Error("Could not create platform.");
          platformIds.set(name.toLowerCase(), created.id);
        }
      }
      const result = await api.importManualGames(selected.map(row => ({ title: row.title, platformId: findPlatform(row.platform)?.id ?? platformIds.get(platformName(row.platform).toLowerCase())!, storefrontId: UNKNOWN_STOREFRONT_ID, format: row.format || null })));
      await reload(); setRows([]); setMessage(`Imported ${result.added} games. Skipped ${rows.length - result.added}.`);
    } catch (error) { setMessage(error instanceof Error ? error.message : "Import failed."); }
    finally { setBusy(false); }
  }

  return <div className="modal-backdrop"><section className="steam-modal csv-import" role="dialog" aria-modal="true" aria-label="Import CSV">
    <button className="modal-close" onClick={close} disabled={busy}>×</button>
    <h2>Import games from CSV</h2>
    <label>CSV file<input type="file" accept=".csv,text/csv" disabled={busy} onChange={event => { const file = event.target.files?.[0]; if (file) void readFile(file); }} /></label>
    {message && <p role="status">{message}</p>}
    {extraColumns && <p>Additional columns contain data and will be ignored.</p>}
    {!!rows.length && <>
      <label>Set format for selected games<CustomSelect value={bulkFormat} onChange={event => setBulkFormat(event.target.value)}><option value="">Unspecified</option>{catalog.formats.map(item => <option key={item.id} value={item.label}>{item.label}</option>)}</CustomSelect></label>
      <button type="button" onClick={() => setRows(current => current.map(row => row.selected ? { ...row, format: bulkFormat } : row))}>Apply format</button>
      <div className="csv-rows">{rows.map((row, index) => <div className="csv-row" key={index}>
        <label><input type="checkbox" checked={row.selected} onChange={event => update(index, { selected: event.target.checked })} /> Import row {index + 1}{row.duplicate ? " (possible duplicate)" : ""}</label>
        <input aria-label={`Title ${index + 1}`} value={row.title} onChange={event => update(index, { title: event.target.value })} />
        <input aria-label={`Platform ${index + 1}`} list="csv-platforms" value={row.platform} onChange={event => update(index, { platform: event.target.value })} />
        <CustomSelect aria-label={`Format ${index + 1}`} value={row.format} onChange={event => update(index, { format: event.target.value })}>
          <option value="">Unspecified</option>{row.format && !catalog.formats.some(item => item.label === row.format) && <option value={row.format}>{row.format} (unrecognized)</option>}{catalog.formats.map(item => <option key={item.id} value={item.label}>{item.label}</option>)}
        </CustomSelect>
        {row.platform && !findPlatform(row.platform) && <small>Will create {platformName(row.platform)}</small>}
      </div>)}</div>
      <datalist id="csv-platforms">{catalog.platforms.map(item => <option key={item.id} value={item.label} />)}</datalist>
      <button disabled={busy || !rows.some(row => row.selected)} onClick={() => void save()}>Import selected games</button>
    </>}
  </section></div>;
}
