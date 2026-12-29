<script setup lang="ts">
import { computed, ref } from "vue";
import {
  NModal,
  NInput,
  NButton,
  NCheckbox,
  NCheckboxGroup,
  NEmpty,
} from "naive-ui";
import { inputKey, groupTargets, refTo } from "../order";
import type { Types } from "../../../api/models";
import MemberOrder from "./MemberOrder.vue";
const { mode, collection, activeGroup, profile, nodes, label, sourceName } =
  defineProps<{
    mode: "batch" | "add";
    collection: Types["Collection"] | undefined;
    activeGroup: Types["Group"] | undefined;
    profile: Types["Profile"];
    nodes: Types["PreviewNode"][];
    label: (m: Types["Input"]) => string;
    sourceName: (id: string) => string | undefined;
    ruleCount: number;
  }>();
const emit = defineEmits<{ close: []; insert: [inputs: Types["Input"][]] }>();
const batch = computed(() => mode === "batch");
const dialer = computed(() => activeGroup?.kind === "dialer");
const targets = computed(() => groupTargets(profile.groups));
const filter = ref("");
const filtered = computed(() =>
  picker.value
    .map((section) => ({
      ...section,
      children: section.children.filter((x) =>
        x.label.toLowerCase().includes(filter.value.trim().toLowerCase()),
      ),
    }))
    .filter((x) => x.children.length),
);
const picked = ref<Types["Input"][]>([]);
const selectedKeys = computed({
  get: () => picked.value.map(inputKey),
  set: (keys: string[]) => {
    const options = new Map(
      picker.value
        .flatMap((section) => section.children)
        .map((option) => [option.value, option.input]),
    );
    picked.value = keys.map((key) => options.get(key)!);
  },
});
const picker = computed(() => {
  const current = batch.value
    ? []
    : (collection?.inputs ?? activeGroup?.members ?? []);
  const sections: {
    type: "group";
    label: string;
    key: string;
    children: { label: string; value: string; input: Types["Input"] }[];
  }[] = [];
  function group(title: string, list: Types["Input"][]) {
    const children = list
      .filter((m) => !current.some((x) => inputKey(x) === inputKey(m)))
      .map((m) => ({
        label:
          label(m) + (m.kind === "node" ? " · " + sourceName(m.sourceId!) : ""),
        value: inputKey(m),
        input: m,
      }));
    if (children.length)
      sections.push({ type: "group", label: title, key: title, children });
  }
  if (collection) {
    group(
      "订阅源",
      profile.sourceIds.map((id) => refTo("source", id)),
    );
  }
  group(
    "节点集合",
    profile.collections
      .filter(
        (x) =>
          x.id !== collection?.id &&
          (batch.value || !dialer.value || !x.isDialer),
      )
      .map((x) => refTo("collection", x.id)),
  );
  if (collection)
    group(
      "精确节点",
      nodes.map((n) => ({
        kind: "node",
        nodeId: n.nodeId,
        sourceId: n.sourceId,
      })),
    );
  else if (batch.value || !dialer.value) {
    group(
      "代理组",
      targets.value
        .filter(
          (t) =>
            t.value.kind === "group" &&
            (batch.value || t.value.id !== activeGroup?.id),
        )
        .map((t) => t.value),
    );
    group(
      "内置",
      targets.value
        .filter((t) => t.value.kind === "builtin")
        .map((t) => t.value),
    );
  }
  return sections;
});
</script>
<template>
  <n-modal
    show
    preset="card"
    style="width: min(860px, 94vw)"
    :title="
      batch ? '为所有规则碎片创建代理组' : collection ? '添加来源' : '添加成员'
    "
    @close="emit('close')"
    @mask-click="emit('close')"
    @esc="emit('close')"
  >
    <p v-if="batch">将创建 {{ ruleCount }} 个代理组，使用相同的初始成员。</p>
    <div class="pick-layout">
      <section>
        <n-input v-model:value="filter" clearable placeholder="搜索名称" />
        <n-checkbox-group v-model:value="selectedKeys" class="member-picker">
          <div v-for="part in filtered" :key="part.key">
            <h4>{{ part.label }}</h4>
            <n-checkbox
              v-for="item in part.children"
              :key="item.value"
              :value="item.value"
              :label="item.label"
            />
          </div>
          <p v-if="!filtered.length">没有可选项</p>
        </n-checkbox-group>
      </section>
      <section class="picked">
        <h4>已选顺序 · {{ picked.length }}</h4>
        <MemberOrder v-model:items="picked" :label="label" />
        <n-empty v-if="!picked.length" description="暂未选择" />
      </section>
    </div>
    <template #footer
      ><div style="display: flex; justify-content: flex-end; gap: 12px">
        <n-button @click="emit('close')">取消</n-button
        ><n-button
          type="primary"
          :disabled="!picked.length"
          @click="emit('insert', picked)"
          >{{ batch ? "创建并关联" : "添加" }}</n-button
        >
      </div></template
    >
  </n-modal>
</template>
