<script setup lang="ts">
import {
  NAlert,
  NButton,
  NCheckboxGroup,
  NCheckbox,
  NEmpty,
  NSpin,
} from "naive-ui";
import { useConfirm } from "../../composables/useConfirm";
import AppSelect from "../../components/AppSelect.vue";

import { ref, computed, onMounted } from "vue";
import { useStore } from "../../stores/store";
const props = defineProps<{
  id: string;
  warning?: string;
}>();
onMounted(() => s.run(load, "", "recipients-" + props.id));
const confirmAction = useConfirm();
const s = useStore();
type Person = { name: string; id: string };
const people = ref<Person[]>([]),
  grants = ref<Person[]>([]);
const dependencies = ref<Person[]>([]);
const recipient = ref(""),
  missing = ref<string[]>([]),
  own = ref<string[]>([]),
  checked = ref<string[]>([]);
const path = computed(() => "resources/" + props.id + "/grants");
const available = computed(() =>
  people.value.filter((u) => !grants.value.some((g) => g.id === u.id)),
);
async function load() {
  [people.value, grants.value] = await Promise.all([
    s.api("recipients"),
    s.api(path.value),
  ]);
  recipient.value = "";
  missing.value = [];
  checked.value = [];
}
async function preflight() {
  checked.value = [];
  if (!recipient.value) {
    missing.value = [];
    return;
  }
  const user = recipient.value;
  const result = await s.api(path.value + "/" + user);
  if (result.missing.length)
    dependencies.value = await s.api("catalog/objects");
  if (user !== recipient.value) return;
  missing.value = result.missing;
  own.value = result.own;
}
async function share() {
  await s.api(path.value, {
    userId: recipient.value,
    dependencies: checked.value,
  });
  await load();
}
async function revoke(person: Person) {
  const url = path.value + "/" + person.id;
  const data = await s.api(url);
  if (
    !(await confirmAction(
      "撤销 " +
        person.name +
        " 的授权？影响 " +
        data.affected +
        " 份自有配置和 " +
        data.shared +
        " 份共享配置。",
    ))
  )
    return;
  await s.api(url, undefined, "DELETE");
  await load();
}
</script>
<template>
  <div class="drawer-body">
    <n-alert v-if="warning" type="warning">{{ warning }}</n-alert>
    <n-spin v-if="s.busy('recipients-' + id)" size="small" />
    <AppSelect
      v-else-if="available.length"
      v-model="recipient"
      label="接收者"
      :options="[
        { value: '', label: '请选择' },
        ...available.map((u) => ({ value: u.id, label: u.name })),
      ]"
      @update:model-value="s.run(preflight)"
    />
    <n-empty v-else-if="!grants.length" description="暂无可添加的用户" />
    <n-checkbox-group v-model:value="checked" class="row"
      ><n-checkbox
        v-for="dependencyId in missing"
        :key="dependencyId"
        :disabled="!own.includes(dependencyId)"
        :value="dependencyId"
        >{{ own.includes(dependencyId) ? "同时授权" : "需由原所有者授权" }} ·
        {{ dependencies.find((x) => x.id === dependencyId)?.name }}</n-checkbox
      ></n-checkbox-group
    >
    <n-button
      v-if="recipient"
      type="primary"
      style="justify-self: end"
      :disabled="s.busy('share-' + id) || checked.length !== missing.length"
      @click="s.run(share, '已共享', 'share-' + id)"
    >
      确认共享
    </n-button>
    <template v-if="grants.length"
      ><h2>已授权用户 · {{ grants.length }}</h2>
      <div v-for="u in grants" :key="u.id" class="row spread">
        <b>{{ u.name }}</b>
        <n-button
          type="error"
          size="small"
          quaternary
          @click="s.run(() => revoke(u))"
          >撤销共享</n-button
        >
      </div>
    </template>
  </div>
</template>
