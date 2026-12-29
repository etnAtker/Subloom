<script setup lang="ts">
import { NButton, NDatePicker, NTag, NInput, NInputNumber } from "naive-ui";
import {
  RefreshCw,
  Layers,
  Network,
  SlidersHorizontal,
  CircleCheck,
  CircleAlert,
} from "lucide-vue-next";
import { useConfirm } from "./useConfirm";
import MirrorManager from "./MirrorManager.vue";
import HistoryList from "./HistoryList.vue";
import AppSelect from "./AppSelect.vue";
import { ref, onMounted, computed } from "vue";
import { useStore, dateText, type Types } from "./store";
const props = defineProps<{ tab: string }>();
defineEmits<{ navigate: [page: string] }>();
const confirmAction = useConfirm();
const s = useStore(),
  policy = ref<Types["Retention"]>(),
  taskPath = ref(""),
  taskVersion = ref(0);
const agentName = ref(""),
  token = ref(""),
  result = ref(""),
  filter = ref(""),
  stage = ref(""),
  since = ref<number | null>(null);
const items = computed(() => [...s.sources, ...s.rules, ...s.profiles]);
const trouble = computed(() =>
  s.states.filter(
    (x) =>
      x.settings?.error ||
      (x.settings?.nextFetchAt &&
        Date.parse(x.settings.nextFetchAt + "Z") < Date.now()),
  ),
);
const labels = {
  revisions: "发布版本",
  builds: "成功成品",
  sources: "来源快照",
  rulesets: "规则快照",
  days: "日志天数",
};
async function load() {
  await s.refresh();
  if (props.tab === "系统") policy.value = await s.api("maintenance/retention");
  if (props.tab === "任务") {
    const query = new URLSearchParams();
    if (filter.value) query.set("id", filter.value);
    if (stage.value) query.set("stage", stage.value);
    if (since.value !== null)
      query.set("since", new Date(since.value).toISOString());
    taskPath.value = "tasks?" + query;
    taskVersion.value++;
  }
}
onMounted(() => s.run(load, "", "system-load"));
async function manage(id: string, action: string) {
  if (
    ["rotate", "disable"].includes(action) &&
    !(await confirmAction("该出口会断开，已分配的任务不会回退直连。继续？"))
  )
    return;
  const response = await s.api(
    "agents" + (id ? "/" + id + "/" + action : ""),
    id ? {} : { name: agentName.value },
  );
  token.value = response.token || "";
  agentName.value = "";
  await s.refresh();
}
async function maintenance(action: string) {
  if (
    action === "cleanup" &&
    !(await confirmAction("永久清理超过保留期限的历史数据？"))
  )
    return;
  const data = await s.api(
    "maintenance/" + action,
    action === "retention" ? policy.value : {},
    action === "retention" ? "PUT" : "POST",
  );
  result.value =
    action === "cleanup"
      ? "已清理 " + data + " 条记录"
      : action === "backup"
        ? "已备份至数据目录 backups/" + data
        : "设置已保存";
}
</script>
<template>
  <div class="row spread">
    <h1>{{ tab }}</h1>
    <n-button
      size="small"
      secondary
      :loading="s.busy('system-load')"
      @click="s.run(load, '', 'system-load')"
    >
      <RefreshCw />刷新状态
    </n-button>
  </div>
  <template v-if="tab === '概览'">
    <div class="summary-grid">
      <n-button
        v-for="item in [
          { title: '配置', count: s.profiles.length, icon: SlidersHorizontal },
          { title: '订阅源', count: s.sources.length, icon: Network },
          { title: '规则碎片', count: s.rules.length, icon: Layers },
        ]"
        :key="item.title"
        @click="$emit('navigate', item.title)"
      >
        <component :is="item.icon" aria-hidden="true" /><span>{{
          item.title
        }}</span
        ><b>{{ item.count }}</b></n-button
      >
    </div>
    <section class="card trouble-list">
      <h2>需要处理</h2>
      <p
        v-if="
          !trouble.length &&
          !s.agents.some((a) => a.enabled && !a.online) &&
          !s.profiles.some((p) => p.error)
        "
      >
        <CircleCheck />暂无异常
      </p>
      <p v-for="r in trouble" :key="r.id">
        <CircleAlert /> {{ items.find((x) => x.id === r.id)?.name }} ·
        {{ r.settings?.error || "已过更新时间" }}
      </p>
      <p
        v-for="a in s.agents.filter((a) => a.enabled && !a.online)"
        :key="a.id"
      >
        <CircleAlert /> {{ a.name }} · 出口离线
      </p>
      <p v-for="p in s.profiles.filter((x) => x.error)" :key="p.id!">
        <CircleAlert /> {{ p.name }} · {{ p.error }}
      </p>
    </section></template
  >
  <template v-else-if="tab === '任务'">
    <form
      class="row task-filter"
      @submit.prevent="s.run(load, '', 'system-load')"
    >
      <AppSelect
        v-model="filter"
        label="对象"
        :options="[
          { value: '', label: '全部' },
          ...items.map((x) => ({ value: x.id!, label: x.name! })),
        ]"
      />
      <AppSelect
        v-model="stage"
        label="阶段"
        :options="[
          { value: '', label: '全部' },
          '拉取',
          '解析',
          '快照',
          '未变化',
          '构建',
        ]"
      />
      <label
        >起始时间<n-date-picker
          v-model:value="since"
          type="datetime"
          clearable /></label
      ><n-button attr-type="submit" type="primary">筛选</n-button>
    </form>
    <section class="card record-list">
      <!-- @vue-generic {Types["TaskLog"]} -->
      <HistoryList
        v-if="taskPath"
        :key="taskVersion"
        v-slot="{ item: t }"
        :path="taskPath"
        empty="暂无记录"
      >
        <article class="task-entry">
          <b>{{
            items.find((x) => x.id === t.resourceId)?.name || "其他资源"
          }}</b>
          <span class="muted"
            >{{ t.trigger }} · {{ t.stage
            }}<small v-if="t.mirrorName" class="task-mirror"
              >镜像 · {{ t.mirrorName }}</small
            ><small v-if="t.notice" class="task-notice">{{
              t.notice
            }}</small></span
          >
          <n-tag
            size="small"
            :bordered="false"
            :type="t.error ? 'error' : 'success'"
            >{{ t.error || "成功" }}</n-tag
          >
          <time>{{ dateText(t.started) }}</time>
        </article></HistoryList
      >
    </section>
  </template>
  <template v-else>
    <section class="card">
      <h2>订阅拉取出口</h2>
      <form class="row" @submit.prevent="s.run(() => manage('', ''))">
        <label
          >名称<n-input
            v-model:value.trim="agentName"
            :input-props="{ required: true }" /></label
        ><n-button attr-type="submit" type="primary">创建 Agent</n-button>
      </form>
      <label v-if="token"
        >Agent Token 仅显示本次<n-input
          readonly
          :value="token"
          @focus="($event.target as HTMLInputElement).select()"
      /></label>
      <article v-for="a in s.agents" :key="a.id" class="agent-entry">
        <div class="record-heading">
          <b>{{ a.name }}</b>
          <n-tag
            size="small"
            :type="!a.enabled ? 'default' : a.online ? 'success' : 'warning'"
            >{{
              !a.enabled
                ? "已禁用"
                : a.online
                  ? "在线 · " + a.latency + " ms"
                  : "离线"
            }}</n-tag
          >
          <span class="muted">{{ a.version }}</span>
        </div>
        <div class="row-actions">
          <n-button
            secondary
            size="small"
            :disabled="!a.online"
            @click="s.run(() => manage(a.id, 'ping'), '连接正常')"
          >
            测试连接
          </n-button>
          <n-button
            size="small"
            quaternary
            @click="s.run(() => manage(a.id, 'rotate'))"
            >轮换凭据</n-button
          >
          <n-button
            size="small"
            quaternary
            :type="a.enabled ? 'error' : 'primary'"
            @click="s.run(() => manage(a.id, a.enabled ? 'disable' : 'enable'))"
          >
            {{ a.enabled ? "禁用" : "启用" }}
          </n-button>
        </div>
      </article>
    </section>
    <MirrorManager />
    <form
      v-if="policy"
      class="card"
      @submit.prevent="s.run(() => maintenance('retention'))"
    >
      <div class="row spread">
        <h2>数据保留</h2>
        <small>0 表示永久保留</small>
      </div>
      <div class="policy-fields">
        <label v-for="(label, k) in labels" :key="k"
          >{{ label
          }}<n-input-number
            :value="Number(policy[k])"
            :min="0"
            :precision="0"
            @update:value="
              (value) => {
                if (value !== null) policy![k] = value;
              }
            "
        /></label>
      </div>
      <div class="row">
        <n-button attr-type="submit" type="primary">保存设置</n-button
        ><n-button @click="s.run(() => maintenance('backup'))">
          备份数据库
        </n-button>
        <n-button
          type="error"
          secondary
          @click="s.run(() => maintenance('cleanup'))"
        >
          立即清理
        </n-button>
      </div>
      <p v-if="result">{{ result }}</p>
    </form></template
  >
