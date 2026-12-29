<script setup lang="ts">
import { ref, computed, watch, nextTick } from "vue";
import {
  NAlert,
  NButton,
  NCheckbox,
  NInput,
  NRadioGroup,
  NRadioButton,
} from "naive-ui";
import { Plus, X } from "lucide-vue-next";
import IconButton from "../../components/IconButton.vue";
import { matchMirror } from "./mirror";
import RemoteOptions from "./RemoteOptions.vue";
import { blank, suggestName } from "./resourceInput";
import { useStore } from "../../stores/store";
import type { Types } from "../../api/models";
const props = defineProps<{ source: boolean }>();
const emit = defineEmits<{
  saved: [ids: string[], remote: boolean, done: boolean];
  cancel: [];
}>();
const dirty = defineModel<boolean>("dirty", { required: true });
const s = useStore();
const remote = ref(props.source);
const common = ref(blank()),
  urls = ref("");
function row(url = "") {
  return {
    key: crypto.randomUUID(),
    url,
    name: suggestName(url),
    content: "",
    error: "",
    options: null as Types["RemoteInput"] | null,
  };
}
const localRows = ref([row()]),
  remoteRows = ref<ReturnType<typeof row>[]>([]);
const rows = computed(() =>
  remote.value ? remoteRows.value : localRows.value,
);
const saving = defineModel<boolean>("saving", { required: true });
const summary = ref("");
const entries = ref<HTMLElement>();
watch(
  [common, urls, localRows, remoteRows],
  () => {
    dirty.value = true;
  },
  { deep: true, flush: "sync" },
);
function commonMirror(url: string) {
  return matchMirror(s.mirrors, common.value.mirrorId, url);
}
function parse() {
  for (const address of urls.value
    .split("\n")
    .map((x) => x.trim())
    .filter(Boolean))
    remoteRows.value.push(row(address));
  urls.value = "";
}
async function add() {
  localRows.value.push(row());
  await nextTick();
  entries.value?.lastElementChild?.querySelector("input")?.focus();
}
async function create() {
  if (saving.value) return;
  saving.value = true;
  const ids: string[] = [];
  const list = rows.value;
  const isRemote = remote.value;
  const route = props.source ? "sources" : "rulesets";
  try {
    for (const item of [...list]) {
      try {
        const body = isRemote
          ? {
              ...(item.options ?? common.value),
              mirrorId: item.options
                ? item.options.mirrorId
                : (commonMirror(item.url)?.id ?? null),
              name: item.name,
              url: item.url,
            }
          : { name: item.name, content: item.content, prefix: "" };
        ids.push(await s.api(route + (isRemote ? "/remote" : ""), body));
        list.splice(list.indexOf(item), 1);
      } catch (e) {
        item.error = (e as Error).message;
      }
    }
    summary.value = "已创建 " + ids.length + " 个，失败 " + list.length + " 个";
    const other = isRemote
      ? localRows.value.some((x) => x.name || x.content)
      : !!(remoteRows.value.length || urls.value.trim());
    const done = ids.length > 0 && !other && !list.length;
    if (!list.length && !isRemote) localRows.value.push(row());
    if (done) dirty.value = false;
    if (ids.length) emit("saved", ids, isRemote, done);
  } finally {
    saving.value = false;
  }
}
</script>
<template>
  <div class="batch-body">
    <div class="row spread">
      <h2>批量添加{{ source ? "订阅源" : "规则碎片" }}</h2>
      <n-radio-group v-if="!source" v-model:value="remote" :disabled="saving"
        ><n-radio-button :value="false">本地</n-radio-button
        ><n-radio-button :value="true">远程</n-radio-button></n-radio-group
      >
    </div>
    <div class="batch-fields" :inert="saving">
      <template v-if="remote">
        <section class="batch-defaults">
          <h3>公共设置</h3>
          <RemoteOptions v-model="common" common :source="source" />
        </section>
        <label
          >上游地址<n-input
            v-model:value="urls"
            type="textarea"
            :rows="3"
            placeholder="每行一个 HTTPS 地址"
        /></label>
        <n-button :disabled="!urls.trim()" @click="parse">解析地址</n-button>
      </template>
      <h3 v-if="rows.length">待创建 · {{ rows.length }}</h3>
      <div ref="entries">
        <article
          v-for="(item, i) in rows"
          :key="item.key"
          class="batch-entry"
          :class="{ custom: !!item.options }"
        >
          <div class="entry-fields">
            <label>名称<n-input v-model:value.trim="item.name" /></label>
            <label v-if="remote" class="address"
              >地址<n-input
                v-model:value.trim="item.url"
                :input-props="{ autocomplete: 'off' }"
            /></label>
            <IconButton label="移除" @click="rows.splice(i, 1)"
              ><X
            /></IconButton>
          </div>
          <template v-if="remote">
            <div class="row spread">
              <n-checkbox
                :checked="!!item.options"
                @update:checked="
                  (value) =>
                    (item.options = value
                      ? {
                          ...common,
                          mirrorId: commonMirror(item.url)?.id ?? null,
                        }
                      : null)
                "
                >单独设置</n-checkbox
              >
              <small v-if="!item.options && common.mirrorId" class="muted">{{
                commonMirror(item.url)?.name ?? "不使用镜像"
              }}</small>
            </div>
            <RemoteOptions
              v-if="item.options"
              v-model="item.options"
              :url="item.url"
              :source="source"
            />
          </template>
          <label v-else
            >匹配条件<n-input
              v-model:value="item.content"
              type="textarea"
              :rows="3"
              placeholder="DOMAIN-SUFFIX,example.org"
          /></label>
          <n-alert v-if="item.error" type="error">{{ item.error }}</n-alert>
        </article>
      </div>
      <n-button v-if="!remote" @click="add"><Plus />添加规则碎片</n-button>
    </div>
    <footer class="resource-save">
      <span>{{ summary }}</span><n-button
        :disabled="saving"
        @click="emit('cancel')"
        >取消</n-button
      ><n-button
        type="primary"
        :loading="saving"
        :disabled="!rows.length || (remote && !!urls.trim())"
        @click="create"
        >全部创建</n-button
      >
    </footer>
  </div>
</template>
