<script setup lang="ts">
import RefreshHeader from "../../components/RefreshHeader.vue";
import { computed } from "vue";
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
const items = computed(() => [...s.sources, ...s.rules, ...s.profiles]);
const trouble = computed(() =>
  s.states.filter(
    (x) =>
      x.settings?.error ||
      (x.settings?.nextFetchAt &&
        Date.parse(x.settings.nextFetchAt + "Z") < Date.now()),
  ),
);
</script>
<template>
  <RefreshHeader title="概览" :load="s.refresh" />
  <div class="summary-grid">
    <n-button
      v-for="item in [
        { title: '配置', count: s.profiles.length, icon: SlidersHorizontal },
        { title: '订阅源', count: s.sources.length, icon: Network },
        { title: '规则碎片', count: s.rules.length, icon: Layers },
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
        !trouble.length &&
        !s.agents.some((a) => a.enabled && !a.online) &&
        !s.profiles.some((p) => p.error)
      "
    >
      <CircleCheck />暂无异常
    </p>
    <p v-for="r in trouble" :key="r.id">
      <CircleAlert /> {{ items.find((x) => x.id === r.id)?.name }} ·
      {{ r.settings?.error || "已过更新时间" }}
    </p>
    <p v-for="a in s.agents.filter((a) => a.enabled && !a.online)" :key="a.id">
      <CircleAlert /> {{ a.name }} · 出口离线
    </p>
    <p v-for="p in s.profiles.filter((x) => x.error)" :key="p.id!">
      <CircleAlert /> {{ p.name }} · {{ p.error }}
    </p>
  </section>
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
