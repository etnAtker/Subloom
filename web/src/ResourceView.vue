<script setup lang="ts">
import { ref, computed, nextTick, watch, defineAsyncComponent } from "vue";
import {
  NDropdown,
  NInput,
  NCollapse,
  NButton,
  NTag,
  NAlert,
  NDrawer,
  NDrawerContent,
  NModal,
  NEmpty,
  NSpin,
  useMessage,
  type InputInst,
} from "naive-ui";
import {
  Ellipsis,
  Cloud,
  FileText,
  RefreshCw,
  ArrowLeft,
  Plus,
  Search,
} from "lucide-vue-next";
import DisclosureItem from "./DisclosureItem.vue";
import AppSelect from "./AppSelect.vue";

import ContentPreview from "./ContentPreview.vue";
import SharePanel from "./SharePanel.vue";
import RemoteOptions from "./RemoteOptions.vue";
import BatchEdit from "./BatchEdit.vue";
import BatchResources from "./BatchResources.vue";
import { blank } from "./resourceInput";
import { useConfirm } from "./useConfirm";
import { useStore, dateText } from "./store";
import { ruleLines } from "./order";
import "./resources.css";
const message = useMessage();
const YamlEditor = defineAsyncComponent(() => import("./YamlEditor.vue"));
const props = defineProps<{ source: boolean }>();
const dirty = defineModel<boolean>("dirty", { required: true });
const confirmAction = useConfirm();
const s = useStore(),
  title = props.source ? "订阅源" : "规则碎片",
  route = props.source ? "sources" : "rulesets";

const form = ref(blank()),
  id = ref(""),
  content = ref(""),
  remote = ref(false),
  simple = ref("");
const list = computed(() =>
  (props.source ? s.sources : s.rules)
    .map((r) => ({
      ...r,
      count: props.source ? 0 : ruleLines(r.content).length,
      prefix: "prefix" in r ? (r.prefix as string) : "",
      state: s.states.find((x) => x.id === r.id)!,
    }))
    .filter((r) => r.state),
);
const batch = computed(() =>
  list.value
    .filter((r) => r.state.owned && r.state.remote && r.state.enabled)
    .map((r) => r.id),
);

const editOpen = ref(false);
const editable = computed(() =>
  list.value.flatMap((r) =>
    r.state.owned && r.state.settings?.url
      ? [
          {
            id: r.id,
            name: r.name,
            settings: r.state.settings,
          },
        ]
      : [],
  ),
);
type Resource = (typeof list.value)[number];
const query = ref(""),
  selected = computed(() => list.value.find((x) => x.id === id.value));
const visible = computed(() =>
  list.value.filter((x) =>
    x.name.toLowerCase().includes(query.value.trim().toLowerCase()),
  ),
);
const detail = ref(false),
  bulk = ref(false),
  sharing = ref(false),
  showRefs = ref(false);
const refs = ref<{ name: string; draft: boolean; published: boolean }[]>([]);
const nameInput = ref<InputInst>(),
  panel = ref<HTMLElement>();
