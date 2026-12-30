<script setup lang="ts">
import { ref, computed, onMounted, watch } from "vue";
import {
  NAlert,
  NButton,
  NCheckbox,
  NDrawer,
  NDrawerContent,
  NEmpty,
  NInput,
  NSpin,
  NRadioButton,
  NRadioGroup,
  NTag,
} from "naive-ui";
import { Plus, Search, Link2 } from "lucide-vue-next";
import AppSelect from "../../components/AppSelect.vue";
import DistributionDrawer from "../distribution/DistributionDrawer.vue";
import SharePanel from "./SharePanel.vue";
import { useSharing, type Grant, type ShareItem } from "./useSharing";
import { useStore } from "../../stores/store";
import { dateText } from "../../utils/dateText";
const emit = defineEmits<{ open: [item: ShareItem] }>();
const s = useStore();
const rows = ref<Grant[]>([]),
  owned = ref<ShareItem[]>([]);
const mode = ref("out"),
  query = ref(""),
  person = ref(""),
  kind = ref(""),
  origin = ref("");
const incoming = computed(() => mode.value === "in");
const editing = ref(false),
  distribution = ref<Grant>();
const selected = ref<Grant[]>([]);
const { revoke, promote } = useSharing(load);
async function load() {
  const data = await s.api("sharing");
  rows.value = data.rows;
  owned.value = data.owned;
  selected.value = [];
  editing.value = false;
}
onMounted(() => s.run(load, "", "sharing-load"));
const current = computed(() =>
  rows.value.filter((row) => row.incoming === incoming.value),
);
const people = computed(() =>
  [...new Set(current.value.map((row) => row.person))].sort(),
);
const filtered = computed(() =>
  current.value.filter(
    (row) =>
      (!person.value || row.person === person.value) &&
      (!kind.value || kind.value === row.kind) &&
      (!origin.value || row.automatic === (origin.value === "自动授权")) &&
      row.name.toLowerCase().includes(query.value.trim().toLowerCase()),
  ),
);
watch(mode, () => {
  person.value = kind.value = origin.value = query.value = "";
});
watch(filtered, () => {
  selected.value = [];
});
function remove(items: Grant[]) {
  return revoke(
    items.map((x) => ({
      resourceId: x.id,
      userId: x.userId,
      created: x.created,
      automatic: x.automatic,
    })),
    items.length === 1
      ? "「" + items[0].name + "」对 " + items[0].person + " 的共享"
      : "所选 " + items.length + " 项共享",
  );
}
</script>
<template>
  <n-radio-group v-model:value="mode" aria-label="共享方向">
    <n-radio-button value="out">我共享的</n-radio-button>
    <n-radio-button value="in">共享给我的</n-radio-button>
  </n-radio-group>
  <div class="share-filter">
    <n-input
      v-model:value="query"
      clearable
      placeholder="搜索名称"
      :input-props="{ 'aria-label': '搜索名称' }"
      ><template #prefix><Search :size="16" /></template
    ></n-input>
    <AppSelect
      v-model="person"
      hide-label
      label="用户"
      :options="[
        { value: '', label: incoming ? '全部共享者' : '全部接收者' },
        ...people,
      ]"
    />
    <AppSelect
      v-model="kind"
      hide-label
      label="类型"
      :options="[
        { value: '', label: '全部类型' },
        '配置',
        '订阅源',
        '规则碎片',
      ]"
    />
    <AppSelect
      v-model="origin"
      hide-label
      label="授权方式"
      :options="[{ value: '', label: '全部授权' }, '自动授权', '手动授权']"
    />
    <n-button
      v-if="!incoming"
      type="primary"
      :disabled="!owned.length"
      @click="editing = true"
      ><Plus />批量共享</n-button
    >
  </div>
  <n-spin v-if="s.busy('sharing-load')" size="small" />
  <n-empty v-else-if="!filtered.length" description="暂无共享记录" />
  <section v-else class="share-table">
    <header class="row spread">
      <n-checkbox
        v-if="!incoming"
        :checked="selected.length === filtered.length"
        :indeterminate="!!selected.length && selected.length < filtered.length"
        @update:checked="selected = $event ? [...filtered] : []"
        >全选 · {{ filtered.length }}</n-checkbox
      >
      <b v-else>共 {{ filtered.length }} 项</b>
      <n-button
        v-if="!incoming"
        size="small"
        type="error"
        secondary
        :disabled="!selected.length"
        :loading="s.busy('sharing-change')"
        @click="remove(selected)"
        >批量撤销{{ selected.length ? " · " + selected.length : "" }}</n-button
      >
    </header>
    <article v-for="row in filtered" :key="row.id + row.userId">
      <n-checkbox
        v-if="!incoming"
        :aria-label="'选择 ' + row.name + ' ' + row.person"
        :checked="selected.includes(row)"
        @update:checked="
          selected = $event
            ? [...selected, row]
            : selected.filter((x) => x !== row)
        "
      />
      <div class="share-info">
        <div class="row">
          <b>{{ row.name }}</b><n-tag size="small" :bordered="false">{{
            row.kind
          }}</n-tag
          ><n-tag
            size="small"
            :bordered="false"
            :type="row.automatic ? 'info' : 'success'"
            >{{ row.automatic ? "自动授权" : "手动授权" }}</n-tag
          >
          <n-tag
            v-if="row.missing || row.blocked"
            size="small"
            type="warning"
            :bordered="false"
            >{{ row.missing ? "缺少依赖授权" : "已暂停分发" }}</n-tag
          >
        </div>
        <small
          >{{ incoming ? "来自" : "共享给" }} {{ row.person }} ·
          {{ dateText(row.created) }}</small
        >
        <details v-if="row.related.length">
          <summary>
            {{ row.kind === "配置" ? "依赖资源" : "依赖此资源的配置" }} ·
            {{ row.related.length }}　{{ row.related[0].name
            }}{{ row.related.length > 1 ? " 等" : "" }}
          </summary>
          <div v-for="item in row.related" :key="item.id">
            {{ item.kind }} · {{ item.name }}
          </div>
        </details>
      </div>
      <div v-if="!incoming" class="row">
        <n-button
          v-if="row.automatic"
          size="small"
          secondary
          @click="promote(row.id, row.userId, row.created)"
          >转为手动授权</n-button
        >
        <n-button type="error" size="small" quaternary @click="remove([row])"
          >撤销共享</n-button
        >
      </div>
      <n-button
        v-else-if="row.kind === '配置'"
        type="primary"
        size="small"
        secondary
        @click="distribution = row"
        ><Link2 />订阅链接</n-button
      >
      <n-button v-else size="small" secondary @click="emit('open', row)"
        >查看详情</n-button
      >
    </article>
  </section>
  <n-drawer v-model:show="editing" width="min(500px,100vw)"
    ><n-drawer-content title="批量共享" closable>
      <n-alert v-if="s.error" type="error">{{ s.error }}</n-alert>
      <SharePanel :items="owned" @saved="s.run(load)" /> </n-drawer-content
  ></n-drawer>
  <DistributionDrawer
    v-if="distribution"
    :id="distribution.id"
    shared
    :name="distribution.name"
    :blocked="distribution.blocked"
    :missing="distribution.missing"
    @close="distribution = undefined"
  />
</template>
<style scoped>
.share-filter {
  display: grid;
  grid-template-columns: minmax(180px, 2fr) repeat(3, minmax(130px, 1fr)) auto;
  gap: 10px;
}
.share-table {
  border-radius: 12px;
  border: 1px solid var(--line);
  background: var(--surface);
}
header,
article {
  padding: 14px 18px;
}
article {
  display: flex;
  align-items: center;
  gap: 14px;
  border-top: 1px solid var(--line);
  flex-wrap: wrap;
}
.share-info {
  display: grid;
  flex: 1 1 220px;
  min-width: 0;
  gap: 5px;
  overflow-wrap: anywhere;
}
small {
  color: var(--muted);
}
summary {
  cursor: pointer;
  color: var(--accent);
  font-size: 13px;
}
details > div {
  padding: 4px 12px;
}
@media (max-width: 1060px) {
  .share-filter {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .share-filter > .n-button {
    grid-column: 1 / -1;
  }
}
@media (max-width: 600px) {
  article,
  header {
    padding: 12px;
  }
  article > .row,
  article > .n-button {
    margin-left: auto;
  }
}
</style>
