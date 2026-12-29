import { computed } from "vue";
import { useStore } from "../../stores/store";
import { ruleLines } from "../../utils/ruleLines";
export function useResourceRows(source: boolean) {
  const s = useStore();
  const list = computed(() =>
    (source ? s.sources : s.rules)
      .map((r) => ({
        ...r,
        count: source ? 0 : ruleLines(r.content).length,
        prefix: "prefix" in r ? (r.prefix as string) : "",
        state: s.states.find((x) => x.id === r.id)!,
      }))
      .filter((r) => r.state),
  );
  return list;
}
export type Resource = ReturnType<typeof useResourceRows>["value"][number];
