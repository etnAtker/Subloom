import { ref } from "vue";
import { useMessage } from "naive-ui";
import { useStore } from "../../stores/store";
export function useResourceRefresh() {
  const s = useStore();
  const message = useMessage();
  const refreshing = ref(new Map<string, symbol>());
  async function refresh(ids: string[], started?: string[]) {
    const pending = started ? ids : ids.filter((x) => !refreshing.value.has(x));
    if (!pending.length) return;
    const operation = Symbol();
    for (const key of pending) refreshing.value.set(key, operation);
    try {
      const owner = s.session?.user?.id;
      let tasks: string[] =
        started ?? (await s.api("resources/refresh", pending));
      while (tasks.length) {
        await new Promise((r) => setTimeout(r, 550));
        if (s.session?.user?.id !== owner) return;
        tasks = await s.api("tasks/running", tasks);
      }
      await s.refresh();
    } catch (e) {
      message.error((e as Error).message);
    } finally {
      for (const key of pending)
        if (refreshing.value.get(key) === operation)
          refreshing.value.delete(key);
    }
  }
  return { refreshing, refresh };
}
