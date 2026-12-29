<script setup lang="ts">
import { computed, ref } from "vue";
import { NButton, NInput, NModal, useMessage } from "naive-ui";
import { Eye, Copy } from "lucide-vue-next";
const props = defineProps<{ title: string; content: string; count?: number }>();
const open = ref(false),
  query = ref("");
const message = useMessage();
const filtered = computed(() => {
  const key = query.value.trim().toLowerCase();
  return key
    ? props.content
        .split("\n")
        .filter((line) => line.toLowerCase().includes(key))
        .join("\n")
    : props.content;
});
async function copy() {
  try {
    await navigator.clipboard.writeText(props.content);
    message.success("已复制");
  } catch {
    message.error("无法访问剪贴板，请手动复制");
  }
}
</script>
<template>
  <n-button
    quaternary
    size="small"
    :aria-label="'预览' + title"
    @click="
      query = '';
      open = true;
    "
    ><Eye />{{ count === undefined ? "查看内容" : count + " 条" }}</n-button
  >
  <n-modal
    v-model:show="open"
    preset="card"
    :title="title"
    style="width: min(720px, 92vw)"
  >
    <div class="preview-actions">
      <n-input
        v-model:value="query"
        clearable
        placeholder="筛选内容"
      /><n-button @click="copy"><Copy />复制全部</n-button>
    </div>
    <pre v-if="filtered">{{ filtered }}</pre>
    <p v-else>没有匹配的内容</p>
  </n-modal>
</template>
