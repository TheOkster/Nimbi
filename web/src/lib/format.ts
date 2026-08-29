export function formatPlaytime(seconds: number): string {
  const totalMinutes = Math.floor(Math.max(0, seconds) / 60);
  const hours = Math.floor(totalMinutes / 60);
  const remaining = totalMinutes % 60;
  return `${String(hours).padStart(2, "0")}:${String(remaining).padStart(2, "0")}`;
}

export function formatPlaytimeLong(seconds: number): string {
  const totalMinutes = Math.floor(Math.max(0, seconds) / 60);
  const hours = Math.floor(totalMinutes / 60);
  const remaining = totalMinutes % 60;
  return `${hours}h ${remaining}m`;
}

export function formatLastPlayed(iso: string | null): string {
  if (!iso) return "—";

  const date = new Date(iso);
  const now = new Date();
  const sameDay =
    date.getFullYear() === now.getFullYear() &&
    date.getMonth() === now.getMonth() &&
    date.getDate() === now.getDate();

  if (sameDay) return "Today";

  return date.toLocaleDateString("en-US", {
    month: "short",
    day: "numeric",
    year: date.getFullYear() === now.getFullYear() ? undefined : "numeric"
  });
}

export function formatReleaseDate(isoDate: string | null): string {
  if (!isoDate) return "Unknown";
  const date = new Date(`${isoDate}T00:00:00`);
  return date.toLocaleDateString("en-US", {
    month: "long",
    day: "numeric",
    year: "numeric"
  });
}

export function formatRating(rating: number | null): string {
  const value = Math.max(0, Math.min(5, rating ?? 0));
  return "★".repeat(value) + "☆".repeat(5 - value);
}

export function coverTones(title: string): { start: string; end: string } {
  let hash = 0;
  for (let index = 0; index < title.length; index += 1) {
    hash = (hash * 31 + title.charCodeAt(index)) >>> 0;
  }
  const hue = hash % 360;
  return {
    start: `hsl(${hue} 28% 18%)`,
    end: `hsl(${(hue + 42) % 360} 22% 10%)`
  };
}
