import { createApi } from "../api/client";
import { defineStore } from "pinia";
import type { Mirror, Agent, State, Draft, Types } from "../api/models";
import { ref } from "vue";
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
