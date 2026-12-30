<script setup lang="ts">
import { computed, ref } from "vue";
import {
  NAlert,
  NButton,
  NCheckbox,
  NCheckboxGroup,
  NEmpty,
  NInput,
  NModal,
  NSelect,
  useMessage,
} from "naive-ui";
import { Search } from "lucide-vue-next";
import { useStore } from "../../stores/store";
import type { Types } from "../../api/models";
import { blank, outletOptions, ruleFormats } from "./resourceInput";
import {
  currentValue,
  planLabel,
  previewEdit,
  type RemoteRow,
  type EditField,
} from "./remoteEdit";
import { mirrorWarning } from "./mirror";
import ScheduleFields from "./ScheduleFields.vue";
import ZoneSelect from "./ZoneSelect.vue";

const props = defineProps<{ source: boolean; rows: RemoteRow[] }>();
const emit = defineEmits<{
  close: [];
  saved: [tasks: Record<string, string>];
}>();
const s = useStore();
const message = useMessage();
const saving = computed(() => s.busy("edit-remote"));
const query = ref("");
const selected = ref<string[]>([]);
const search = computed(() =>
  props.rows.filter((r) =>
    r.name.toLowerCase().includes(query.value.trim().toLowerCase()),
  ),
);
const selectedSet = computed(() => new Set(selected.value));
const rows = computed(() =>
  props.rows.filter((r) => selectedSet.value.has(r.id)),
);
const checked = computed(
  () => search.value.filter((r) => selectedSet.value.has(r.id)).length,
);
function selectAll(on: boolean) {
  const ids = new Set(selected.value);
  for (const row of search.value) {
    if (on) ids.add(row.id);
    else ids.delete(row.id);
  }
  selected.value = [...ids];
}

const labels = {
  agentId: "拉取出口",
  mirrorId: "镜像加速",
  format: "规则格式",
  cron: "更新计划",
  zone: "时区",
  userAgent: "User-Agent",
  enabled: "启用状态",
};
const fields = computed(() =>
  (Object.keys(labels) as EditField[]).filter((key) => {
    if (key === "mirrorId") return !props.source && s.mirrors.length;
    if (key === "format") return !props.source;
    return true;
  }),
);
const common = computed(() => {
  const values: Partial<Record<EditField, string>> = {};
  for (const key of fields.value) {
    const distinct = new Set(rows.value.map((r) => currentValue(r, key)));
    if (distinct.size === 1) values[key] = [...distinct][0];
  }
  return values;
});
const options = computed(() => ({
  agentId: outletOptions(s.agents, common.value.agentId),
  mirrorId: [
    { label: "清除镜像", value: "" },
    ...s.mirrors.map((m) => ({ label: m.name, value: m.id })),
  ],
  format: ruleFormats,
  enabled: [
    { label: "启用", value: "true" },
    { label: "禁用", value: "false" },
  ],
}));
function summary(key: EditField) {
  const value = common.value[key];
  if (!rows.value.length) return "";
  if (value === undefined) return "多个值";
  if (key === "cron") return planLabel(value);
  if (key === "userAgent") return value || "默认";
  if (key === "zone") return value;
  if (key === "mirrorId" && !value) return "不使用镜像";
  return options.value[key].find((o) => o.value === value)?.label;
}

const edits = ref<Partial<Record<EditField, string | null>>>({});
const plan = ref(blank());
function toggle(key: EditField, on: boolean) {
  if (!on) {
    delete edits.value[key];
    return;
  }
  const value = common.value[key];
  edits.value[key] = value ?? null;
  if (key === "cron") plan.value.cron = value;
}
const patch = computed<Types["RemotePatch"]>(() => {
  const { enabled, cron, userAgent, ...other } = edits.value;
  return {
    source: props.source,
    ids: selected.value,
    ...other,
    enabled: enabled ? enabled === "true" : undefined,
    userAgent: userAgent?.trim(),
    cron:
      cron === undefined || plan.value.cron === undefined
        ? undefined
        : (plan.value.cron ?? ""),
  };
});
const incomplete = computed(() =>
  fields.value.some(
    (key) => edits.value[key] !== undefined && patch.value[key] == null,
  ),
);
const effect = computed(() => previewEdit(rows.value, patch.value, s.mirrors));
const mirror = computed(() =>
  s.mirrors.find((m) => m.id === edits.value.mirrorId),
);
async function save() {
  const result = await s.api("resources/remote", patch.value, "PATCH");
  await s.loadResources(props.source, result.changed);
  message.success(`已修改 ${result.changed.length} 项`);
  emit("saved", result.tasks);
}
</script>

