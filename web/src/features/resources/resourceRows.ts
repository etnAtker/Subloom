import { computed } from "vue";
import { useStore } from "../../stores/store";

export function useResourceRows(source: boolean) {
  const s = useStore();
  const list = computed(() => {
    const states = new Map(s.states.map((x) => [x.id, x]));
    return (source ? s.sources : s.rules)
      .map((r) => ({
        ...r,
        count: "count" in r ? Number(r.count) : 0,
        prefix: "prefix" in r ? r.prefix : "",
        state: states.get(r.id)!,
      }))
      .filter((r) => r.state);
  });
  return list;
}
export type Resource = ReturnType<typeof useResourceRows>["value"][number];
