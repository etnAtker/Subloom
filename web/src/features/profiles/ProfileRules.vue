<script setup lang="ts">
import IconButton from "../../components/IconButton.vue";
import { NButton, NAlert, NModal, NInput } from "naive-ui";
import { ref, computed } from "vue";
import OrderButtons from "./OrderButtons.vue";
import { Plus, GripVertical, X } from "lucide-vue-next";
import { useStore } from "../../stores/store";
import type { Types } from "../../api/models";
import ContentPreview from "../../components/ContentPreview.vue";
import SortList from "../../components/SortList.vue";
import AppSelect from "../../components/AppSelect.vue";
import { ruleLines } from "../../utils/ruleLines";
import { move, bindRule, inputKey, groupTargets } from "./order";
const s = useStore();
const p = defineModel<Types["Profile"]>({ required: true });

const targets = computed(() => groupTargets(p.value.groups));

const rule = (id: string) => s.rules.find((r) => r.id === id);
const newName = ref(""),
  newContent = ref("");
const creating = ref(false);
const matchIndex = computed(() =>
  p.value.ruleBindings.findIndex((b) =>
    ruleLines(rule(b.rulesetId)?.content ?? "").includes("MATCH"),
  ),
);
const hasMatch = computed(() => matchIndex.value >= 0);
const lastMovable = computed(
  () => p.value.ruleBindings.length - (hasMatch.value ? 2 : 1),
);
function reorder(from: number, to: number) {
  if (from === matchIndex.value) return;
  move(p.value.ruleBindings, from, Math.min(to, lastMovable.value) - from);
}
const matchShortcut = computed(() =>
  s.rules.find(
    (r) =>
      ruleLines(r.content).join("\n") === "MATCH" &&
      s.states.some((x) => x.id === r.id && x.owned && x.enabled && !x.remote),
  ),
);
const unbound = computed(() =>
  s.rules.filter(
    (r) =>
      !p.value.ruleBindings.some((b) => b.rulesetId === r.id) &&
      !(hasMatch.value && ruleLines(r.content).join("\n") === "MATCH") &&
      !(r.name === "MATCH" && r.id === matchShortcut.value?.id),
  ),
);
async function addMatch() {
  const existing = matchShortcut.value;
  if (existing) {
    bind(existing.id);
    return;
  }
  let name = "MATCH";
  for (let i = 2; s.rules.some((r) => r.name === name); i++)
    name = "MATCH (" + i + ")";
  const id = await s.api("rulesets", { name, content: "MATCH" });
  await s.refresh();
  bind(id);
}
async function createRule() {
  const id = await s.api("rulesets", {
    name: newName.value,
    content: newContent.value,
  });
  await s.refresh();
  bind(id);
  newName.value = newContent.value = "";
  creating.value = false;
}
function bind(id: string) {
  bindRule(p.value.ruleBindings, s.rules, id);
}
</script>
<template>
  <section class="card">
    <div class="row spread">
      <h2>分流规则</h2>
      <div class="row">
        <n-button
          :disabled="hasMatch"
          :loading="s.busy('quick-match')"
          aria-label="添加 MATCH"
          @click="s.run(addMatch, '', 'quick-match')"
          ><Plus />MATCH</n-button
        >
        <n-button
          @click="
            s.error = '';
            creating = true;
          "
          >新建规则碎片</n-button
        >
      </div>
    </div>
    <n-modal
      v-model:show="creating"
      preset="card"
      title="新建规则碎片"
      style="width: min(500px, 92vw)"
    >
      <form @submit.prevent="s.run(createRule)">
        <label
          >碎片名称<n-input
            v-model:value.trim="newName"
            :input-props="{ required: true }" /></label
        ><label
          >匹配条件<n-input
            v-model:value="newContent"
            type="textarea"
            :rows="5"
            :input-props="{ required: true }"
          />
        </label>
        <n-alert v-if="s.error" type="error">{{ s.error }}</n-alert>
        <div class="row">
          <n-button attr-type="submit" type="primary">创建并关联</n-button
          ><n-button @click="creating = false">取消</n-button>
        </div>
      </form>
    </n-modal>
    <SortList :items="p.ruleBindings" :reorder="reorder"
      ><div
        v-for="(b, i) in p.ruleBindings"
        :key="b.rulesetId"
        class="rule-line"
      >
        <GripVertical
          :class="{ drag: i !== matchIndex }"
          aria-hidden="true"
        /><b
          >{{ i + 1 }} ·
          {{
            s.rules.find((r) => r.id === b.rulesetId)?.name || "授权已失效"
          }}</b
        >
        <ContentPreview
          v-if="rule(b.rulesetId)"
          :title="rule(b.rulesetId)!.name"
          :content="rule(b.rulesetId)!.content"
          :count="ruleLines(rule(b.rulesetId)!.content).length"
        />
        <AppSelect
          label="规则目标"
          compact
          :model-value="inputKey(b.target)"
          :options="
            targets.map((t) => ({ label: t.label, value: inputKey(t.value) }))
          "
          @update:model-value="
            b.target = targets.find((t) => inputKey(t.value) === $event)!.value
          "
        />
        <OrderButtons
          v-if="i !== matchIndex"
          label="规则"
          :index="i"
          :last="lastMovable"
          @reorder="reorder"
        />
        <IconButton label="解除绑定" @click="p.ruleBindings.splice(i, 1)">
          <X />
        </IconButton>
      </div>
    </SortList>
    <h3 v-if="unbound.length">可绑定的规则碎片</h3>
    <div v-if="unbound.length" class="row">
      <n-button
        v-for="r in unbound"
        :key="r.id"
        size="small"
        secondary
        class="rule-choice"
        @click="bind(r.id)"
      >
        <Plus aria-hidden="true" />{{ r.name }}
      </n-button>
    </div>
  </section>
</template>
