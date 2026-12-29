<script setup lang="ts" generic="T">
import { ref, onMounted, onBeforeUnmount } from "vue";
import Sortable from "sortablejs";
import { move } from "../features/profiles/order";
const props = defineProps<{
  items: T[];
  reorder?: (from: number, to: number) => void;
}>();
const el = ref<HTMLElement>();
let list: Sortable;
onMounted(() => {
  list = Sortable.create(el.value!, {
    handle: ".drag",
    animation: matchMedia("(prefers-reduced-motion: reduce)").matches ? 0 : 150,
    onEnd({ item, oldIndex, newIndex, from }) {
      if (
        oldIndex === undefined ||
        newIndex === undefined ||
        oldIndex === newIndex
      )
        return;
      item.remove();
      from.insertBefore(item, from.children[oldIndex] ?? null);
      if (props.reorder) props.reorder(oldIndex, newIndex);
      else move(props.items, oldIndex, newIndex - oldIndex);
    },
  });
});
onBeforeUnmount(() => list.destroy());
</script>
<template>
  <div ref="el" class="sort"><slot /></div>
</template>
