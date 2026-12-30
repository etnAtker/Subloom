<script setup lang="ts">
import { ref, computed, nextTick, watch } from "vue";
import {
  NDropdown,
  NButton,
  NTag,
  NAlert,
  NDrawer,
  NDrawerContent,
  NModal,
  NEmpty,
  NSpin,
  useMessage,
} from "naive-ui";
import { Ellipsis, RefreshCw, ArrowLeft } from "lucide-vue-next";

import ContentPreview from "../../components/ContentPreview.vue";
import SharePanel from "../sharing/SharePanel.vue";
import BatchEdit from "./BatchEdit.vue";
import BatchResources from "./BatchResources.vue";
import type { Types } from "../../api/models";
import type { RemoteRow } from "./remoteEdit";
import { blank } from "./resourceInput";
import { useConfirm } from "../../composables/useConfirm";
import { useStore } from "../../stores/store";
import { dateText } from "../../utils/dateText";
import "./resources.css";
import ResourceList from "./ResourceList.vue";
import ResourceEditor from "./ResourceEditor.vue";
import { useResourceRows, type Resource } from "./resourceRows";
import { useResourceRefresh } from "./useResourceRefresh";
const message = useMessage();
const props = defineProps<{ source: boolean; initialId?: string }>();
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
const list = useResourceRows(props.source);
const batch = computed(() =>
  list.value
    .filter((r) => r.state.owned && r.state.remote && r.state.enabled)
    .map((r) => r.id),
);

const editOpen = ref(false);
const editable = ref<RemoteRow[]>([]);
async function editBatch() {
  const settings: Types["ResourceState"][] = await s.api(
    "resources/settings?source=" + props.source,
  );
  editable.value = list.value.flatMap((row) => {
    const state = settings.find((x) => x.id === row.id);
    return state ? [{ id: row.id, name: row.name, settings: state }] : [];
  });
  editOpen.value = true;
}
const query = ref(""),
  selected = computed(() => list.value.find((x) => x.id === id.value));
const detail = ref(false),
  bulk = ref(false),
  sharing = ref(false),
  showRefs = ref(false);
const refs = ref<{ name: string; draft: boolean; published: boolean }[]>([]);
const nameInput = ref<InstanceType<typeof ResourceEditor>>(),
  panel = ref<HTMLElement>();
