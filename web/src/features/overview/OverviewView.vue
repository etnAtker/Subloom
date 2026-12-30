<script setup lang="ts">
import RefreshHeader from "../../components/RefreshHeader.vue";
import { ref } from "vue";
import { NButton } from "naive-ui";
import {
  Layers,
  Network,
  SlidersHorizontal,
  CircleCheck,
  CircleAlert,
} from "lucide-vue-next";
import { useStore } from "../../stores/store";
const s = useStore();
defineEmits<{ navigate: [page: string] }>();
type Issue = { id: string; name: string; error?: string };
const summary = ref<{
  sources: number;
  rules: number;
  profiles: number;
  errors: Issue[];
  trouble: Issue[];
}>();
async function load() {
  [summary.value] = await Promise.all([
    s.api("catalog/overview"),
    s.loadAgents(),
  ]);
}
</script>
<template>
  <RefreshHeader title="概览" :load="load" /><template v-if="summary">
    <div class="summary-grid">
      <n-button
        v-for="item in [
          { title: '配置', count: summary.profiles, icon: SlidersHorizontal },
          { title: '订阅源', count: summary.sources, icon: Network },
          { title: '规则碎片', count: summary.rules, icon: Layers },
        ]"
        :key="item.title"
        @click="$emit('navigate', item.title)"
      >
        <component :is="item.icon" aria-hidden="true" /><span>{{
          item.title
        }}</span
        ><b>{{ item.count }}</b></n-button
      >
    </div>
    <section class="card trouble-list">
      <h2>需要处理</h2>
      <p
        v-if="
          !summary.trouble.length &&
          !s.agents.some((a) => a.enabled && !a.online) &&
          !summary.errors.length
        "
      >
        <CircleCheck />暂无异常
      </p>
      <p v-for="r in summary.trouble" :key="r.id">
        <CircleAlert /> {{ r.name }} ·
        {{ r.error || "已过更新时间" }}
      </p>
      <p
        v-for="a in s.agents.filter((a) => a.enabled && !a.online)"
        :key="a.id"
      >
        <CircleAlert /> {{ a.name }} · 出口离线
      </p>
      <p v-for="p in summary.errors" :key="p.id!">
        <CircleAlert /> {{ p.name }} · {{ p.error }}
      </p>
    </section>
  </template>
</template>
<style scoped>
.summary-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 16px;
}
.summary-grid .n-button {
  height: auto;
  padding: 20px;
  border-radius: 12px;
  background: var(--surface);
}
.summary-grid :deep(.n-button__content) {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 4px 8px;
  text-align: left;
  width: 100%;
  color: var(--muted);
}
.summary-grid svg {
  color: var(--accent);
}
.summary-grid b {
  grid-column: 1/-1;
  font-size: 28px;
  color: var(--ink);
  line-height: 1.25;
}
.trouble-list p {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.trouble-list p svg {
  width: 18px;
  color: var(--danger);
}
.trouble-list p svg.lucide-circle-check {
  color: var(--accent);
}
@media (max-width: 767px) {
  .summary-grid {
    gap: 8px;
  }
  .summary-grid .n-button {
    padding: 14px 10px;
  }
  .summary-grid svg {
    display: none;
  }
  .summary-grid b {
    font-size: 24px;
  }
}
</style>
