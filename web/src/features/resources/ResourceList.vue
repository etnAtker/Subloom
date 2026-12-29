<script setup lang="ts">
import { computed } from "vue";
import { NInput, NButton, NEmpty, NTag, NSpin } from "naive-ui";
import { Plus, Search, Cloud, FileText } from "lucide-vue-next";
import type { Resource } from "./resourceRows";
import { useStore } from "../../stores/store";
const s = useStore();
const props = defineProps<{
  title: string;
  source: boolean;
  id: string;
  list: Resource[];
  refreshing: Map<string, symbol>;
}>();
const emit = defineEmits<{ select: [row?: Resource] }>();
const query = defineModel<string>("query", { required: true });
const visible = computed(() =>
  props.list.filter((x) =>
    x.name.toLowerCase().includes(query.value.trim().toLowerCase()),
  ),
);
</script>
<template>
  <section class="resource-nav">
    <div class="resource-find">
      <n-input v-model:value="query" clearable placeholder="搜索名称"
        ><template #prefix><Search :size="16" /></template
      ></n-input>
      <n-button
        type="primary"
        :aria-label="'新建' + title"
        @click="emit('select')"
        ><Plus />新建</n-button
      >
    </div>
    <div class="resource-items">
      <n-empty
        v-if="!visible.length"
        :description="query ? '没有匹配的结果' : '暂无' + title"
      />
      <button
        v-for="r in visible"
        :key="r.id"
        :aria-current="r.id === id ? 'true' : undefined"
        class="resource-item"
        @click="emit('select', r)"
      >
        <component :is="r.state.remote ? Cloud : FileText" />
        <span
          ><b>{{ r.name }}</b
          ><small
            >{{ r.state.remote ? "远程" : "本地"
            }}{{ !r.state.owned ? " · 共享给我" : ""
            }}{{ r.state.detected ? " · " + r.state.detected : ""
            }}{{ !source ? " · " + r.count + " 条" : ""
            }}{{
              r.state.settings?.mirrorId
                ? " · " +
                  (s.mirrors.find((m) => m.id === r.state.settings?.mirrorId)
                    ?.name ?? "镜像加速")
                : ""
            }}</small
          ></span
        >
        <n-spin v-if="refreshing.has(r.id)" size="small" />
        <n-tag v-else-if="!r.state.enabled" size="small">已禁用</n-tag>
        <n-tag v-else-if="r.state.settings?.error" size="small" type="error"
          >更新失败</n-tag
        >
      </button>
    </div>
  </section>
</template>
