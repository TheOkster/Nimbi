import { useState, type FormEvent } from "react";
import { api } from "../api/client";
import { formatGamePlaytime, formatPlaytime } from "../lib/formatPlaytime";
import type { LibraryGame } from "../types";

export default function GameActivityPanel({ game, statusLabel, sourceLabel, achievementMetric, onAchievements, saving, saveChanges }: {
  game: LibraryGame;
  statusLabel: string;
  sourceLabel: string;
  achievementMetric: string;
  onAchievements: () => void;
  saving: boolean;
  saveChanges: (write: () => Promise<void>, onSaved: () => void) => Promise<void>;
}) {
  const [editing, setEditing] = useState(false);
  const [mode, setMode] = useState<"fixed" | "adjustment">("fixed");
  const [direction, setDirection] = useState<"add" | "subtract">("add");
  const [hours, setHours] = useState("0");
  const [minutes, setMinutes] = useState("0");
  const [seconds, setSeconds] = useState("0");
  function selectMode(nextMode: "fixed" | "adjustment") {
    const amount = nextMode === "fixed" ? game.playtimeSeconds : game.playtimeAdjustmentSeconds ?? 0;
    const magnitude = Math.abs(amount);
    setMode(nextMode);
    setDirection(amount < 0 ? "subtract" : "add");
    setHours(String(Math.floor(magnitude / 3600)));
    setMinutes(String(Math.floor(magnitude % 3600 / 60)));
    setSeconds(String(magnitude % 60));
  }
  function startEditing() {
    selectMode(game.playtimeAdjustmentSeconds != null ? "adjustment" : "fixed");
    setEditing(true);
  }
  function savePlaytime(event: FormEvent) {
    event.preventDefault();
    const total = Number(hours) * 3600 + Number(minutes) * 60 + Number(seconds);
    if (!Number.isSafeInteger(total) || total < 0) return;
    const adjustment = direction === "subtract" ? -total : total;
    void saveChanges(() => mode === "fixed" ? api.editPlaytime(game.id, total)
      : api.editPlaytime(game.id, null, adjustment), () => setEditing(false));
  }
  return (
    <section className="glass-panel progress-panel">
      <header>
        <h2>Game Activity</h2>
        <span className="runtime-pill">
          {game.source === "manual" ? "Local record" : `${sourceLabel} sync`}
        </span>
      </header>
      <div className="metric-grid activity-metrics">
        <Metric value={game.manualPlaytimeSeconds != null || game.playtimeAdjustmentSeconds != null ? formatPlaytime(game.playtimeSeconds) : formatGamePlaytime(game)} label="Playtime" onClick={startEditing} />
        <Metric
          value={achievementMetric}
          label="Achievements"
          onClick={onAchievements}
        />
        <Metric
          value={game.playtimeTwoWeeksSeconds ? formatPlaytime(game.playtimeTwoWeeksSeconds) :
            game.source === "nintendo" ? "Unavailable" : "No recent play"}
          label="Last two weeks"
        />
        <Metric value={statusLabel} label="Library status" />
      </div>
      {editing && <form className="playtime-editor" onSubmit={savePlaytime}>
        <label>Playtime mode<select value={mode} onChange={event => selectMode(event.target.value as "fixed" | "adjustment")}>
          <option value="fixed">Set total</option><option value="adjustment">Adjust synced total</option>
        </select></label>
        {mode === "adjustment" && <label>Adjustment<select value={direction} onChange={event => setDirection(event.target.value as "add" | "subtract")}>
          <option value="add">Add (+)</option><option value="subtract">Subtract (−)</option>
        </select></label>}
        <label>Hours<input type="number" min="0" step="1" required value={hours} onChange={event => setHours(event.target.value)} /></label>
        <label>Minutes<input type="number" min="0" max="59" step="1" required value={minutes} onChange={event => setMinutes(event.target.value)} /></label>
        <label>Seconds<input type="number" min="0" max="59" step="1" required value={seconds} onChange={event => setSeconds(event.target.value)} /></label>
        <div className="playtime-actions">
          <button type="submit" disabled={saving}>Save</button>
          <button type="button" disabled={saving} onClick={() => setEditing(false)}>Cancel</button>
          {(game.manualPlaytimeSeconds != null || game.playtimeAdjustmentSeconds != null) && <button type="button" disabled={saving} onClick={() => {
            void saveChanges(() => api.editPlaytime(game.id, null), () => setEditing(false));
          }}>Use synced playtime</button>}
        </div>
      </form>}
      <p className="activity-note">
        {game.manualPlaytimeSeconds != null ? "Playtime is set manually." : game.playtimeAdjustmentSeconds != null
          ? "Playtime includes a manual adjustment to the synced total." : game.source === "manual"
          ? "This activity reflects the information saved in your local library."
          : `Available activity comes from ${sourceLabel}. Nimbi does not invent session history.`}
      </p>
    </section>
  );
}

function Metric({
  value,
  label,
  onClick,
}: {
  value: string;
  label: string;
  onClick?: () => void;
}) {
  if (onClick) {
    return (
      <button className="metric metric-link" onClick={onClick}>
        <strong>{value}</strong><span>{label} →</span>
      </button>
    );
  }
  return <div className="metric"><strong>{value}</strong><span>{label}</span></div>;
}
