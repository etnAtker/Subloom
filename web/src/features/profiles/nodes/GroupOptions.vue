<script setup lang="ts">
import { NInput, NInputNumber, NSelect, NAlert } from "naive-ui";
import { computed } from "vue";
import { parseDocument, isMap } from "yaml";

const props = defineProps<{ strategy: string }>();
const fields = computed(() => ({
  url: "测速地址",
  interval: "间隔（秒）",
  timeout: "超时（毫秒）",
  ...(props.strategy === "url-test" ? { tolerance: "容差（毫秒）" } : {}),
}));
const text = defineModel<string | null>();
const doc = computed(() => parseDocument(text.value || "{}"));
function set(key: string, value: string | number | null) {
  const next = doc.value;
  if (value === null || value === "") next.delete(key);
  else next.set(key, value);
  text.value = next.toString();
}
</script>
<template>
  <div
    v-if="strategy !== 'select' && !doc.errors.length && isMap(doc.contents)"
    class="row"
  >
    <label v-for="(title, key) in fields" :key="key"
      >{{ title }}
      <n-input
        v-if="key === 'url'"
        :value="String(doc.get(key) ?? '')"
        @update:value="(value) => set(key, value)" />
      <n-input-number
        v-else
        :value="doc.has(key) ? Number(doc.get(key)) : null"
        @update:value="(value) => set(key, value)"
    /></label>
    <label v-if="strategy === 'load-balance'"
      >均衡策略<n-select
        :value="String(doc.get('strategy') ?? 'consistent-hashing')"
        :options="
          ['consistent-hashing', 'round-robin', 'sticky-sessions'].map(
            (value) => ({ value, label: value }),
          )
        "
        @update:value="(value: string) => set('strategy', value)"
    /></label>
  </div>
  <n-alert v-else type="error">旧版策略参数格式无效</n-alert>
</template>
