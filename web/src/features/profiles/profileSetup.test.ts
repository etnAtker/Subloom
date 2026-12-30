import { it, expect } from "vitest";
import type { Types } from "../../api/models";
import {
  createCollections,
  createGroups,
  missingSources,
  upgradeProfile,
} from "./profileSetup";
import { builtin, refTo } from "./order";
function empty(): Types["Profile"] {
  return {
    schemaVersion: 1,
    baseYaml: "",
    overrideYaml: "",
    sourceIds: ["a", "b"],
    collections: [],
    groups: [],
    ruleBindings: [],
  };
}
it("每个关联来源只生成一个独立集合", () => {
  const p = empty();
  const sources = ["a", "b", "c"].map((id) => ({
    id,
    name: id,
    remote: false,
    content: "",
    prefix: "",
  }));
  createCollections(p, missingSources(p, sources));
  expect(p.collections.map((c) => c.inputs)).toEqual([
    [refTo("source", "a")],
    [refTo("source", "b")],
  ]);
  expect(missingSources(p, sources)).toEqual([]);
});
it("跳过已有绑定，保留兜底顺序和独立成员", () => {
  const p = empty();
  const rules = ["MATCH", "a", "b"].map((id) => ({
    id,
    name: id,
    hasMatch: id === "MATCH",
  }));
  p.ruleBindings.push({ rulesetId: "MATCH", target: builtin("DIRECT") });
  createGroups(p, rules, [builtin("DIRECT"), refTo("collection", "hk")]);
  createGroups(p, rules, [builtin("REJECT")]);
  expect(p.groups.map((g) => g.name)).toEqual(["a", "b"]);
  p.groups[0].members.pop();
  expect(p.groups[1].members).toHaveLength(2);
  expect(p.ruleBindings.map((b) => b.rulesetId)).toEqual(["a", "b", "MATCH"]);
  expect(p.ruleBindings[1].target.id).toBe(p.groups[1].id);
});
it("旧范围和中转链转换到来源与集合", () => {
  const p = empty();
  p.collections.push({
    id: "exit",
    name: "出口",
    inputs: [{ kind: "allRemote" }],
    isDialer: false,
  });
  p.groups.push({
    id: "via",
    name: "中转",
    kind: "dialer",
    strategy: "select",
    members: [],
    targetCollectionIds: ["exit"],
  });
  upgradeProfile(p, new Set(["b"]));
  expect(p.collections[0]).toMatchObject({
    isDialer: true,
    dialerGroupId: "via",
    inputs: [refTo("source", "b")],
  });
  expect(p.groups[0].targetCollectionIds).toBeUndefined();
});

it("保留原展示范围，合并旧版流量和到期字段", () => {
  const p = empty();
  p.infoOptions = {
    generateUserInfoHeader: false,
    group: {
      name: "旧组",
      mode: "both",
      used: false,
      total: false,
      remaining: true,
      expire: false,
      days: true,
    },
  };
  upgradeProfile(p, new Set());
  expect(p.infoOptions.group).toMatchObject({
    mode: "both",
    used: true,
    expire: true,
    remaining: false,
    days: false,
  });
});
