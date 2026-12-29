<script setup lang="ts">
import IconButton from "../../../components/IconButton.vue";

import { ArrowUp, ArrowDown, GripVertical, X } from "lucide-vue-next";
import type { Types } from "../../../api/models";
import SortList from "../../../components/SortList.vue";
import { move } from "../order";
const kinds: Record<string, string> = {
  source: "来源",
  collection: "集合",
  builtin: "内置",
  group: "代理组",
  node: "节点",
};
const items = defineModel<Types["Input"][]>("items", { required: true });
defineProps<{
  label: (x: Types["Input"]) => string;
}>();
</script>
<template>
  <SortList :items="items">
    <div
      v-for="(m, i) in items"
      :key="m.kind + (m.id || m.name || m.nodeId || '')"
      class="row member-row"
    >
      <GripVertical class="drag" aria-hidden="true" /><span
        class="member-kind"
        >{{ kinds[m.kind] || "范围" }}</span
      ><span class="grow">{{ label(m) }}</span
      ><slot :member="m" />
      <IconButton label="上移成员" :disabled="!i" @click="move(items, i, -1)">
        <ArrowUp />
      </IconButton>
      <IconButton
        label="下移成员"
        :disabled="i === items.length - 1"
        @click="move(items, i, 1)"
      >
        <ArrowDown />
      </IconButton>
      <IconButton label="移除成员" @click="items.splice(i, 1)">
        <X />
      </IconButton></div
  ></SortList>
</template>
