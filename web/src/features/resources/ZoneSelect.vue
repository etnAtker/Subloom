<script lang="ts">
const zones = ["UTC", ...Intl.supportedValuesOf("timeZone")].map((value) => ({
  label: value,
  value,
}));
</script>

<script setup lang="ts">
import { computed } from "vue";
import { NSelect } from "naive-ui";
const zone = defineModel<string>();
const options = computed(() => {
  const value = zone.value;
  return value && !zones.some((z) => z.value === value)
    ? [{ label: value, value }, ...zones]
    : zones;
});
</script>

<template>
  <n-select
    v-model:value="zone"
    aria-label="时区"
    filterable
    :options="options"
  />
</template>
