<script setup lang="ts">
import IconButton from "../../../components/IconButton.vue";

import OrderButtons from "../OrderButtons.vue";
import { GripVertical, X } from "lucide-vue-next";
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
      <OrderButtons
        label="成员"
        :index="i"
        :last="items.length - 1"
        @reorder="(from, to) => move(items, from, to - from)"
      />
      <IconButton label="移除成员" @click="items.splice(i, 1)">
        <X />
      </IconButton></div
  ></SortList>
</template>
