<script setup lang="ts">
import DisclosureItem from "../../../components/DisclosureItem.vue";
import IconButton from "../../../components/IconButton.vue";
import {
  NButton,
  NInput,
  NCheckbox,
  NCollapse,
  NSpin,
  NEmpty,
  NAlert,
} from "naive-ui";
import { useConfirm } from "../../../composables/useConfirm";
import OrderButtons from "../OrderButtons.vue";
import { ref, computed, defineAsyncComponent, watch } from "vue";
import { Plus, Trash2, GripVertical, Layers, Search } from "lucide-vue-next";

import { useStore } from "../../../stores/store";
import type { Types } from "../../../api/models";
import { move, bindRule, inputKey, refTo } from "../order";
import {
  createCollections,
  createGroups,
  missingSources,
  unboundRules,
} from "../profileSetup";
import TransitChoice from "./TransitChoice.vue";
import MemberOrder from "./MemberOrder.vue";
import SortList from "../../../components/SortList.vue";
import AppSelect from "../../../components/AppSelect.vue";
import MemberPicker from "./MemberPicker.vue";
import { useNodePreview } from "./useNodePreview";
const GroupOptions = defineAsyncComponent(() => import("./GroupOptions.vue"));
const confirmAction = useConfirm();
const s = useStore();
const props = defineProps<{ section: string }>();
const p = defineModel<Types["Profile"]>({ required: true });
const isCollection = computed(() => props.section === "节点集合");
const groups = computed(() => p.value.groups);
const dialer = computed(() => g.value?.kind === "dialer");
const rows = computed<(Types["Collection"] | Types["Group"])[]>(() =>
  isCollection.value ? p.value.collections : groups.value,
);
const selected = ref<Record<string, string>>({});
const active = computed(
  () =>
    rows.value.find((x) => x.id === selected.value[props.section]) ??
    rows.value[0],
);
const c = computed(() =>
  active.value && "inputs" in active.value ? active.value : undefined,
);
const g = computed(() =>
  active.value && "members" in active.value ? active.value : undefined,
);
const strategies = [
  { label: "手动选择 · select", value: "select" },
  { label: "延迟测试 · url-test", value: "url-test" },
  { label: "故障转移 · fallback", value: "fallback" },
  { label: "负载均衡 · load-balance", value: "load-balance" },
];
const {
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
} = useNodePreview(p, c, g);

function label(m: Types["Input"]) {
  if (m.kind === "node")
    return (
      byId.value.get(m.nodeId!)?.name || "精确节点 · " + m.nodeId?.slice(0, 8)
    );
  if (m.kind === "builtin") return m.name || "";
  return (
    [...s.sources, ...p.value.collections, ...p.value.groups].find(
      (x) => x.id === m.id,
    )?.name || "引用已失效"
  );
}

async function removeGroup(i: number) {
  const doc = p.value,
    id = doc.groups[i].id;
  if (
    doc.groups.some((g) =>
      g.members.some((m) => m.kind === "group" && m.id === id),
    )
  ) {
    s.error = "请先移除其他组对该组的引用";
    return;
  }
  if (doc.collections.some((c) => c.dialerGroupId === id)) {
    s.error = "请先更改落地集合的中转组";
    return;
  }
  const keep = doc.ruleBindings.filter((b) => b.target.id !== id);
  if (
    !(await confirmAction(
      keep.length !== doc.ruleBindings.length
        ? "移除该组并解除关联规则？"
        : "确认移除该组？",
    ))
  )
    return;
  doc.ruleBindings = keep;
  doc.groups.splice(i, 1);
}

function assign(id: string, group: Types["Input"]) {
  const existing = p.value.ruleBindings.find((b) => b.rulesetId === id);
  if (existing && inputKey(existing.target) === inputKey(group)) {
    p.value.ruleBindings = p.value.ruleBindings.filter((x) => x !== existing);
    return;
  }
  if (!existing) bind(id);
  p.value.ruleBindings.find((b) => b.rulesetId === id)!.target = group;
}

