import type { CSSProperties } from "react";
import type { CompletionStatus } from "../types/game";

export function StatusPill({ status }: { status: CompletionStatus }) {
  const style = {
    "--status-accent": status.accent
  } as CSSProperties;

  return (
    <span className="pill status-pill" style={style}>
      <span className="status-dot" aria-hidden />
      {status.label}
    </span>
  );
}
