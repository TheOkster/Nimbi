import { useMemo, useState } from "react";
import trophy from "./assets/figma/achievement-unlocked.svg";
import type { Achievement, LibraryGame } from "./types";

type AchievementFilter = "all" | "unlocked" | "locked";

function achievementName(achievement: Achievement) {
  return achievement.hidden && !achievement.unlocked ? "Hidden achievement" : achievement.name;
}

function unlockDate(timestamp: number) {
  if (!timestamp) return "Unlocked";
  return `Unlocked ${new Intl.DateTimeFormat(undefined, { year: "numeric", month: "short", day: "numeric" }).format(new Date(timestamp * 1000))}`;
}

export default function GameAchievementsPage({ game, achievements, onBackToOverview, onSync, syncing, syncLabel }: {
  game: LibraryGame;
  achievements: Achievement[];
  onBackToOverview: () => void;
  onSync?: () => void;
  syncing?: boolean;
  syncLabel?: string;
}) {
  const [filter, setFilter] = useState<AchievementFilter>("all");
  const unlocked = achievements.filter(item => item.unlocked).length;
  const percent = achievements.length ? Math.round(unlocked / achievements.length * 100) : 0;
  const visible = useMemo(() => achievements.filter(item => filter === "all" || (filter === "unlocked" ? item.unlocked : !item.unlocked))
    .sort((a, b) => Number(b.unlocked) - Number(a.unlocked) || (a.unlocked ? b.unlockTime - a.unlockTime : achievementName(a).localeCompare(achievementName(b)))), [achievements, filter]);

  return <div className="achievements-page figma-achievements">
    <button className="achievements-back" onClick={onBackToOverview}>‹&nbsp; Game overview</button>
    <header className="achievements-heading">
      <div><p>{game.name}</p><h1>Achievements</h1></div>
      {onSync && <button className="glass-button" disabled={syncing} onClick={onSync}>{syncing ? "Syncing…" : syncLabel}</button>}
    </header>
    <section className="achievements-overall" aria-label="Overall achievement progress">
      <h2>Overall progress</h2>
      <div><strong>{achievements.length ? `${unlocked} / ${achievements.length} unlocked` : "Unavailable"}</strong><span>{achievements.length ? `${percent}%` : ""}</span></div>
      <div className="achievements-progress-track"><i style={{ width: `${percent}%` }} /></div>
    </section>
    <section className="achievements-collection">
      <header className="achievements-collection-header"><div><h2>All achievements</h2><p>{achievements.length} achievements</p></div>
        <div className="achievement-filters" role="group" aria-label="Filter achievements">
          {([["all", `All ${achievements.length}`], ["unlocked", `Unlocked ${unlocked}`], ["locked", `Locked ${achievements.length - unlocked}`]] as [AchievementFilter, string][]).map(([value, label]) => <button key={value} type="button" className={filter === value ? "active" : ""} aria-pressed={filter === value} onClick={() => setFilter(value)}>{label}</button>)}
        </div>
      </header>
      <div className="achievements-list">
        <div className="achievements-list-header"><span>Achievement</span><span>Global unlock rate</span><span>Your progress</span></div>
        {visible.map(item => <article className="achievement-row" key={item.id}>
          <div className="achievement-row-info"><span className={`achievement-row-icon ${item.unlocked ? "unlocked" : ""}`}><img src={trophy} alt="" /></span><div><h3>{achievementName(item)}</h3><p>{item.hidden && !item.unlocked ? "Details are hidden until unlocked." : item.description || "No description available."}</p></div></div>
          <span className="achievement-global" aria-label="Global unlock rate unavailable">—</span>
          <div className={`achievement-row-status ${item.unlocked ? "unlocked" : ""}`}>{item.unlocked ? unlockDate(item.unlockTime) : item.percentComplete != null && item.percentComplete > 0 ? <><span>{item.percentComplete}% complete</span><div className="achievement-personal-track"><i style={{ width: `${Math.min(100, item.percentComplete)}%` }} /></div></> : "Locked"}</div>
        </article>)}
        {!visible.length && <div className="achievement-state">{achievements.length ? "No achievements match this filter." : "This game does not expose achievement data."}</div>}
      </div>
    </section>
  </div>;
}
