export function formatShortDate(iso?: string | null): string {
  if (!iso) return "—";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return "—";

  return date.toLocaleDateString("en-GB", {
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });
}

export function isDueTodayUtc(iso?: string | null): boolean {
  if (!iso) return false;
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return false;

  const todayIso = new Date().toISOString().slice(0, 10);
  return date.toISOString().slice(0, 10) === todayIso;
}

export function formatDueDateDisplay(iso?: string | null): string {
  if (!iso) return "No due date";
  if (isDueTodayUtc(iso)) return "Today";
  return formatShortDate(iso);
}
