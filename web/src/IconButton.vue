<script setup lang="ts">
import { NButton, NTooltip } from "naive-ui";
defineOptions({ inheritAttrs: false });
defineProps<{ label: string }>();
</script>
<template>
  <n-tooltip :delay="350">
    <template #trigger
      ><n-button
        v-bind="$attrs"
        quaternary
        :aria-label="label"
        class="icon-action"
        ><slot /></n-button
    ></template>
    {{ label }}
  </n-tooltip>
</template>
