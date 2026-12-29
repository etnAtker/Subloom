import { describe, expect, it } from "vitest";
import { planLabel, previewEdit, type RemoteRow } from "./remoteEdit";

const mirror = {
  id: "cdn",
  name: "镜像",
  original: "https://rules.example.org/",
  replacement: "https://cdn.example.org/",
};
const rows: RemoteRow[] = [
  {
    id: "a",
    name: "甲",
    settings: { enabled: true, url: mirror.original + "a", format: "auto" },
  },
  {
    id: "b",
    name: "乙",
    settings: { enabled: false, url: mirror.original + "b", format: "domain" },
  },
  {
    id: "c",
    name: "丙",
    settings: {
      enabled: true,
      url: "https://example.org/c",
      mirrorId: "other",
      format: "auto",
    },
  },
];
const base = { source: false, ids: rows.map((row) => row.id) };

describe("批量编辑预览", () => {
  it("未匹配镜像时保留关联，其他字段仍生效", () => {
    const patch = { ...base, mirrorId: mirror.id };
    expect(previewEdit(rows, patch, [mirror])).toEqual({
      changed: 2,
      refresh: 1,
      disabled: 0,
      unmatched: [rows[2]],
    });
    expect(
      previewEdit(rows, { ...patch, format: "domain", userAgent: "Custom" }, [
        mirror,
      ]),
    ).toMatchObject({ changed: 3, refresh: 2 });
  });
  it("按保存后的启用状态计算拉取数，跳过原值和仅计划变更", () => {
    expect(
      previewEdit(rows, { ...base, agentId: "", cron: "", userAgent: "" }, [])
        .changed,
    ).toBe(0);
    expect(previewEdit(rows, { ...base, cron: "0 6 * * *" }, [])).toMatchObject(
      { changed: 3, refresh: 0 },
    );
    expect(
      previewEdit(rows, { ...base, enabled: false, agentId: "home" }, []),
    ).toMatchObject({ disabled: 2, refresh: 0 });
    expect(
      previewEdit(rows, { ...base, enabled: true, agentId: "home" }, [])
        .refresh,
    ).toBe(3);
  });
  it("保留周计划的全部日期，区分每月底和自定义计划", () => {
    expect(planLabel("30 8 * * 1,4")).toBe("周一、周四 08:30");
    expect(planLabel("5 9 L * *")).toBe("每月最后一天 09:05");
    expect(planLabel("15 30 8 * * 1-5")).toBe("自定义计划");
  });
});
