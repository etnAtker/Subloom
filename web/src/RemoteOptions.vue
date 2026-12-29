<script setup lang="ts">
import { computed, watch } from "vue";
import { rewrite, mirrorWarning } from "./mirror";
import { useMessage } from "naive-ui";
import AppSelect from "./AppSelect.vue";
import ScheduleFields from "./ScheduleFields.vue";
import { useStore, type Types } from "./store";
const s = useStore();
const props = defineProps<{
  source: boolean;
  common?: boolean;
  url?: string;
}>();
const message = useMessage();
const form = defineModel<Types["RemoteInput"]>({ required: true });
const agentOptions = computed(() => {
  const agents = s.agents.map((a) => ({
    value: a.id,
    label: a.name + " · " + (!a.enabled ? "已禁用" : a.online ? "在线" : "离线"),
    disabled: !a.enabled,
  }));
  const id = form.value.agentId;
  if (id && !agents.some((a) => a.value === id))
    agents.push({ value: id, label: "原出口已禁用", disabled: true });
  return [{ label: "Server", value: "" }, ...agents];
});
const url = computed(() => props.url ?? form.value.url);
const options = computed(() =>
  s.mirrors.filter((m) => props.common || rewrite(url.value, m)),
);
const mirror = computed(() =>
  options.value.find((m) => m.id === form.value.mirrorId),
);
watch(url, () => {
  if (!props.common && form.value.mirrorId && !mirror.value) {
    form.value.mirrorId = null;
    message.warning("地址不再匹配，已取消镜像加速");
  }
});
</script>
<template>
  <div
    class="remote-options"
    :class="{ 'without-mirror': !source && !s.mirrors.length }"
  >
    <AppSelect
      label="拉取出口"
      :model-value="form.agentId ?? ''"
      :options="agentOptions"
      @update:model-value="form.agentId = $event || null"
    />
    <AppSelect
      v-if="!source && s.mirrors.length"
      label="镜像加速"
      :model-value="form.mirrorId ?? ''"
      :options="[
        { value: '', label: '不使用' },
        ...options.map((m) => ({ value: m.id, label: m.name })),
      ]"
      @update:model-value="form.mirrorId = $event || null"
    />
    <AppSelect
      v-if="!source"
      v-model="form.format"
      label="规则格式"
      :options="[
        { label: '自动识别', value: 'auto' },
        'classical',
        'domain',
        'ipcidr',
      ]"
    />
    <ScheduleFields v-model="form" />
  </div>
  <template v-if="mirror">
    <output v-if="!common" class="mirror-preview"
      >实际请求地址<code>{{ rewrite(url, mirror) }}</code></output
    >
    <small class="muted">{{ mirrorWarning }}</small></template
  >
</template>
<style scoped>
.remote-options {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  container-type: inline-size;
  gap: 12px;
  min-width: 0;
}
.without-mirror > :deep(.select-field:nth-child(3)) {
  grid-column: 1 / -1;
}
@container (max-width: 355px) {
  .remote-options > :deep(.select-field) {
    grid-column: 1 / -1;
  }
}
</style>
