<script setup lang="ts">
import RefreshHeader from "../../components/RefreshHeader.vue";
import type { Named } from "../../api/models";
import { ref } from "vue";
import { NButton, NDatePicker, NTag } from "naive-ui";
import HistoryList from "../../components/HistoryList.vue";
import AppSelect from "../../components/AppSelect.vue";
import { useStore } from "../../stores/store";
import { dateText } from "../../utils/dateText";
const s = useStore(),
  taskPath = ref(""),
  taskVersion = ref(0);
const filter = ref(""),
  stage = ref(""),
  since = ref<number | null>(null);
const items = ref<Named[]>([]);
async function load() {
  filterTasks();
  items.value = await s.api("catalog/objects");
}
function filterTasks() {
  const query = new URLSearchParams();
  if (filter.value) query.set("id", filter.value);
  if (stage.value) query.set("stage", stage.value);
  if (since.value !== null)
    query.set("since", new Date(since.value).toISOString());
  taskPath.value = "tasks?" + query;
  taskVersion.value++;
}
</script>
<template>
  <RefreshHeader title="任务" :load="load" />
  <form class="row task-filter" @submit.prevent="filterTasks">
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
    <!-- @vue-generic {import("../../api/models").Types["TaskLog"]} -->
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
<style scoped>
.task-notice {
  display: block;
  overflow-wrap: anywhere;
}
.task-mirror {
  display: block;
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
  .task-filter > .select-field {
    flex: 1 1 36%;
  }
  .task-filter > label {
    flex: 1 1 60%;
  }
}
</style>