function bind(id: string) {
  bindRule(p.value.ruleBindings, s.rules, id);
}
function add() {
  const id = crypto.randomUUID();
  if (isCollection.value)
    p.value.collections.push({ id, name: "", inputs: [], isDialer: false });
  else
    p.value.groups.push({
      id,
      name: "",
      kind: "normal",
      strategy: "select",
      members: [],
    });
  selected.value[props.section] = id;
}
async function remove() {
  const item = active.value;
  if (!item) return;
  if (
    c.value &&
    (p.value.groups.some((x) => x.members.some((m) => m.id === item.id)) ||
      p.value.collections.some((x) => x.inputs.some((i) => i.id === item.id)))
  ) {
    s.error = "请先解除对该集合的引用";
    return;
  }
  if (c.value) {
    if (await confirmAction("移除" + (item.name || props.section) + "？"))
      p.value.collections.splice(p.value.collections.indexOf(c.value), 1);
  } else await removeGroup(p.value.groups.findIndex((x) => x.id === item.id));
}
const sidebar = ref<HTMLElement>();
watch(
  () => rows.value.indexOf(active.value),
  () => {
    const list = sidebar.value?.querySelector(".sort");
    const row = list?.querySelector("[aria-current]");
    if (!list || !row) return;
    const bounds = list.getBoundingClientRect();
    const item = row.getBoundingClientRect();
    if (item.top < bounds.top) list.scrollTop += item.top - bounds.top;
    else if (item.bottom > bounds.bottom)
      list.scrollTop += item.bottom - bounds.bottom;
  },
  { flush: "post" },
);
function reorder(from: number, to: number) {
  selected.value[props.section] = active.value.id;
  move(p.value.groups, from, to - from);
}
const sources = computed(() => missingSources(p.value, s.sources));
const rules = computed(() => unboundRules(p.value, s.rules));
const modal = ref<"batch" | "add">();
function showPicker(mode: "batch" | "add") {
  modal.value = mode;
}
function batchCreate() {
  if (!isCollection.value) return showPicker("batch");
  const at = p.value.collections.length;
  createCollections(p.value, sources.value);
  selected.value[props.section] = p.value.collections[at].id;
}
const transit = computed(() =>
  groups.value
    .filter((x) => x.kind === "dialer")
    .map((x) => ({ label: x.name || "未命名中转组", value: x.id })),
);
function landing(m: Types["Input"]) {
  return m.kind === "collection"
    ? p.value.collections.find((x) => x.id === m.id && x.isDialer)
    : undefined;
}
const roleIssue = computed(() => {
  const doc = p.value;
  if (c.value) {
    const group = doc.groups.find(
      (x) => x.kind === "dialer" && x.members.some((m) => m.id === c.value!.id),
    );
    if (group) return "已用作「" + group.name + "」的中转节点";
  }
  if (!g.value) return "";
  const id = g.value.id;
  if (dialer.value) {
    const used = doc.collections.find((x) => x.dialerGroupId === id);
    if (used) return "落地集合「" + used.name + "」正在使用此组";
  } else {
    if (
      doc.groups.some((x) =>
        x.members.some((m) => m.kind === "group" && m.id === id),
      )
    )
      return "请先解除其他组对此组的引用";
    if (doc.ruleBindings.some((b) => b.target.id === id))
      return "请先解除此组的规则关联";
    if (g.value.members.some((m) => m.kind !== "collection" || landing(m)))
      return "中转组只能包含普通节点集合";
  }
  return "";
});
function insert(inputs: Types["Input"][]) {
  if (modal.value === "batch") {
    const at = groups.value.length;
    createGroups(p.value, s.rules, inputs);
    selected.value[props.section] = groups.value[at].id;
  } else (c.value?.inputs ?? g.value!.members).push(...inputs);
  modal.value = undefined;
}
</script>
<template>
  <div class="workspace">
    <div ref="sidebar" class="object-list">
      <div class="object-heading">
        <h2>{{ section }}</h2>
        <IconButton :label="'新建' + section" @click="add">
          <Plus />
        </IconButton>
      </div>
      <n-button
        type="primary"
        ghost
        class="batch-create"
        :disabled="isCollection ? !sources.length : !rules.length"
        @click="batchCreate"
      >
        <Plus />{{
          isCollection ? "为所有订阅源创建节点集合" : "为所有规则碎片创建代理组"
        }}
      </n-button>
      <SortList :items="rows" :reorder="isCollection ? undefined : reorder">
        <button
          v-for="r in rows"
          :key="r.id"
          :aria-current="r.id === active?.id ? 'true' : undefined"
          @click="selected[section] = r.id"
        >
          <Layers v-if="isCollection" /><GripVertical v-else class="drag" />
          <span>{{ r.name || "未命名" }}</span>
          <small
            v-if="'inputs' in r ? r.isDialer : r.kind === 'dialer'"
            class="role-tag"
            >{{ isCollection ? "落地" : "中转" }}</small
          >
          <small v-if="'inputs' in r">{{
            preview?.matches[r.id]?.length ?? "—"
          }}</small>
        </button>
      </SortList>
    </div>
    <section v-if="active" :key="active.id" class="object-panel">
      <div class="object-fields">
        <label
          >{{ c ? "集合名称" : "组名"
          }}<n-input v-model:value="active.name" placeholder="输入名称"
        /></label>
        <AppSelect
          v-if="g"
          v-model="g.strategy"
          label="策略"
          :options="strategies"
        />
        <div class="icon-tools">
          <OrderButtons
            v-if="g && groups.length > 1"
            label="组"
            :index="groups.indexOf(g)"
            :last="groups.length - 1"
            @reorder="reorder"
          />
          <IconButton :label="'移除' + section" class="remove" @click="remove">
            <Trash2 />
          </IconButton>
        </div>
      </div>
      <div class="row role-settings">
        <n-checkbox
          v-if="c"
          v-model:checked="c.isDialer"
          :disabled="!!roleIssue"
          @update:checked="c.dialerGroupId = null"
          >落地集合（Dialer）</n-checkbox
        >
        <n-checkbox
          v-if="g"
          :checked="dialer"
          :disabled="!!roleIssue"
          @update:checked="(v) => (g!.kind = v ? 'dialer' : 'normal')"
          >中转组</n-checkbox
        >
        <small v-if="roleIssue">{{ roleIssue }}</small>
        <TransitChoice
          v-else-if="c?.isDialer"
          v-model="c.dialerGroupId"
          :options="transit"
        />
      </div>
      <div class="result-heading">
        <h3>{{ c ? "节点来源" : "组成员" }}</h3>
        <n-button
          type="primary"
          ghost
          class="add-member"
          @click="showPicker('add')"
        >
          <Plus />{{ c ? "添加来源" : "添加成员" }}
        </n-button>
      </div>
      <MemberOrder v-if="c" v-model:items="c.inputs" :label="label" />
      <MemberOrder
        v-else-if="g"
        v-slot="{ member }"
        v-model:items="g.members"
        :label="label"
      >
        <TransitChoice
          v-if="landing(member)"
          :model-value="landing(member)?.dialerGroupId"
          :options="transit"
          @update:model-value="(id) => (landing(member)!.dialerGroupId = id)"
        />
      </MemberOrder>
      <n-collapse
        v-if="c"
        :default-expanded-names="
          c.include || c.exclude || c.protocols?.length ? ['filters'] : []
        "
      >
        <DisclosureItem name="filters" title="筛选条件">
          <div class="row">
            <label>包含正则<n-input v-model:value="c.include" /></label
            ><label>排除正则<n-input v-model:value="c.exclude" /></label>
            <label
              >协议过滤<n-input
                placeholder="ss, vless"
                :value="c.protocols?.join(', ')"
                @change="
                  c.protocols = $event
                    .split(',')
                    .map((x) => x.trim())
                    .filter(Boolean)
                "
            /></label>
          </div> </DisclosureItem
      ></n-collapse>
      <n-alert v-if="failure || issue" type="error">{{
        failure || issue
      }}</n-alert>
      <n-alert v-if="preview?.unavailableSources.length" type="warning">
        暂无快照，未计入预览 ·
        {{ preview.unavailableSources.map(sourceName).join("、") }}
      </n-alert>
      <template v-if="c">
        <div class="result-heading">
          <h3>
            匹配节点
            <small>{{
              loading
                ? "…"
                : query.trim()
                  ? visible.length + " / " + results.length
                  : results.length
            }}</small>
          </h3>
          <n-input
            v-model:value="query"
            class="node-search"
            size="small"
            clearable
            :input-props="{ 'aria-label': '搜索节点' }"
            placeholder="搜索节点"
            ><template #prefix><Search /></template
          ></n-input>
        </div>
        <n-spin v-if="loading" size="small" /><n-empty
          v-else-if="!visible.length"
          description="没有匹配的节点"
        />
        <div class="result-list">
          <div v-for="n in visible" :key="n.nodeId" class="matched-node">
            <b>{{ n.name }}</b><small>{{ n.type }}</small
            ><span>{{ sourceName(n.sourceId) }}</span>
          </div>
        </div>
      </template>
      <template v-if="g">
        <n-collapse v-if="g.strategy !== 'select' || !dialer">
          <DisclosureItem
            v-if="g.strategy !== 'select'"
            title="策略参数"
            name="strategy"
          >
            <GroupOptions v-model="g.extraYaml" :strategy="g.strategy" />
          </DisclosureItem>
          <DisclosureItem v-if="!dialer" title="关联规则" name="rules">
            <div class="row">
              <n-checkbox
                v-for="r in s.rules"
                :key="r.id"
                :checked="
                  p.ruleBindings.some(
                    (b) => b.rulesetId === r.id && b.target.id === g?.id,
                  )
                "
                @update:checked="assign(r.id, refTo('group', g.id))"
                >{{ r.name }}</n-checkbox
              >
            </div>
          </DisclosureItem></n-collapse
        >
      </template>
    </section>
    <div v-else class="blank-object">
      <n-empty :description="'暂无' + section" />
    </div>
    <MemberPicker
      v-if="modal"
      :mode="modal"
      :collection="c"
      :active-group="g"
      :profile="p"
      :nodes
      :label
      :source-name="sourceName"
      :rule-count="rules.length"
      @close="modal = undefined"
      @insert="insert"
    />
  </div>
</template>
