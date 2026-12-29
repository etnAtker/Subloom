<script setup lang="ts">
import { NButton, NCollapseItem } from "naive-ui";
defineProps<{ title: string; name?: string }>();
</script>
<template>
  <n-collapse-item :name="name">
    <template #header="{ collapsed }"
      ><n-button text :aria-expanded="!collapsed">{{
        title
      }}</n-button></template
    >
    <slot />
  </n-collapse-item>
</template>
