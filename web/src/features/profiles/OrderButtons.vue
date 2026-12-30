<script setup lang="ts">
import {
  ArrowUpToLine,
  ArrowUp,
  ArrowDown,
  ArrowDownToLine,
} from "lucide-vue-next";
import IconButton from "../../components/IconButton.vue";
defineProps<{ label: string; index: number; last: number }>();
const emit = defineEmits<{ reorder: [from: number, to: number] }>();
</script>
<template>
  <IconButton
    :label="'置顶' + label"
    :disabled="!index"
    @click="emit('reorder', index, 0)"
  >
    <ArrowUpToLine />
  </IconButton>
  <IconButton
    :label="'上移' + label"
    :disabled="!index"
    @click="emit('reorder', index, index - 1)"
  >
    <ArrowUp />
  </IconButton>
  <IconButton
    :label="'下移' + label"
    :disabled="index >= last"
    @click="emit('reorder', index, index + 1)"
  >
    <ArrowDown />
  </IconButton>
  <IconButton
    :label="'置底' + label"
    :disabled="index >= last"
    @click="emit('reorder', index, last)"
  >
    <ArrowDownToLine />
  </IconButton>
</template>