const refreshing = ref(new Map<string, symbol>());
const batchSaving = ref(false);
const saving = computed(() => batchSaving.value || s.busy(route + "-save"));
watch(
  [form, content, remote, simple],
  () => {
    dirty.value = true;
  },
  { deep: true, flush: "sync" },
);
function select(row?: Resource) {
  const settings = row?.state.settings;
  id.value = row?.id ?? "";
  remote.value = !!row?.state.remote;
  simple.value = "";
  content.value = row?.content ?? "";
  form.value = row
    ? {
        ...blank(),
        name: row.name,
        prefix: row.prefix,
        url: settings?.url ?? "",
        headers: settings?.headers,
        userAgent: settings?.userAgent,
        cron: settings?.cron,
        zone: settings?.zone ?? "UTC",
        format: settings?.format ?? "auto",
        agentId: settings?.agentId ?? null,
        mirrorId: settings?.mirrorId ?? null,
      }
    : blank();
  dirty.value = false;
  bulk.value = false;
  s.error = "";
  panel.value?.scrollTo(0, 0);
}
select(list.value[0]);
async function switchTo(
  row?: Resource,
  mode: "edit" | "batch" | "back" = "edit",
) {
  if (saving.value) return;
  if (mode === "edit" && row && row.id === id.value && !bulk.value) {
    detail.value = true;
    return;
  }
  if (dirty.value && !(await confirmAction("放弃未保存的修改？"))) return;
  select(row);
  detail.value = mode !== "back";
  bulk.value = mode === "batch";
  if (!row && mode === "edit") {
    await nextTick();
    nameInput.value?.focus();
  }
}
function back() {
  return switchTo(selected.value ?? list.value[0], "back");
}
async function refresh(ids: string[], started?: string[]) {
  const pending = started ? ids : ids.filter((x) => !refreshing.value.has(x));
  if (!pending.length) return;
  const operation = Symbol();
  for (const key of pending) refreshing.value.set(key, operation);
  try {
    const owner = s.session?.user?.id;
    let tasks: string[] =
      started ?? (await s.api("resources/refresh", pending));
    while (tasks.length) {
      await new Promise((r) => setTimeout(r, 550));
      if (s.session?.user?.id !== owner) return;
      tasks = await s.api("tasks/running", tasks);
    }
    await s.refresh();
  } catch (e) {
    message.error((e as Error).message);
  } finally {
    for (const key of pending)
      if (refreshing.value.get(key) === operation) refreshing.value.delete(key);
  }
}
function edited(tasks: Record<string, string>) {
  editOpen.value = false;
  if (selected.value) select(selected.value);
  void refresh(Object.keys(tasks), Object.values(tasks));
}
async function afterBatch(ids: string[], isRemote: boolean, done: boolean) {
  await s.run(async () => {
    await s.refresh();
    if (isRemote) void refresh(ids);
    if (done && bulk.value && !dirty.value) {
      query.value = "";
      select(list.value.find((x) => x.id === ids[0]));
      message.success("已创建 " + ids.length + " 个" + title);
    }
  });
}
function save(again: boolean) {
  const create = !id.value;
  return s.run(
    async () => {
      const text = simple.value
        ? content.value
            .split("\n")
            .map((v) => v.trim())
            .filter(Boolean)
            .map((v) => simple.value + "," + v)
            .join("\n")
        : content.value;
      let task: string | null = null;
      const result = await s.api(
        route +
          (id.value ? "/" + id.value : "") +
          (remote.value ? "/remote" : ""),
        remote.value
          ? form.value
          : { name: form.value.name, prefix: form.value.prefix, content: text },
        create ? "POST" : "PUT",
        (headers) => {
          task = headers.get("X-Refresh-Task");
        },
      );

      const key = create ? result : id.value;
      await s.refresh();
      if (create && remote.value) void refresh([key]);
      else if (task) void refresh([key], [task]);
      if (again) {
        query.value = "";
        const { agentId, format, cron, zone } = form.value;
        form.value = { ...blank(), agentId, format, cron, zone };
        content.value = "";
        dirty.value = false;
        panel.value?.scrollTo(0, 0);
        await nextTick();
        nameInput.value?.focus();
      } else {
        if (create) query.value = "";
        select(list.value.find((x) => x.id === key));
      }
    },
    create ? "已创建" : "已更新",
    route + "-save",
  );
}
async function references() {
  refs.value = await s.api("resources/" + id.value + "/references");
  showRefs.value = true;
}
async function action(what: "delete" | "copy" | "toggle") {
  const row = selected.value!;
  const target = "resources/" + row.id;
  if (what === "delete") {
    refs.value = await s.api(target + "/references");
    if (refs.value.length) {
      showRefs.value = true;
      return;
    }
    if (!(await confirmAction("删除「" + row.name + "」及其共享授权？")))
      return;
    await s.api(target, undefined, "DELETE");
  } else if (what === "copy") await s.api("rulesets/" + row.id + "/copy", {});
  else {
    if (
      row.state.enabled &&
      !(await confirmAction("禁用后，包含该资源的旧成品立即停止分发。继续？"))
    )
      return;
    await s.api(target + "/enabled?enabled=" + !row.state.enabled, {});
  }
  await s.refresh();
  if (what === "delete") {
    select(list.value[0]);
    detail.value = false;
  }
}
const moreOptions = computed(() => {
  const state = selected.value?.state;
  if (!state?.owned) return [];
  return [
    { label: "引用关系", key: "refs" },
    { label: "共享管理", key: "share" },
    ...(!props.source ? [{ label: "复制规则碎片", key: "copy" }] : []),
    { type: "divider" as const, key: "divider" },
    { label: state.enabled ? "禁用" : "启用", key: "toggle" },
    {
      label: "删除",
      key: "delete",
      props: { style: { color: "var(--danger)" } },
    },
  ];
});
function chooseAction(key: "share" | "refs" | "toggle" | "delete" | "copy") {
  if (key === "share") sharing.value = true;
  else if (key === "refs") void s.run(references);
  else void s.run(() => action(key));
}
</script>
<template>
  <section class="resource-workspace" :class="{ 'show-detail': detail }">
    <header class="resource-toolbar row spread">
      <b>{{ list.length }} 个{{ title }}</b>
      <div class="row">
        <n-button
          v-if="batch.length"
          :loading="batch.some((key) => refreshing.has(key))"
          @click="refresh(batch)"
          ><RefreshCw />全部刷新</n-button
        >
        <n-button
          v-if="editable.length"
          :disabled="dirty || saving"
          :title="dirty ? '请先保存或取消当前修改' : undefined"
          @click="
            s.error = '';
            editOpen = true;
          "
          >批量编辑</n-button
        >
        <n-button @click="switchTo(undefined, 'batch')">批量添加</n-button>
      </div>
    </header>
    <div class="resource-columns">
      <section class="resource-nav">
        <div class="resource-find">
          <n-input v-model:value="query" clearable placeholder="搜索名称"
            ><template #prefix><Search :size="16" /></template
          ></n-input>
          <n-button
            type="primary"
            :aria-label="'新建' + title"
            @click="switchTo()"
            ><Plus />新建</n-button
          >
        </div>
        <div class="resource-items">
          <n-empty
            v-if="!visible.length"
            :description="query ? '没有匹配的结果' : '暂无' + title"
          />
          <button
            v-for="r in visible"
            :key="r.id"
            :aria-current="r.id === id ? 'true' : undefined"
            class="resource-item"
            @click="switchTo(r)"
          >
            <component :is="r.state.remote ? Cloud : FileText" />
            <span
              ><b>{{ r.name }}</b
              ><small
                >{{ r.state.remote ? "远程" : "本地"
                }}{{ !r.state.owned ? " · 共享给我" : ""
                }}{{ r.state.detected ? " · " + r.state.detected : ""
                }}{{ !source ? " · " + r.count + " 条" : ""
                }}{{
                  r.state.settings?.mirrorId
                    ? " · " +
                      (s.mirrors.find(
                        (m) => m.id === r.state.settings?.mirrorId,
                      )?.name ?? "镜像加速")
                    : ""
                }}</small
              ></span
            >
            <n-spin v-if="refreshing.has(r.id)" size="small" />
            <n-tag v-else-if="!r.state.enabled" size="small">已禁用</n-tag>
            <n-tag v-else-if="r.state.settings?.error" size="small" type="error"
              >更新失败</n-tag
            >
          </button>
        </div>
      </section>
      <section ref="panel" class="resource-editor">
        <n-button class="resource-back" text @click="back"
          ><ArrowLeft />返回列表</n-button
        >
        <BatchResources
          v-if="bulk"
          v-model:saving="batchSaving"
          v-model:dirty="dirty"
          :source="source"
          @saved="afterBatch"
          @cancel="back"
        />
        <template v-else>
          <template v-if="selected">
            <div class="resource-options">
              <h2 v-if="selected.state.owned">
                编辑{{ title }}<small v-if="dirty">未保存</small>
              </h2>
              <div class="resource-commands">
                <n-button
                  v-if="selected.state.remote && selected.state.owned"
                  quaternary
                  :disabled="!selected.state.enabled"
                  :loading="refreshing.has(id)"
                  @click="refresh([id])"
                  ><RefreshCw />刷新</n-button
                >
                <ContentPreview
                  v-if="selected.content"
                  :title="selected.name"
                  :content="selected.content"
                />
                <n-button
                  v-if="!source && !selected.state.owned"
                  quaternary
                  @click="s.run(() => action('copy'))"
                  >复制规则碎片</n-button
                >
                <n-dropdown
                  v-if="selected.state.owned"
                  trigger="click"
                  :options="moreOptions"
                  @select="chooseAction"
                >
                  <n-button quaternary aria-label="更多操作"
                    ><Ellipsis
                  /></n-button>
                </n-dropdown>
              </div>
            </div>
            <n-alert v-if="selected.state.settings?.error" type="error">{{
              selected.state.settings.error
            }}</n-alert>
            <n-alert v-else-if="selected.state.settings?.notice" type="info">{{
              selected.state.settings.notice
            }}</n-alert>
            <div
              v-if="selected.state.remote && selected.state.settings"
              class="resource-time"
            >
              <span
                >最近成功
                <b>{{
                  selected.state.settings.lastSuccessAt
                    ? dateText(selected.state.settings.lastSuccessAt)
                    : "暂无"
                }}</b></span
              >
              <span
                >下次更新
                <b>{{
                  selected.state.settings.nextFetchAt
                    ? dateText(selected.state.settings.nextFetchAt)
                    : selected.state.enabled
                      ? "未设置"
                      : "已暂停"
                }}</b></span
              >
            </div>
          </template>
          <form
            v-if="!selected || selected.state.owned"
            :key="id"
            @submit.prevent="
              save(($event.submitter as HTMLButtonElement)?.value === 'again')
            "
          >
            <div v-if="!id" class="row spread">
              <h2>新建{{ title }}<small v-if="dirty">未保存</small></h2>
              <AppSelect
                label="来源类型"
                compact
                :model-value="remote ? '远程' : '本地'"
                :options="['本地', '远程']"
                @update:model-value="remote = $event === '远程'"
              />
            </div>
            <div class="row">
              <label
                >名称<n-input
                  ref="nameInput"
                  v-model:value.trim="form.name"
                  :input-props="{ required: true }"
              /></label>
              <label v-if="source"
                >节点前缀<n-input v-model:value="form.prefix"
              /></label>
              <AppSelect
                v-else-if="!remote"
                v-model="simple"
                label="输入方式"
                :options="[
                  { label: '原始条件', value: '' },
                  'DOMAIN',
                  'DOMAIN-SUFFIX',
                  'DOMAIN-KEYWORD',
                  'PROCESS-NAME',
                  'IP-CIDR',
                ]"
              />
            </div>
            <template v-if="remote">
              <label
                >上游地址<n-input
                  v-model:value.trim="form.url"
                  placeholder="https://"
                  :input-props="{
                    required: true,
                    type: 'url',
                    pattern: '[Hh][Tt][Tt][Pp][Ss]://.+',
                    title: '仅支持 HTTPS',
                    autocomplete: 'off',
                  }"
              /></label>
              <RemoteOptions v-model="form" :source="source" />
              <n-collapse
                ><DisclosureItem title="请求参数">
                  <label
                    >User-Agent<n-input
                      v-model:value="form.userAgent"
                      :placeholder="source ? '默认使用 Mihomo UA' : '选填'"
                  /></label>
                  <label
                    >请求头<n-input
                      v-model:value="form.headers"
                      type="textarea"
                      :rows="3"
                      placeholder="每行一个 Header: value"
                    />
                  </label> </DisclosureItem
              ></n-collapse>
            </template>
            <YamlEditor
              v-else-if="source"
              v-model="content"
              label="节点 YAML"
            />
            <label v-else
              >{{ simple ? "每行一个值" : "匹配条件"
              }}<n-input
                v-model:value="content"
                type="textarea"
                :rows="5"
                :placeholder="
                  simple ? 'example.org' : 'DOMAIN-SUFFIX,example.org'
                "
                :input-props="{ required: true }"
              />
            </label>

            <div v-if="!remote && !source && !simple" class="row">
              <n-button
                v-for="v in ['MATCH', 'GEOIP,CN']"
                :key="v"
                size="small"
                @click="form.name = content = v"
                >{{ v }}</n-button
              >
            </div>
            <footer class="resource-save">
              <n-button v-if="selected" :disabled="!dirty" @click="back"
                >取消</n-button
              >
              <n-button
                v-else
                attr-type="submit"
                value="again"
                :disabled="saving"
                >保存并继续添加</n-button
              >
              <n-button type="primary" attr-type="submit" :loading="saving"
                >{{ id ? "保存" : "创建" }}{{ title }}</n-button
              >
            </footer>
          </form>
          <template v-else
            ><h2>{{ selected.name }}</h2>
            <div><n-tag>共享给我</n-tag></div>
            <pre v-if="selected.content">{{ selected.content }}</pre>
          </template>
        </template>
      </section>
    </div>
  </section>
  <BatchEdit
    v-if="editOpen"
    :source="source"
    :rows="editable"
    @close="editOpen = false"
    @saved="edited"
  />
  <n-modal
    v-model:show="showRefs"
    preset="card"
    title="引用关系"
    style="width: min(480px, 92vw)"
  >
    <n-empty v-if="!refs.length" description="暂无引用" />
    <template v-else>
      <p>删除前需先解除以下引用</p>
      <div v-for="(item, index) in refs" :key="index" class="reference-entry">
        <b>{{ item.name }}</b><n-tag v-if="item.draft" size="small">草稿</n-tag
        ><n-tag v-if="item.published" type="success" size="small">已发布</n-tag>
      </div></template
    >
  </n-modal>
  <n-drawer v-model:show="sharing" :width="'min(480px,100vw)'"
    ><n-drawer-content closable :title="'共享管理 · ' + selected?.name">
      <n-alert v-if="s.error" type="error">{{ s.error }}</n-alert>
      <SharePanel
        v-if="selected?.state.owned"
        :id="id"
        :warning="
          source
            ? '接收者可从订阅中提取节点凭据。'
            : remote
              ? '接收者可复制完整 URL 和认证请求头，撤销授权无法收回副本。'
              : ''
        "
      /> </n-drawer-content
  ></n-drawer>
</template>
