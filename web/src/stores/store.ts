import { createApi } from "../api/client";
import { defineStore } from "pinia";
import type {
  Mirror,
  Agent,
  State,
  ProfileItem,
  Named,
  Types,
} from "../api/models";
import { computed, ref } from "vue";
export const useStore = defineStore("app", () => {
  const sourceStates = ref<State[]>([]),
    ruleStates = ref<State[]>([]),
    states = computed(() => [...sourceStates.value, ...ruleStates.value]),
    agents = ref<Agent[]>([]),
    shared = ref<
      (Named & { sharedBy: string; blocked: boolean; missing: boolean })[]
    >([]);
  const session = ref<Types["Session"]>();
  const error = ref(""),
    message = ref(""),
    pending = ref(new Set<string>());
  const busy = (key: string) => pending.value.has(key);
  const profiles = ref<ProfileItem[]>([]),
    sources = ref<Types["SourceItem"][]>([]),
    rules = ref<Types["RuleItem"][]>([]);
  const mirrors = ref<Mirror[]>([]);
  const users = ref<Types["Member"][]>([]);
  const api = createApi(
    () => session.value?.csrf ?? "",
    async () => {
      if (session.value?.user) await refresh();
    },
  );
  let generation = 0;
  async function refresh() {
    const request = ++generation;
    const current = await api("auth/session");
    if (request !== generation) return;
    if (session.value?.user?.id !== current.user?.id) {
      requests.clear();
      resourceRequests.clear();
      profiles.value = [];
      sources.value = [];
      rules.value = [];
      users.value = [];
      sourceStates.value = [];
      ruleStates.value = [];
      agents.value = [];
      shared.value = [];
      mirrors.value = [];
    }
    session.value = current;
  }
  const requests = new Map<string, symbol>();
  async function load<T>(key: string, target: { value: T }) {
    const request = Symbol();
    requests.set(key, request);
    const data = await api(key);
    if (requests.get(key) === request) target.value = data;
  }
  const loadProfiles = () => load("catalog/profiles", profiles);
  const loadShared = () => load("catalog/shared", shared);
  const loadUsers = () => load("users", users);
  const loadAgents = () => load("agents", agents);
  const loadMirrors = () => load("mirrors", mirrors);
  const resourceRequests = new Map<boolean, Map<string, symbol>>();
  async function loadResources(source: boolean, ids?: string[]) {
    if (ids && !ids.length) return;
    const path = "catalog/resources?source=" + source;
    // 全量请求开启新一轮加载。局部刷新只替换本轮涉及的 ID。
    const latest =
      (ids && resourceRequests.get(source)) ?? new Map<string, symbol>();
    resourceRequests.set(source, latest);
    const request = Symbol();
    for (const id of ids ?? []) latest.set(id, request);
    const data: Types["ResourceCatalog"] = await api(path, ids);
    if (resourceRequests.get(source) !== latest) return;
    const selected = (id: string) =>
      ids ? latest.get(id) === request : !latest.has(id);
    function merge<T extends { id: string }>(current: T[], rows: T[]) {
      if (!ids && !latest.size) return rows;
      const changes = new Map(
        rows.filter((row) => selected(row.id)).map((row) => [row.id, row]),
      );
      const next: T[] = [];
      for (const row of current) {
        if (!selected(row.id)) next.push(row);
        else {
          const updated = changes.get(row.id);
          if (updated) next.push(updated);
          changes.delete(row.id);
        }
      }
      return next.concat([...changes.values()]);
    }
    const states = source ? sourceStates : ruleStates;
    states.value = merge(states.value, data.states);
    if (source) sources.value = merge(sources.value, data.sources);
    else rules.value = merge(rules.value, data.rules);
  }
  async function run(action: () => Promise<void>, success = "", key?: string) {
    if (key && busy(key)) return;
    error.value = message.value = "";
    if (key) pending.value.add(key);
    try {
      await action();
      message.value = success;
    } catch (e) {
      error.value = (e as Error).message;
    } finally {
      if (key) pending.value.delete(key);
    }
  }
  return {
    session,
    states,
    agents,
    shared,
    mirrors,
    profiles,
    sources,
    rules,
    users,
    api,
    refresh,
    loadProfiles,
    loadShared,
    loadUsers,
    loadAgents,
    loadMirrors,
    loadResources,
    run,
    error,
    message,
    busy,
  };
});
