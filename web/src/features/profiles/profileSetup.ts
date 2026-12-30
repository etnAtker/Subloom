import type { Types } from "../../api/models";
import { bindRule, refTo, groupTargets } from "./order";
type Profile = Types["Profile"];

export function upgradeProfile(p: Profile, remote: Set<string>) {
  const info = p.infoOptions?.group;
  if (info) {
    info.used ||= info.total || info.remaining;
    info.expire ||= info.days;
    info.total = info.remaining = info.days = false;
  }
  for (const c of p.collections) {
    c.inputs = c.inputs.flatMap((m) => {
      if (!["all", "allRemote", "allLocal"].includes(m.kind)) return [m];
      return p.sourceIds
        .filter(
          (id) =>
            m.kind === "all" || remote.has(id) === (m.kind === "allRemote"),
        )
        .map((id) => refTo("source", id));
    });
  }
  for (const g of p.groups) {
    if (g.kind !== "dialer") continue;
    for (const id of g.targetCollectionIds ?? []) {
      const c = p.collections.find((x) => x.id === id);
      if (c) {
        c.isDialer = true;
        c.dialerGroupId = g.id;
      }
    }
    delete g.targetCollectionIds;
  }
}
function uniqueName(name: string, items: { name: string }[]) {
  let result = name;
  for (let i = 2; items.some((x) => x.name === result); i++)
    result = name + " (" + i + ")";
  return result;
}
export function missingSources(
  p: Profile,
  sources: Pick<Types["SourceItem"], "id" | "name">[],
) {
  const existing = new Set(
    p.collections
      .filter(
        (c) =>
          c.inputs.length === 1 &&
          c.inputs[0].kind === "source" &&
          !c.include &&
          !c.exclude &&
          !c.protocols?.length,
      )
      .map((c) => c.inputs[0].id),
  );
  return sources.filter(
    (x) => p.sourceIds.includes(x.id) && !existing.has(x.id),
  );
}
export function createCollections(
  p: Profile,
  sources: Pick<Types["SourceItem"], "id" | "name">[],
) {
  for (const source of sources)
    p.collections.push({
      id: crypto.randomUUID(),
      name: uniqueName(source.name, p.collections),
      isDialer: false,
      inputs: [refTo("source", source.id)],
    });
}
export function unboundRules(
  p: Profile,
  rules: Pick<Types["RuleItem"], "id" | "name" | "hasMatch">[],
) {
  const bound = new Set(p.ruleBindings.map((b) => b.rulesetId));
  return rules.filter((r) => !bound.has(r.id));
}
export function createGroups(
  p: Profile,
  rules: Pick<Types["RuleItem"], "id" | "name" | "hasMatch">[],
  members: Types["Input"][],
) {
  const reserved = groupTargets([]).map((x) => ({ name: x.label }));
  for (const rule of unboundRules(p, rules)) {
    const id = crypto.randomUUID();
    p.groups.push({
      id,
      name: uniqueName(rule.name.replaceAll(",", "，"), [
        ...reserved,
        ...p.groups,
      ]),
      kind: "normal",
      strategy: "select",
      members: members.map((m) => ({ ...m })),
    });
    bindRule(p.ruleBindings, rules, rule.id, refTo("group", id));
  }
}
export function defaultInfoGroup(): Types["InfoGroup"] {
  return {
    name: "订阅信息",
    mode: "source",
    used: true,
    total: false,
    remaining: false,
    expire: true,
    days: false,
  };
}
