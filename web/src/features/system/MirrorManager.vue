<script setup lang="ts">
import { ref, computed } from "vue";
import { NButton, NInput, NModal, NAlert } from "naive-ui";
import { Plus, ArrowRight } from "lucide-vue-next";
import { useStore } from "../../stores/store";
import type { Types, Mirror } from "../../api/models";
import { rewrite } from "../resources/mirror";
import { useConfirm } from "../../composables/useConfirm";
const s = useStore(),
  confirmAction = useConfirm();
const editing = ref<Mirror>(),
  form = ref<Types["MirrorInput"]>({ name: "", original: "", replacement: "" }),
  open = ref(false),
  testUrl = ref("");
const preview = computed(() => rewrite(testUrl.value, form.value));
function edit(item?: Mirror) {
  editing.value = item;
  form.value = {
    name: item?.name ?? "",
    original: item?.original ?? "",
    replacement: item?.replacement ?? "",
  };
  testUrl.value = "";
  s.error = "";
  open.value = true;
}
async function save() {
  const item = editing.value;
  if (
    item?.count &&
    (item.original !== form.value.original ||
      item.replacement !== form.value.replacement)
  ) {
    if (
      !(await confirmAction(
        "此镜像已关联 " +
          item.count +
          " 个规则碎片。下次拉取时使用新地址，不再匹配的碎片将恢复原始地址。继续？",
      ))
    )
      return;
  }
  await s.api(
    item ? "mirrors/" + item.id : "mirrors",
    form.value,
    item ? "PUT" : "POST",
  );
  open.value = false;
  await s.loadMirrors();
}
async function remove(item: Mirror) {
  const impact = item.count
    ? "关联的 " + item.count + " 个规则碎片将恢复原始地址。"
    : "";
  if (!(await confirmAction("删除镜像「" + item.name + "」？" + impact)))
    return;
  await s.api("mirrors/" + item.id, undefined, "DELETE");
  await s.loadMirrors();
}
</script>
<template>
  <section class="card">
    <div class="row spread">
      <h2>镜像加速</h2>
      <n-button secondary type="primary" @click="edit()"
        ><Plus />添加镜像</n-button
      >
    </div>
    <p v-if="!s.mirrors.length">暂无镜像</p>
    <article v-for="m in s.mirrors" :key="m.id" class="mirror-record">
      <div class="record-heading">
        <b>{{ m.name }}</b><small class="muted">{{ m.count }} 个规则碎片</small>
        <div class="row-actions">
          <n-button secondary size="small" @click="edit(m)">编辑</n-button
          ><n-button
            quaternary
            size="small"
            type="error"
            @click="s.run(() => remove(m))"
            >删除</n-button
          >
        </div>
      </div>
      <div class="prefixes">
        <code>{{ m.original }}</code><ArrowRight
          :size="15"
          aria-hidden="true"
        /><code>{{ m.replacement }}</code>
      </div>
    </article>
  </section>
  <n-modal
    v-model:show="open"
    preset="card"
    :title="editing ? '编辑镜像' : '添加镜像'"
    style="width: min(560px, 94vw)"
  >
    <form @submit.prevent="s.run(save, '', 'mirror-save')">
      <label
        >镜像名称<n-input
          v-model:value.trim="form.name"
          :input-props="{ required: true }"
      /></label>
      <label
        >原始前缀<n-input
          v-model:value.trim="form.original"
          placeholder="https://raw.example.org/"
          :input-props="{ required: true }"
      /></label>
      <label
        >替换前缀<n-input
          v-model:value.trim="form.replacement"
          placeholder="https://mirror.example.org/"
          :input-props="{ required: true }"
      /></label>
      <small class="muted">前缀对所有用户可见，请勿填写凭据。</small>
      <label
        >测试地址（可选）<n-input
          v-model:value.trim="testUrl"
          placeholder="仅预览，不发起请求"
          clearable
      /></label>
      <output v-if="testUrl" class="mirror-preview">{{
        preview ?? "无法替换，请检查前缀及测试地址"
      }}</output>
      <n-alert v-if="s.error" type="error">{{ s.error }}</n-alert>
      <div class="row-actions">
        <n-button @click="open = false">取消</n-button
        ><n-button
          attr-type="submit"
          type="primary"
          :loading="s.busy('mirror-save')"
          >保存镜像</n-button
        >
      </div>
    </form>
  </n-modal>
</template>
<style scoped>
.mirror-record {
  gap: 8px;
}
.prefixes {
  display: flex;
  align-items: center;
  gap: 10px;
  color: var(--muted);
  font-size: 13px;
}
.prefixes svg {
  flex: none;
}
.prefixes code {
  min-width: 0;
  overflow-wrap: anywhere;
}
@media (max-width: 991px) {
  .prefixes {
    flex-direction: column;
    align-items: flex-start;
    gap: 4px;
  }
  .prefixes svg {
    transform: rotate(90deg);
  }
}
</style>
