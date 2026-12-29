<script setup lang="ts">
import { NSelect } from "naive-ui";
defineProps<{ options: { label: string; value: string }[] }>();
const group = defineModel<string | null>();
</script>
<template>
  <div class="transit-choice">
    通过<n-select
      v-model:value="group"
      aria-label="选择中转组"
      clearable
      :options="options"
      :placeholder="options.length ? '选择中转组' : '请先新建中转组'"
      :disabled="!options.length"
    />中转
  </div>
</template>
