<script setup lang="ts">
import { NAlert, NButton, NEmpty, NSpin, NSelect, NTag } from "naive-ui";
import AppSelect from "../../components/AppSelect.vue";
import { ref, computed, onMounted, watch } from "vue";
import { useStore } from "../../stores/store";
import type { Named } from "../../api/models";
import { useSharing, type ShareItem } from "./useSharing";

const props = defineProps<{
  id?: string;
  warning?: string;
  items?: ShareItem[];
}>();
const emit = defineEmits<{ saved: [] }>();
const s = useStore();
const people = ref<Named[]>([]),
  grants = ref<(Named & { automatic: boolean; created: string })[]>([]);
const recipient = ref(""),
  selected = ref<string[]>([]);
const ids = computed(() => (props.id ? [props.id] : selected.value));
const plan = ref<{ missing: string[]; own: string[]; items: ShareItem[] }>();
const available = computed(() =>
  people.value.filter((u) => !grants.value.some((g) => g.id === u.id)),
);
const options = computed(() =>
  (props.items ?? []).map((item) => ({
    value: item.id,
    label: item.kind + " · " + item.name,
  })),
);
const { revoke, promote } = useSharing(load);
async function load() {
  recipient.value = "";
  people.value = await s.api("recipients");
  if (props.id) grants.value = await s.api("resources/" + props.id + "/grants");
}
onMounted(() => s.run(load, "", "share-load"));
let version = 0;
watch(
  [recipient, ids],
  () => {
    const current = ++version;
    plan.value = undefined;
    if (!recipient.value || !ids.value.length) return;
    void s.run(async () => {
      const data = await s.api("sharing/grant?preview=true", {
        ids: ids.value,
        userId: recipient.value,
        dependencies: [],
      });
      if (current === version) plan.value = data;
    });
  },
  { flush: "sync" },
);
async function share() {
  if (!plan.value) return;
  await s.api("sharing/grant", {
    ids: ids.value,
    userId: recipient.value,
    dependencies: plan.value.missing,
  });
  if (props.id) await load();
  emit("saved");
}
</script>
<template>
  <div class="drawer-body">
    <n-alert v-if="warning" type="warning">{{ warning }}</n-alert>
    <n-spin v-if="s.busy('share-load')" size="small" />
    <AppSelect
      v-else-if="available.length"
      v-model="recipient"
      label="接收者"
      :options="[
        { value: '', label: '请选择' },
        ...available.map((u) => ({ value: u.id, label: u.name })),
      ]"
    />
    <n-empty v-else-if="!grants.length" description="暂无可添加的用户" />
    <template v-if="items">
      <div class="row spread">
        <b>手动授权 · {{ selected.length }}</b>
        <n-button
          text
          type="primary"
          @click="
            selected =
              selected.length === items.length ? [] : items.map((x) => x.id)
          "
          >{{ selected.length === items.length ? "清空" : "全选" }}</n-button
        >
      </div>
      <n-select
        v-model:value="selected"
        aria-label="共享内容"
        multiple
        filterable
        clearable
        :max-tag-count="4"
        placeholder="搜索配置、订阅源或规则碎片"
        :options="options"
      />
    </template>
    <template v-if="plan">
      <n-alert v-if="plan.own.length !== plan.missing.length" type="error"
        >需由原所有者授权
        {{ plan.missing.length - plan.own.length }} 项依赖</n-alert
      >
      <details
        v-if="plan.missing.length"
        :open="plan.own.length !== plan.missing.length"
      >
        <summary>随配置自动授权 {{ plan.own.length }} 项依赖</summary>
        <div v-for="item in plan.items" :key="item.id" class="row">
          <span class="muted">{{ item.kind }}</span>{{ item.name
          }}<n-tag v-if="!plan.own.includes(item.id)" type="error" size="small"
            >无权转授</n-tag
          >
        </div>
      </details>
      <n-alert v-if="!id || plan.missing.length" type="warning"
        >接收者可读取节点凭据，复制远程规则时会保留地址和认证请求头。已复制的内容无法收回。</n-alert
      >
      <n-button
        type="primary"
        style="justify-self: end"
        :disabled="plan.own.length !== plan.missing.length"
        :loading="s.busy('sharing-change')"
        @click="s.run(share, '已共享', 'sharing-change')"
        >确认共享</n-button
      >
    </template>
    <template v-if="id && grants.length"
      ><h2>已授权用户 · {{ grants.length }}</h2>
      <div v-for="u in grants" :key="u.id" class="row spread">
        <b>{{ u.name }}</b><n-button
          v-if="u.automatic"
          size="small"
          secondary
          @click="promote(id, u.id, u.created)"
          >转为手动授权</n-button
        >
        <n-button
          type="error"
          size="small"
          quaternary
          @click="
            revoke(
              [
                {
                  resourceId: id,
                  userId: u.id,
                  created: u.created,
                  automatic: u.automatic,
                },
              ],
              u.name + ' 的共享',
            )
          "
          >撤销共享</n-button
        >
      </div>
    </template>
  </div>
</template>
<style scoped>
details {
  max-height: 38vh;
  overflow: auto;
  overflow-wrap: anywhere;
}
summary {
  cursor: pointer;
  color: var(--accent);
  padding-block: 6px;
}
details .row {
  padding: 5px 0;
}
</style>
