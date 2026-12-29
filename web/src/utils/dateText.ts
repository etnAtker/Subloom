export function dateText(value?: string | null) {
  if (!value) return "—";
  return new Date(value.endsWith("Z") ? value : value + "Z").toLocaleString();
}
