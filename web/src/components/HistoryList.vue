<script setup lang="ts" generic="T extends { id: string }">
import { NSpin, NEmpty, NButton } from "naive-ui";
import { ref, shallowRef, watch } from "vue";
import { useStore } from "../stores/store";
const props = defineProps<{ path: string; empty: string }>();
defineSlots<{ default(props: { item: T }): unknown }>();
const s = useStore();
const size = 20;
const items = shallowRef<T[]>([]);
const page = ref(0),
  more = ref(false),
  loading = ref(false);
let generation = 0;
function load(index: number) {
  const seq = ++generation;
  loading.value = true;
  return s.run(async () => {
    try {
      const data: T[] = await s.api(
        props.path +
          (props.path.includes("?") ? "&" : "?") +
          "offset=" +
          index * size +
          "&limit=" +
          (size + 1),
      );
      if (seq !== generation) return;
      items.value = data.slice(0, size);
      more.value = data.length > size;
      page.value = index;
    } finally {
      if (seq === generation) loading.value = false;
    }
  });
}
watch(
  () => props.path,
  () => {
    items.value = [];
    page.value = 0;
    more.value = false;
    void load(0);
  },
  { immediate: true },
);
</script>
<template>
  <n-spin v-if="loading" size="small" aria-label="加载记录" /><n-empty
    v-else-if="!items.length"
    :description="empty"
  />
  <slot v-for="item in items" :key="item.id" :item="item" />
  <div
    v-if="more || page"
    class="row spread"
    role="group"
    aria-label="记录分页"
  >
    <n-button size="small" :disabled="loading || !page" @click="load(page - 1)"
      >上一页</n-button
    >
    <span>第 {{ page + 1 }} 页</span>
    <n-button size="small" :disabled="loading || !more" @click="load(page + 1)"
      >下一页</n-button
    >
  </div>
</template>
