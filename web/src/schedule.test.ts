import { describe, expect, it } from "vitest";
import { intervals, readSchedule, writeSchedule } from "./schedule";

describe("更新计划", () => {
  it("新建时仅手动，切回手动清空定时计划", () => {
    expect(readSchedule().frequency).toBe("manual");
    expect(
      writeSchedule({ ...readSchedule("15 */6 * * *"), frequency: "manual" }),
    ).toBeNull();
  });
  it("所有可选间隔可往返，小时计划保留执行分钟", () => {
    for (const interval of intervals) {
      const minute = interval < 60 ? 0 : 15;
      const cron = writeSchedule({
        ...readSchedule(),
        frequency: "interval",
        interval,
        minute,
      });
      expect(readSchedule(cron)).toMatchObject({
        frequency: "interval",
        interval,
        minute,
      });
    }
    expect(
      writeSchedule({ ...readSchedule(), frequency: "interval", interval: 30 }),
    ).toBe("*/30 * * * *");
    expect(
      writeSchedule({ ...readSchedule(), frequency: "interval", minute: 15 }),
    ).toBe("15 */6 * * *");
  });
  it("保留固定时间并识别秒为零的六段计划", () => {
    const daily = readSchedule("0 30 8 * * *");
    expect(daily).toMatchObject({ frequency: "daily", hour: 8, minute: 30 });
    expect(writeSchedule(daily)).toBe("30 8 * * *");
    const weekly = readSchedule("30 8 * * 1,4,7");
    expect(weekly.weekdays).toEqual([1, 4, 0]);
    expect(writeSchedule(weekly)).toBe("30 8 * * 1,4,0");
    for (const monthDay of ["1", "31", "L"]) {
      const cron = `30 8 ${monthDay} * *`;
      expect(readSchedule(cron)).toMatchObject({
        frequency: "monthly",
        monthDay,
      });
      expect(writeSchedule(readSchedule(cron))).toBe(cron);
    }
  });
  it("无法表示的计划不降级、不覆盖", () => {
    for (const cron of [
      "15 30 8 * * *",
      "0 9 * * MON-FRI",
      "0 0 1 1 *",
      "*/7 * * * *",
      "0 9 1 * 1",
    ]) {
      const plan = readSchedule(cron);
      expect(plan.frequency).toBe("custom");
      expect(writeSchedule(plan, cron)).toBe(cron);
    }
  });
});
