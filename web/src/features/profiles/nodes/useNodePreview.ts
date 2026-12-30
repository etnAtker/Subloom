import {
  ref,
  shallowRef,
  computed,
  watch,
  type Ref,
  type ComputedRef,
} from "vue";
import { useStore } from "../../../stores/store";
import type { Types } from "../../../api/models";
export function useNodePreview(
  profile: Ref<Types["Profile"]>,
  collection: ComputedRef<Types["Collection"] | undefined>,
  group: ComputedRef<Types["Group"] | undefined>,
) {
  const s = useStore();
  let version = "";
  const preview = shallowRef<Types["SelectionPreview"]>();
  const loading = ref(false),
    failure = ref(""),
    query = ref("");
  const nodes = computed(() => preview.value?.nodes ?? []);
  const byId = computed(() => new Map(nodes.value.map((n) => [n.nodeId, n])));
  const sourceName = (id: string) => s.sources.find((x) => x.id === id)?.name;
  watch(
    () => [profile.value.sourceIds, profile.value.collections],
    (_, __, cleanup) => {
      loading.value = true;
      const controller = new AbortController();
      async function refreshPreview() {
        try {
          let nextVersion = "";
          const snapshot: Types["SelectionPreview"] = await s.api(
            "profiles/nodes" + (version ? "?nodesVersion=" + version : ""),
            {
              ...profile.value,
              groups: [],
              ruleBindings: [],
              baseYaml: "",
              overrideYaml: "",
            },
            "POST",
            (headers) => (nextVersion = headers.get("X-Nodes-Version") ?? ""),
            controller.signal,
          );
          if (!controller.signal.aborted) {
            if (version && nextVersion === version && preview.value)
              snapshot.nodes = preview.value.nodes;
            version = nextVersion;
            preview.value = snapshot;
            failure.value = "";
          }
        } catch (e) {
          if (!controller.signal.aborted) {
            failure.value = (e as Error).message;
            version = "";
            preview.value = undefined;
          }
        } finally {
          if (!controller.signal.aborted) loading.value = false;
        }
      }
      const timer = setTimeout(() => void refreshPreview(), 200);
      cleanup(() => {
        controller.abort();
        clearTimeout(timer);
      });
    },
    { deep: true, immediate: true },
  );
  watch(
    () => collection.value?.id ?? group.value?.id,
    () => (query.value = ""),
  );
  const issue = computed(() => {
    const snapshot = preview.value;
    if (!snapshot || loading.value) return "";
    const refs = collection.value
      ? [collection.value.id]
      : (group.value?.members
          .filter((m) => m.kind === "collection")
          .map((m) => m.id!) ?? []);
    for (const id of refs) {
      if (snapshot.errors[id]) return snapshot.errors[id];
      if (!snapshot.matches[id]) return "引用的集合已失效";
    }
    const candidates = new Set(
      profile.value.groups
        .filter((x) => x.kind === "dialer")
        .flatMap((x) =>
          x.members.flatMap((m) => snapshot.matches[m.id!] ?? []),
        ),
    );
    const assigned = new Map<string, string>();
    for (const x of profile.value.collections.filter((x) => x.isDialer)) {
      for (const id of snapshot.matches[x.id] ?? []) {
        const node = byId.value.get(id);
        if (candidates.has(id)) return node?.name + " 同时用作中转和落地节点";
        if (node?.bound)
          return (
            node.name + " 已指定 interface-name，无法同时设置 dialer-proxy"
          );
        if (!x.dialerGroupId) continue;
        if (assigned.has(id) && assigned.get(id) !== x.dialerGroupId)
          return node?.name + " 所属的落地集合选择了不同的中转组";
        assigned.set(id, x.dialerGroupId);
      }
    }
    return "";
  });
  const results = computed(() => {
    const ids = collection.value
      ? (preview.value?.matches[collection.value.id] ?? [])
      : [];
    return ids.map((id) => byId.value.get(id)!).filter(Boolean);
  });
  const visible = computed(() =>
    results.value.filter((n) =>
      [n.name, n.type, sourceName(n.sourceId)]
        .join(" ")
        .toLowerCase()
        .includes(query.value.trim().toLowerCase()),
    ),
  );
  return {
    loading,
    query,
    failure,
    preview,
    byId,
    nodes,
    sourceName,
    issue,
    results,
    visible,
  };
}