</template>
<style scoped>
.task-notice {
  display: block;
  overflow-wrap: anywhere;
}
.task-mirror {
  display: block;
  color: var(--accent);
}
.policy-fields {
  display: grid;
  gap: 12px;
  grid-template-columns: repeat(auto-fit, minmax(min(150px, 100%), 1fr));
}
.summary-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 16px;
}
.summary-grid .n-button {
  height: auto;
  padding: 20px;
  border-radius: 12px;
  background: var(--surface);
}
.summary-grid :deep(.n-button__content) {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 4px 8px;
  text-align: left;
  width: 100%;
  color: var(--muted);
}
.summary-grid svg {
  color: var(--accent);
}
.summary-grid b {
  grid-column: 1/-1;
  font-size: 28px;
  color: var(--ink);
  line-height: 1.25;
}
.trouble-list p,
.agent-entry {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.trouble-list p svg {
  width: 18px;
  color: var(--danger);
}
.trouble-list p svg.lucide-circle-check {
  color: var(--accent);
}
.task-entry {
  align-items: center;
  grid-template-columns:
    minmax(0, 1fr) minmax(128px, 20%) minmax(128px, 20%)
    auto;
}
.task-entry :deep(.n-tag__content) {
  white-space: normal;
  line-height: 1.6;
  overflow-wrap: anywhere;
}
.task-entry .n-tag {
  justify-self: start;
  max-width: 100%;
  white-space: normal;
  height: auto;
  min-height: 24px;
}
time {
  color: var(--muted);
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}
@media (max-width: 991px) {
  .task-entry {
    grid-template-columns: minmax(0, 1fr) auto;
  }
  .task-entry .n-tag {
    max-width: min(52vw, 320px);
    grid-area: 1/2;
    justify-self: end;
  }
  .task-entry time {
    justify-self: end;
  }
}
@media (max-width: 767px) {
  .summary-grid {
    gap: 8px;
  }
  .summary-grid .n-button {
    padding: 14px 10px;
  }
  .summary-grid svg {
    display: none;
  }
  .summary-grid b {
    font-size: 24px;
  }
  .task-filter > .select-field {
    flex: 1 1 36%;
  }
  .task-filter > label {
    flex: 1 1 60%;
  }
}
</style>
