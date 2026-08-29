import type { CatalogItem } from "../types/game";

export function PlatformBadge({ platform }: { platform: CatalogItem }) {
  return (
    <div className="platform-badge">
      {platform.iconUrl ? (
        <img src={platform.iconUrl} alt="" width={22} height={22} />
      ) : (
        <span className={`platform-mark platform-mark--${platform.id}`}>{platform.shortLabel}</span>
      )}
    </div>
  );
}
