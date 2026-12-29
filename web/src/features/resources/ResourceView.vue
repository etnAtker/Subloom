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
  useMessage,
} from "naive-ui";
import { Ellipsis, RefreshCw, ArrowLeft } from "lucide-vue-next";

import ContentPreview from "../../components/ContentPreview.vue";
import SharePanel from "../sharing/SharePanel.vue";
import BatchEdit from "./BatchEdit.vue";
import BatchResources from "./BatchResources.vue";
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
const list = useResourceRows(props.source);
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
const query = ref(""),
  selected = computed(() => list.value.find((x) => x.id === id.value));
const detail = ref(false),
  bulk = ref(false),
  sharing = ref(false),
  showRefs = ref(false);
const refs = ref<{ name: string; draft: boolean; published: boolean }[]>([]);
const nameInput = ref<InstanceType<typeof ResourceEditor>>(),
  panel = ref<HTMLElement>();
const { refreshing, refresh } = useResourceRefresh();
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
