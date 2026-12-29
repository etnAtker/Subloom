export type Frequency =
  "manual" | "interval" | "daily" | "weekly" | "monthly" | "custom";

export interface Schedule {
  frequency: Frequency;
  interval: number;
  hour: number;
  minute: number;
  weekdays: number[];
  monthDay: string;
}

// Cron 的步长在整点或午夜重置，只提供整除一小时或一天的间隔。
export const intervals = [
  1,
  2,
  3,
  4,
  5,
  6,
  10,
  12,
  15,
  20,
  30,
  ...[1, 2, 3, 4, 6, 8, 12].map((h) => h * 60),
];

export function readSchedule(cron?: string | null): Schedule {
  const plan: Schedule = {
    frequency: "manual",
    interval: 360,
    hour: 0,
    minute: 0,
    weekdays: [1],
    monthDay: "1",
  };
  if (!cron?.trim()) return plan;
  plan.frequency = "custom";
  const fields = cron.trim().split(/\s+/);
  if (fields.length === 6 && fields[0] === "0") fields.shift();
  const [minute, hour, day, month, week] = fields;
  if (fields.length !== 5 || month !== "*") return plan;

  if (day === "*" && week === "*" && (hour === "*" || /^\*\/\d+$/.test(hour))) {
    const step = (field: string) =>
      field === "*" ? 1 : Number(field.slice(2));
    if (
      hour === "*" &&
      /^(\*|\*\/\d+)$/.test(minute) &&
      intervals.includes(step(minute)) &&
      step(minute) < 60
    ) {
      return { ...plan, frequency: "interval", interval: step(minute) };
    }
    const interval = step(hour) * 60;
    if (/^[0-5]?\d$/.test(minute) && intervals.includes(interval)) {
      return {
        ...plan,
        frequency: "interval",
        interval,
        minute: Number(minute),
      };
    }
    return plan;
  }

  if (!/^[0-5]?\d$/.test(minute) || !/^([01]?\d|2[0-3])$/.test(hour))
    return plan;
  plan.minute = Number(minute);
  plan.hour = Number(hour);
  if (day === "*" && week === "*") plan.frequency = "daily";
  else if (day === "*" && /^[0-7](,[0-7])*$/.test(week)) {
    plan.frequency = "weekly";
    plan.weekdays = [...new Set(week.split(",").map((n) => Number(n) % 7))];
  } else if (week === "*" && /^(L|0?[1-9]|[12]\d|3[01])$/.test(day)) {
    plan.frequency = "monthly";
    plan.monthDay = day === "L" ? day : String(Number(day));
  }
  return plan;
}

export function writeSchedule(plan: Schedule, original?: string | null) {
  const { interval, minute, hour, weekdays, monthDay } = plan;
  const step = (n: number) => (n === 1 ? "*" : "*/" + n);
  switch (plan.frequency) {
    case "manual":
      return null;
    case "interval":
      return interval < 60
        ? `${step(interval)} * * * *`
        : `${minute} ${step(interval / 60)} * * *`;
    case "daily":
      return `${minute} ${hour} * * *`;
    case "weekly":
      return `${minute} ${hour} * * ${weekdays.join(",")}`;
    case "monthly":
      return `${minute} ${hour} ${monthDay} * *`;
    case "custom":
      return original;
  }
}
