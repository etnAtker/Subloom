<script setup lang="ts">
import { computed, ref } from "vue";
import {
  NAlert,
  NButton,
  NCheckbox,
  NCheckboxGroup,
  NEmpty,
  NModal,
} from "naive-ui";
import { useStore } from "./store";
import AppSelect from "./AppSelect.vue";
import { rewrite, mirrorWarning } from "./mirror";
const s = useStore();
const props = defineProps<{
  rules: { id: string; name: string; url: string; mirrorId?: string | null }[];
}>();
const emit = defineEmits<{ close: []; saved: [] }>();
const target = ref<string>(),
  selected = ref<string[]>([]);
const mirror = computed(() => s.mirrors.find((m) => m.id === target.value));
const eligible = computed(() =>
  props.rules.filter((r) =>
    mirror.value
      ? rewrite(r.url, mirror.value) && r.mirrorId !== target.value
      : !!r.mirrorId,
  ),
);
const all = computed(() => selected.value.length === eligible.value.length);
async function save() {
  await s.api(
    "rulesets/mirror",
    { ids: selected.value, mirrorId: target.value || null },
    "PUT",
  );
  await s.refresh();
  emit("saved");
}
</script>
<template>
  <n-modal
    show
    preset="card"
    title="批量设置镜像"
    style="width: min(540px, 94vw)"
    @update:show="emit('close')"
  >
    <div class="drawer-body">
      <AppSelect
        v-model="target"
        label="镜像加速"
        :options="[
          ...s.mirrors.map((m) => ({ label: m.name, value: m.id })),
          { label: '清除镜像', value: '' },
        ]"
        @update:model-value="selected = []"
      />
      <template v-if="mirror"
        ><output class="mirror-preview"
          >{{ mirror.original }} → {{ mirror.replacement }}</output
        ><small class="muted">{{ mirrorWarning }}</small></template
      >
      <n-empty
        v-if="target !== undefined && !eligible.length"
        :description="
          mirror ? '没有可切换到此镜像的碎片' : '暂无使用镜像的碎片'
        "
      />
      <template v-else-if="target !== undefined">
        <div class="row spread">
          <n-checkbox
            :checked="all"
            :indeterminate="!all && !!selected.length"
            @update:checked="
              (v) => (selected = v ? eligible.map((r) => r.id) : [])
            "
            >全选</n-checkbox
          ><small>已选 {{ selected.length }} / {{ eligible.length }}</small>
        </div>
        <n-checkbox-group v-model:value="selected" class="mirror-list">
          <div v-for="r in eligible" :key="r.id" class="row spread">
            <n-checkbox :value="r.id" :label="r.name" />
            <small class="muted">{{
              s.mirrors.find((m) => m.id === r.mirrorId)?.name ?? "不使用镜像"
            }}</small>
          </div>
        </n-checkbox-group></template
      >
      <n-alert v-if="s.error" type="error">{{ s.error }}</n-alert>
    </div>
    <template #footer
      ><div class="row-actions">
        <n-button @click="emit('close')">取消</n-button>
        <n-button
          type="primary"
          :disabled="!selected.length"
          :loading="s.busy('batch-mirror')"
          @click="s.run(save, '已更新镜像设置', 'batch-mirror')"
          >应用设置</n-button
        >
      </div></template
    >
  </n-modal>
</template>
<style scoped>
.mirror-list {
  max-height: 40dvh;
  overflow: auto;
}
.mirror-list .row {
  border-top: 1px solid var(--line);
  padding-block: 6px;
}
.row-actions {
  justify-content: flex-end;
  gap: 10px;
}
</style>
