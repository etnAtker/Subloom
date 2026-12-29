import { defineStore } from "pinia";
import type { Mirror } from "./mirror";
import { ref } from "vue";
import type { components } from "./api";
export type Types = components["schemas"];
export type Draft = Types["Draft"] & {
  currentBuildId?: string | null;
  error?: string;
  diagnostic?: { code: string; message: string };
  pending?: boolean;
  unpublishedChanges?: boolean;
  blocked?: boolean;
};
export type State = {
  id: string;
  source: boolean;
  owned: boolean;
  remote: boolean;
  enabled: boolean;
  detected?: string;
  settings?: Types["ResourceState"];
};
export type Agent = {
  id: string;
  name: string;
  enabled: boolean;
  online: boolean;
  latency?: number;
  version?: string;
};
export function dateText(value?: string | null) {
  if (!value) return "—";
  return new Date(value.endsWith("Z") ? value : value + "Z").toLocaleString();
}
export const useStore = defineStore("app", () => {
  const states = ref<State[]>([]),
    agents = ref<Agent[]>([]),
    shared = ref<Draft[]>([]);
  const session = ref<Types["Session"]>();
  const error = ref(""),
    message = ref(""),
    pending = ref(new Set<string>());
  const busy = (key: string) => pending.value.has(key);
  const profiles = ref<Draft[]>([]),
    sources = ref<Types["Source"][]>([]),
    rules = ref<Types["Ruleset"][]>([]);
  const mirrors = ref<Mirror[]>([]);
  const users = ref<Types["Member"][]>([]);
  async function api(
    path: string,
    data?: unknown,
    method = data === undefined ? "GET" : "POST",
    onSuccess?: (headers: Headers) => void,
  ) {
    const res = await fetch("/api/" + path, {
      method,
      headers: {
        "Content-Type": "application/json",
        "X-CSRF": session.value?.csrf ?? "",
      },
      body: JSON.stringify(data),
    });
    const text = await res.text();
    const json = res.headers.get("Content-Type")?.includes("application/json");
    if (!res.ok) {
      if (res.status === 401 && session.value?.user) await refresh();
      throw Error(
        res.status === 409
          ? "名称已占用或版本已变化，请刷新后重试"
          : res.status === 401
            ? "会话已过期或账号密码无效"
            : res.status === 403
              ? "没有操作权限"
              : res.status === 400 && json
                ? (JSON.parse(text)?.message ?? JSON.parse(text))
                : "请求失败（" + res.status + "）",
      );
    }
    onSuccess?.(res.headers);
    return json ? JSON.parse(text) : text;
  }
  let generation = 0;
  async function refresh() {
    const request = ++generation;
    const current = await api("auth/session");
    if (request !== generation) return;
    session.value = current;
    if (session.value?.user) {
      const data = await Promise.all([
        api("profiles"),
        api("sources"),
        api("rulesets"),
        session.value.user.admin ? api("users") : [],
        api("resources"),
        api("agents"),
        api("profiles/shared"),
        api("mirrors"),
      ]);
      if (request !== generation) return;
      [
        profiles.value,
        sources.value,
        rules.value,
        users.value,
        states.value,
        agents.value,
        shared.value,
        mirrors.value,
      ] = data;
    } else {
      profiles.value = [];
      sources.value = [];
      rules.value = [];
      users.value = [];
      states.value = [];
      agents.value = [];
      shared.value = [];
      mirrors.value = [];
    }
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
    run,
    error,
    message,
    busy,
  };
});