<template>
  <n-modal
    show
    preset="card"
    class="batch-edit"
    style="width: min(900px, 96vw)"
    :title="'批量编辑' + (source ? '订阅源' : '规则碎片')"
    :closable="!saving"
    :mask-closable="!saving"
    :close-on-esc="!saving"
    @update:show="emit('close')"
  >
    <div class="batch-layout" :inert="saving">
      <div class="targets">
        <n-input v-model:value="query" placeholder="搜索名称" clearable
          ><template #prefix><Search :size="16" /></template
        ></n-input>
        <div class="row spread">
          <n-checkbox
            :checked="!!checked && checked === search.length"
            :indeterminate="!!checked && checked < search.length"
            :disabled="!search.length"
            @update:checked="selectAll"
            >{{ query.trim() ? "全选搜索结果" : "全选" }}</n-checkbox
          >
          <small class="muted"
            >已选 {{ rows.length }} / {{ props.rows.length }}</small
          >
        </div>
        <n-empty v-if="!search.length" description="没有匹配的结果" />
        <n-checkbox-group v-model:value="selected" class="target-list">
          <div v-for="row in search" :key="row.id" class="row spread">
            <n-checkbox :value="row.id" :label="row.name" />
            <small v-if="!row.settings.enabled" class="muted">已禁用</small>
          </div>
        </n-checkbox-group>
      </div>
      <div class="changes">
        <div v-for="key in fields" :key="key" class="change">
          <div class="row spread">
            <n-checkbox
              :checked="edits[key] !== undefined"
              :disabled="!rows.length"
              @update:checked="toggle(key, $event)"
              >{{ labels[key] }}</n-checkbox
            >
            <span v-if="edits[key] === undefined" class="muted">{{
              summary(key)
            }}</span>
          </div>
          <template v-if="edits[key] !== undefined">
            <ScheduleFields v-if="key === 'cron'" v-model="plan" batch />
            <ZoneSelect
              v-else-if="key === 'zone'"
              :model-value="edits.zone ?? undefined"
              @update:model-value="edits.zone = $event"
            />
            <div v-else-if="key === 'userAgent'" class="ua-edit">
              <n-input
                v-model:value="edits.userAgent"
                aria-label="User-Agent"
                :placeholder="edits.userAgent === null ? '请输入' : '默认'"
              />
              <n-button @click="edits.userAgent = ''">使用默认值</n-button>
            </div>
            <n-select
              v-else
              :aria-label="labels[key]"
              :options="options[key]"
              :value="edits[key]"
              @update:value="edits[key] = $event"
            />
            <template v-if="key === 'mirrorId' && mirror">
              <small class="muted">{{ mirrorWarning }}</small>
              <details v-if="effect.unmatched.length">
                <summary>
                  {{ effect.unmatched.length }} 项不匹配，保留原镜像
                </summary>
                <p>{{ effect.unmatched.map((r) => r.name).join("、") }}</p>
              </details>
            </template>
            <n-alert v-if="key === 'enabled' && effect.disabled" type="warning"
              >禁用后，引用这些资源的旧成品将停止分发。</n-alert
            >
          </template>
        </div>
        <n-alert v-if="s.error" type="error">{{ s.error }}</n-alert>
      </div>
    </div>
    <template #footer>
      <div class="row spread edit-footer">
        <span
          >修改 {{ effect.changed }} 项 · 重新拉取 {{ effect.refresh }} 项</span
        >
        <div class="row">
          <n-button :disabled="saving" @click="emit('close')">取消</n-button>
          <n-button
            type="primary"
            :disabled="!effect.changed || incomplete"
            :loading="saving"
            @click="s.run(save, '', 'edit-remote')"
            >应用修改</n-button
          >
        </div>
      </div>
    </template>
  </n-modal>
</template>

<style scoped>
.batch-layout {
  display: grid;
  grid-template-columns: minmax(0, 2fr) minmax(0, 3fr);
  gap: 24px;
  height: min(60dvh, 510px);
}
.targets,
.changes {
  min-height: 0;
  min-width: 0;
}
.targets {
  display: flex;
  flex-direction: column;
  gap: 12px;
}
.target-list,
.changes {
  overflow: auto;
  scrollbar-width: thin;
}
.target-list > .row {
  padding: 10px 0;
  border-top: 1px solid var(--line);
}
.changes {
  container-type: inline-size;
  overflow-anchor: none;
  scrollbar-gutter: stable;
  padding: 0 8px 0 22px;
  border-left: 1px solid var(--line);
}
.change {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 10px;
  padding: 8px 0;
}
.change + .change {
  border-top: 1px solid var(--line);
}
.change:first-child {
  padding-top: 4px;
}
.change span.muted {
  font-size: 13px;
  overflow-wrap: anywhere;
}
.ua-edit {
  display: flex;
  gap: 8px;
}
.edit-footer > .row {
  margin-left: auto;
}
summary {
  cursor: pointer;
  color: var(--accent);
  font-size: 13px;
}
@media (max-width: 700px) {
  .batch-layout {
    display: block;
    height: auto;
    max-height: 60dvh;
    overflow: auto;
  }
  .target-list {
    max-height: 22dvh;
  }
  .changes {
    padding: 12px 0 0;
    margin-top: 12px;
    border: 0;
    border-top: 1px solid var(--line);
    overflow: visible;
    scrollbar-gutter: auto;
  }
}
</style>
