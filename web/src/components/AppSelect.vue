<script setup lang="ts">
import { NSelect } from "naive-ui";
import { computed } from "vue";
const props = defineProps<{
  label: string;
  compact?: boolean;
  disabled?: boolean;
  hideLabel?: boolean;
  options: (string | { label: string; value: string; disabled?: boolean })[];
}>();
const model = defineModel<string>();
const optionsList = computed(() =>
  props.options.map((option) =>
    typeof option === "string" ? { label: option, value: option } : option,
  ),
);
</script>
<template>
  <div :class="compact ? 'compact-select' : 'select-field'">
    <span v-if="!compact && !hideLabel">{{ label }}</span>
    <NSelect
      v-model:value="model"
      :aria-label="label"
      :disabled="disabled"
      :options="optionsList"
      :size="compact ? 'small' : 'medium'"
    />
  </div>
</template>
