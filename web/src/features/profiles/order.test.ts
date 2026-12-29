import { expect, it } from "vitest";
import type { Types } from "../../api/models";
import { bindRule, move } from "./order";

it("新规则插在兜底前，调整顺序保留绑定目标", () => {
  const rules = [
    { id: "rest", name: "兜底", content: "# 默认策略\nMATCH\n" },
    { id: "local", name: "本地", content: "DOMAIN,lan.test" },
    { id: "games", name: "游戏", content: "DOMAIN,game.test" },
  ];
  const bindings: Types["Binding"][] = [];
  for (const rule of rules) bindRule(bindings, rules, rule.id);
  bindings[1].target = { kind: "group", id: "proxy" };
  move(bindings, 1, -1);
  expect(bindings.map((b) => b.rulesetId)).toEqual(["games", "local", "rest"]);
  expect(bindings[0].target.id).toBe("proxy");
});
