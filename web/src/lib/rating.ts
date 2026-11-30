export type RatingTone = "poor" | "mixed" | "good" | "excellent";

/** Metacritic-inspired score bands, with a separate top band for excellent scores. */
export function ratingTone(score: number | null | undefined): RatingTone | null {
  if (score == null || !Number.isFinite(score)) return null;
  if (score < 60) return "poor";
  if (score < 75) return "mixed";
  if (score < 90) return "good";
  return "excellent";
}

export function ratingToneClass(score: number | null | undefined): string {
  const tone = ratingTone(score);
  return tone ? `rating-tone-${tone}` : "rating-tone-unrated";
}
