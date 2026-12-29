import { rewrite } from "./mirror";
import { readSchedule } from "./schedule";
import type { Types, Mirror } from "../../api/models";

export type RemoteRow = {
  id: string;
  name: string;
  settings: Types["ResourceState"];
};
export type EditField = Exclude<keyof Types["RemotePatch"], "ids" | "source">;

export function currentValue(row: RemoteRow, field: EditField) {
  const value = row.settings[field];
  return value == null ? "" : String(value);
}

export function planLabel(cron: string) {
  const p = readSchedule(cron);
  const pad = (n: number) => String(n).padStart(2, "0");
  const time = pad(p.hour) + ":" + pad(p.minute);
  switch (p.frequency) {
    case "manual":
      return "仅手动";
    case "interval":
      return p.interval < 60
        ? `每 ${p.interval} 分钟`
        : `每 ${p.interval / 60} 小时 · ${pad(p.minute)} 分`;
    case "daily":
      return "每天 " + time;
    case "weekly":
      return (
        p.weekdays.map((day) => "周" + "日一二三四五六"[day]).join("、") +
        " " +
        time
      );
    case "monthly":
      return (
        "每月" +
        (p.monthDay === "L" ? "最后一天" : p.monthDay + " 日") +
        " " +
        time
      );
    case "custom":
      return "自定义计划";
  }
}

export function previewEdit(
  rows: RemoteRow[],
  patch: Types["RemotePatch"],
  mirrors: Mirror[],
) {
  const target = mirrors.find((m) => m.id === patch.mirrorId);
  const unmatched: RemoteRow[] = [];
  let changed = 0,
    refresh = 0,
    disabled = 0;
  for (const row of rows) {
    const r = row.settings;
    const skipMirror = target && !rewrite(r.url!, target);
    if (skipMirror) unmatched.push(row);
    const differs = (key: EditField) =>
      patch[key] != null && currentValue(row, key) !== String(patch[key]);
    const fetch =
      differs("agentId") ||
      (!skipMirror && differs("mirrorId")) ||
      differs("format") ||
      differs("userAgent");
    if (fetch || differs("cron") || differs("zone") || differs("enabled"))
      changed++;
    if (fetch && (patch.enabled ?? r.enabled)) refresh++;
    if (r.enabled && patch.enabled === false) disabled++;
  }
  return { changed, refresh, disabled, unmatched };
}