const { refreshing, refresh } = useResourceRefresh(props.source);
const batchSaving = ref(false);
const saving = computed(() => batchSaving.value || s.busy(route + "-save"));
let revision = 0;
watch(
  [form, content, remote, simple],
  () => {
    revision++;
    dirty.value = true;
  },
  { deep: true, flush: "sync" },
);
const loading = ref(false);
let selection = 0;
function select(row?: Resource, savedContent?: string) {
  const seq = ++selection;
  loading.value = true;
  return s.run(async () => {
    try {
      let settings: Types["ResourceState"] | undefined;
      let body = "";
      if (row?.state.owned) {
        if (row.state.remote) {
          [settings] = await s.api(
            "resources/settings?source=" + props.source + "&id=" + row.id,
          );
          if (!settings) throw Error("资源已不可用");
        } else
          body =
            savedContent ?? (await s.api("resources/" + row.id + "/content"));
      }
      if (seq !== selection) return;
      id.value = row?.id ?? "";
      remote.value = !!row?.state.remote;
      simple.value = "";
      content.value = body;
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
    } finally {
      if (seq === selection) loading.value = false;
    }
  });
}
const initial = list.value.find((x) => x.id === props.initialId);
void select(initial ?? list.value[0]);
if (initial) detail.value = true;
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
  await select(row);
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
function edited(tasks: Record<string, string>) {
  editOpen.value = false;
  if (selected.value) void select(selected.value);
  void refresh(Object.keys(tasks), Object.values(tasks));
}
async function afterBatch(ids: string[], isRemote: boolean, done: boolean) {
  await s.run(async () => {
    await s.loadResources(props.source, ids);
    if (isRemote) void refresh(ids);
    if (done && bulk.value && !dirty.value) {
      query.value = "";
      await select(list.value.find((x) => x.id === ids[0]));
      message.success("已创建 " + ids.length + " 个" + title);
    }
  });
}
function save(again: boolean) {
  const create = !id.value;
  return s.run(
    async () => {
      const submitted = revision;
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
      if (create) {
        id.value = key;
        query.value = "";
      }
      if (revision === submitted) dirty.value = false;
      await s.loadResources(props.source, [key]);
      if (create && remote.value) void refresh([key]);
      else if (task) void refresh([key], [task]);
      if (revision !== submitted) return;
      if (again) {
        id.value = "";
        const { agentId, format, cron, zone } = form.value;
        form.value = { ...blank(), agentId, format, cron, zone };
        content.value = "";
        dirty.value = false;
        panel.value?.scrollTo(0, 0);
        await nextTick();
        nameInput.value?.focus();
      } else if (!remote.value) {
        await select(
          list.value.find((x) => x.id === key),
          text,
        );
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
  let changed = row.id;
  if (what === "delete") {
    refs.value = await s.api(target + "/references");
    if (refs.value.length) {
      showRefs.value = true;
      return;
    }
    if (!(await confirmAction("删除「" + row.name + "」及其共享授权？")))
      return;
    await s.api(target, undefined, "DELETE");
  } else if (what === "copy")
    changed = await s.api("rulesets/" + row.id + "/copy", {});
  else {
    if (
      row.state.enabled &&
      !(await confirmAction("禁用后，包含该资源的旧成品立即停止分发。继续？"))
    )
      return;
    await s.api(target + "/enabled?enabled=" + !row.state.enabled, {});
  }
  await s.loadResources(props.source, [changed]);
  if (what === "delete") {
    await select(list.value[0]);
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
          v-if="list.some((r) => r.state.owned && r.state.remote)"
          :disabled="dirty || saving"
          :title="dirty ? '请先保存或取消当前修改' : undefined"
          @click="s.run(editBatch)"
          >批量编辑</n-button
        >
        <n-button @click="switchTo(undefined, 'batch')">批量添加</n-button>
      </div>
    </header>
    <div class="resource-columns">
      <ResourceList
        :id
        v-model:query="query"
        :title
        :source
        :list
        :refreshing
        @select="switchTo"
      />
      <section ref="panel" class="resource-editor">
        <n-button class="resource-back" text @click="back"
          ><ArrowLeft />返回列表</n-button
        >
        <n-spin v-if="loading" size="small" />
        <BatchResources
          v-else-if="bulk"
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
              <div v-else class="row shared-heading">
                <h2>{{ selected.name }}</h2>
                <n-tag size="small" :bordered="false" type="info"
                  >共享给我</n-tag
                >
              </div>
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
                  v-if="selected.hasContent"
                  :key="selected.id"
                  :title="selected.name"
                  :resource-id="
                    selected.state.owned && !selected.state.remote
                      ? undefined
                      : selected.id
                  "
                  :content="content"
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
                  <n-button quaternary aria-label="更多操作" :disabled="saving"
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
          <ResourceEditor
            v-if="!selected || selected.state.owned"
            :id
            :key="id"
            ref="nameInput"
            v-model:form="form"
            v-model:content="content"
            v-model:remote="remote"
            v-model:simple="simple"
            :title
            :source
            :saving
            :dirty
            @save="save"
            @back="back"
          />
          <dl v-else class="shared-facts">
            <div>
              <dt>共享者</dt>
              <dd>{{ selected.state.sharedBy }}</dd>
            </div>
            <div>
              <dt>状态</dt>
              <dd>
                <n-tag
                  size="small"
                  :bordered="false"
                  :type="
                    selected.state.enabled && selected.hasContent
                      ? 'success'
                      : 'default'
                  "
                  >{{
                    !selected.state.enabled
                      ? "已停用"
                      : selected.hasContent
                        ? "可用"
                        : "暂无内容"
                  }}</n-tag
                >
              </dd>
            </div>
            <div>
              <dt>类型</dt>
              <dd>{{ selected.state.remote ? "远程" : "本地" }}{{ title }}</dd>
            </div>
            <div v-if="selected.state.detected">
              <dt>格式</dt>
              <dd>{{ selected.state.detected }}</dd>
            </div>
            <div v-if="selected.state.updatedAt">
              <dt>最近更新</dt>
              <dd>{{ dateText(selected.state.updatedAt) }}</dd>
            </div>
            <div v-if="!source">
              <dt>规则数量</dt>
              <dd>{{ selected.count }}</dd>
            </div>
            <div v-if="source && selected.prefix">
              <dt>节点前缀</dt>
              <dd>{{ selected.prefix }}</dd>
            </div>
          </dl>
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
