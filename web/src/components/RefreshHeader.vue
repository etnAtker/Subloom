<script setup lang="ts">
import { onMounted } from "vue";
import { RefreshCw } from "lucide-vue-next";
import { NButton } from "naive-ui";
import { useStore } from "../stores/store";
const { load, title } = defineProps<{
  load: () => Promise<void>;
  title: string;
}>();
const s = useStore();
onMounted(() => s.run(load, "", "system-load"));
</script>
<template>
  <div class="row spread">
    <h1>{{ title }}</h1>
    <n-button
      size="small"
      secondary
      :loading="s.busy('system-load')"
      @click="s.run(load, '', 'system-load')"
    >
      <RefreshCw />刷新状态
    </n-button>
  </div>
</template>
