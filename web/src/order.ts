import type { Types } from "./store";

export function move<T>(arr: T[], i: number, d: number) {
  arr.splice(i + d, 0, ...arr.splice(i, 1));
}

export function ruleLines(content: string) {
  return content
    .split("\n")
    .map((line) => line.trim())
    .filter((line) => line && !line.startsWith("#"));
}

export function bindRule(
  bindings: Types["Binding"][],
  rules: Types["Ruleset"][],
  id: string,
  target: Types["Input"] = builtin("DIRECT"),
) {
  const at = bindings.findIndex((binding) =>
    ruleLines(
      rules.find((rule) => rule.id === binding.rulesetId)?.content ?? "",
    ).includes("MATCH"),
  );
  bindings.splice(at < 0 ? bindings.length : at, 0, {
    rulesetId: id,
    target,
  });
}

export const builtin = (name: string): Types["Input"] => ({
  kind: "builtin",
  name,
});
export const refTo = (kind: string, id: string): Types["Input"] => ({
  kind,
  id,
});
export function inputKey(x: Types["Input"]) {
  return x.kind + ":" + (x.name || x.id || x.nodeId || "");
}
export function groupTargets(groups: Types["Group"][]) {
  return [
    ...["DIRECT", "REJECT", "REJECT-DROP"].map((name) => ({
      label: name,
      value: builtin(name),
    })),
    ...groups
      .filter((g) => g.kind === "normal")
      .map((g) => ({ label: g.name, value: refTo("group", g.id) })),
  ];
}
