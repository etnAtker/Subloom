<script setup lang="ts">
import DisclosureItem from "./DisclosureItem.vue";
import IconButton from "./IconButton.vue";
import {
  NEmpty,
  NButton,
  NAlert,
  NTag,
  NTabs,
  NTab,
  NDrawer,
  NDrawerContent,
  NCheckboxGroup,
  NCheckbox,
  NCollapse,
} from "naive-ui";
import { useConfirm } from "./useConfirm";
import { builtin } from "./order";
import defaultYaml from "./default.yaml?raw";
import { defaultInfoGroup, upgradeProfile } from "./profileSetup";
import DistributionDrawer from "./DistributionDrawer.vue";

import ProfileRules from "./ProfileRules.vue";
import NodeWorkspace from "./NodeWorkspace.vue";
import "./studio.css";
import InfoSettings from "./InfoSettings.vue";
import { dateText } from "./store";
import { computed, ref, watch } from "vue";

import {
  Plus,
  ArrowLeft,
  FileCode2,
  Settings2,
  Layers,
  Network,
  ListOrdered,
  Send,
} from "lucide-vue-next";
import { useStore, type Draft } from "./store";
import { defineAsyncComponent } from "vue";
const YamlEditor = defineAsyncComponent(() => import("./YamlEditor.vue"));
const confirmAction = useConfirm();
const s = useStore();
type Revision<T> = {
  id: string;
  current: boolean;
  created: string;
  builds: { id: string; created: string; inputs: T }[];
};
const history = ref<Revision<string[]>[]>([]);
const section = ref("基础设置");
const sections = [
  ["基础设置", Settings2],
  ["节点集合", Layers],
  ["代理组", Network],
  ["分流规则", ListOrdered],
  ["分发与历史", Send],
] as const;
function nextTab(e: KeyboardEvent) {
  const tabs = Array.from(
    (e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>(
      '[role="tab"]',
    ),
  );
  const current = tabs.indexOf(e.target as HTMLElement);
  const next =
    (current + (e.key === "ArrowRight" ? 1 : -1) + tabs.length) % tabs.length;
  tabs[next].focus();
  tabs[next].click();
}
const counts = computed<Record<string, number>>(() => ({
  节点集合: p.value.collections.length,
  代理组: p.value.groups.length,
  分流规则: p.value.ruleBindings.length,
}));
async function operation(action: string) {
  const id = draft.value!.id!;
  if (action === "copy") await s.api("profiles/" + id + "/copy", {});
  else if (action === "rebuild") await s.api("profiles/" + id + "/rebuild", {});
  else {
    if (!(await confirmAction("用此版本覆盖当前草稿？"))) return;
    await s.api(
      "profiles/" +
        id +
        "/restore/" +
        action +
        "?version=" +
        draft.value!.version,
      {},
    );
  }
  await s.refresh();
  if (action === "rebuild") {
    if (draft.value?.id === id) await loadHistory();
  } else if (action !== "copy") {
    dirty.value = false;
    await open(s.profiles.find((x) => x.id === id));
  }
}
const dirty = defineModel<boolean>("dirty", { required: true });
const uuid = () => crypto.randomUUID();
const draft = ref<Draft>();
const saved = computed(() => s.profiles.find((x) => x.id === draft.value?.id));
const p = computed(() => draft.value!.document);
const preview = ref("");
const distributing = ref<Draft>();
function distribute(item: Draft) {
  s.error = "";
  distributing.value = item;
}
async function removeProfile(item: Draft) {
  const warning = item.currentBuildId ? "所有订阅链接将立即失效。" : "";
  if (!(await confirmAction("删除配置「" + item.name + "」？" + warning)))
    return;
  await s.api("profiles/" + item.id, undefined, "DELETE");
  await s.refresh();
}
function status(item: Draft) {
  if (item.blocked) return "已暂停分发";
  if (item.pending) return "等待更新";
  if (item.error) return "更新失败";
  if (!item.currentBuildId) return "未发布";
  return item.unpublishedChanges ? "有未发布修改" : "已发布";
}
const empty = (): Draft => {
  return {
    id: null,
    name: "",
    version: 0,
    document: {
      schemaVersion: 1,
      infoOptions: { generateUserInfoHeader: true, group: defaultInfoGroup() },
      baseYaml: defaultYaml,
      overrideYaml: "",
      sourceIds: s.sources.map((x) => x.id),
      collections: [],
      groups: [
        {
          id: uuid(),
          kind: "normal",
          name: "PROXY",
          strategy: "select",
          members: [builtin("DIRECT")],
        },
      ],
      ruleBindings: [],
    },
  };
};
async function restoreDefaults() {
  if (
    !p.value.baseYaml.trim() ||
    (await confirmAction("用默认预设替换当前基础 YAML？"))
  )
    p.value.baseYaml = defaultYaml;
}
let baseline = "";
watch(
  draft,
  () => {
    dirty.value = JSON.stringify(draft.value) !== baseline;
    preview.value = "";
  },
  { deep: true },
);
async function open(item?: Draft) {
  if (dirty.value && !(await confirmAction("放弃未保存的修改？"))) return;
  if (!draft.value || !item) section.value = "基础设置";
  history.value = [];
  if (item && !item.document.infoOptions)
    item.document.infoOptions = { generateUserInfoHeader: true, group: null };
  if (item)
    upgradeProfile(
      item.document,
      new Set(s.states.filter((x) => x.remote).map((x) => x.id)),
    );
  baseline = JSON.stringify(item);
  draft.value = item ? JSON.parse(baseline) : undefined;
  dirty.value = false;
  s.message = s.error = "";
  if (item?.id) void s.run(loadHistory);
}
async function loadHistory() {
  const id = draft.value?.id;
  const revisions: Revision<string>[] = await s.api(
    "profiles/" + id + "/history",
  );
  if (draft.value?.id !== id) return;
  history.value = revisions.map((r) => ({
    ...r,
    builds: r.builds.map((b) => ({ ...b, inputs: JSON.parse(b.inputs) })),
  }));
}
async function save(publish: boolean) {
  const current = draft.value!;
  if (!current.name.trim()) throw Error("请填写配置名称");
  const id = await s.api("profiles", current);
  current.id = id;
  current.version = Number(current.version) + 1;
  await s.refresh();
  if (publish) {
    try {
      await s.api("profiles/" + id + "/publish?version=" + current.version, {});
    } finally {
      await s.refresh();
      baseline = JSON.stringify(s.profiles.find((x) => x.id === id));
      draft.value = JSON.parse(baseline);
      await loadHistory();
    }
    return;
  }
  baseline = JSON.stringify(s.profiles.find((x) => x.id === id));
  draft.value = JSON.parse(baseline);
  dirty.value = false;
  await loadHistory();
}
</script>
<template>
  <DistributionDrawer
    v-if="distributing?.id"
    :id="distributing.id"
    :name="distributing.name"
    @close="distributing = undefined"
  />
  <template v-if="!draft">
    <div class="row spread">
      <b>{{ s.profiles.length }} 个配置</b>
      <n-button type="primary" @click="open(empty())"
        ><Plus />新建配置</n-button
      >
    </div>
    <n-empty v-if="!s.profiles.length" description="还没有配置" />
    <section v-else class="profile-list">
      <article v-for="item in s.profiles" :key="item.id!" class="profile-entry">
        <div class="profile-summary">
          <n-button text class="profile-link" @click="open(item)">{{
            item.name
          }}</n-button>
          <n-tag
            size="small"
            :bordered="false"
            :type="
              item.blocked || item.error
                ? 'error'
                : item.unpublishedChanges || item.pending
                  ? 'warning'
                  : item.currentBuildId
                    ? 'success'
                    : 'default'
            "
            >{{ status(item) }}</n-tag
          >
          <small v-if="item.error" class="error">{{ item.error }}</small>
        </div>
        <div class="profile-tools">
          <n-button size="small" secondary @click="open(item)">编辑</n-button>
          <n-button
            v-if="item.currentBuildId"
            size="small"
            type="primary"
            secondary
            @click="distribute(item)"
            >分发</n-button
          >
          <n-button
            type="error"
            quaternary
            @click="s.run(() => removeProfile(item))"
            >删除</n-button
          >
        </div>
      </article>
    </section>
    <section v-if="s.shared.length" class="card">
      <h2>共享给我</h2>
      <div v-for="item in s.shared" :key="item.id!" class="row spread">
        <b>{{ item.name }}</b>
        <n-button
          @click="
            s.run(async () => {
              await s.api('profiles/' + item.id + '/copy', {});
              await s.refresh();
            }, '已创建私有草稿')
          "
        >
          浅复制
        </n-button>
      </div>
    </section>
  </template>
  <template v-else>
    <div class="studio">
      <div class="studio-bar">
        <div class="studio-tools">
          <IconButton label="返回列表" @click="open()">
            <ArrowLeft />
          </IconButton>
          <input
            v-model="draft.name"
            class="profile-name"
            aria-label="配置名称"
            placeholder="配置名称"
          />
          <span class="save-state" :class="{ changed: dirty }">{{
            dirty ? "未保存" : !draft.id ? "新配置" : status(saved ?? draft)
          }}</span>
          <div class="studio-actions">
            <n-button
              @click="
                s.run(async () => {
                  preview = await s.api('profiles/preview', p);
                })
              "
            >
              <FileCode2 />预览 YAML
            </n-button>
            <n-button
              :disabled="s.busy('profile-save')"
              @click="s.run(() => save(false), '草稿已保存', 'profile-save')"
            >
              保存草稿
            </n-button>
            <n-button
              type="primary"
              :loading="s.busy('profile-save')"
              @click="s.run(() => save(true), '发布成功', 'profile-save')"
              >保存并发布</n-button
            >
          </div>
        </div>
        <n-tabs
          v-model:value="section"
          class="section-tabs"
          role="tablist"
          aria-label="配置分区"
          type="line"
          :tabs-padding="2"
          @keydown.left.prevent="nextTab"
          @keydown.right.prevent="nextTab"
        >
          <n-tab
            v-for="[name, icon] in sections"
            :key="name"
            :name="name"
            role="tab"
            :aria-selected="section === name"
            :tabindex="section === name ? 0 : -1"
            :aria-label="name"
          >
            <component :is="icon" aria-hidden="true" />{{ name }}
            <small v-if="counts[name] !== undefined" aria-hidden="true">{{
              counts[name]
            }}</small>
          </n-tab>
        </n-tabs>
      </div>
      <n-drawer
        :show="!!preview"
        :width="'min(720px, 96vw)'"
        @update:show="preview = ''"
      >
        <n-drawer-content title="预览 YAML" closable>
          <pre class="yaml-output">{{ preview }}</pre>
        </n-drawer-content>
      </n-drawer>
      <n-alert
        v-if="
          draft.diagnostic && !dirty && draft.diagnostic.message !== s.error
        "
        type="error"
      >
        草稿 · {{ draft.diagnostic.message }}
      </n-alert>
      <template v-if="section === '基础设置'">
        <section class="card">
          <h2>关联来源</h2>
          <n-button
            v-for="id in p.sourceIds.filter(
              (id) => !s.sources.some((x) => x.id === id),
            )"
            :key="id"
            @click="p.sourceIds = p.sourceIds.filter((x) => x !== id)"
          >
            移除失效来源 · {{ id.slice(0, 8) }}
          </n-button>
          <span v-if="!s.sources.length">请先在订阅源页面添加节点</span>
          <n-checkbox-group v-model:value="p.sourceIds" class="row">
            <n-checkbox
              v-for="src in s.sources"
              :key="src.id"
              :value="src.id"
              :label="src.name"
            />
          </n-checkbox-group>
        </section>

        <section class="card">
          <div class="row spread">
            <h2>基础与覆写</h2>
            <n-button
              size="small"
              :disabled="p.baseYaml === defaultYaml"
              @click="restoreDefaults"
              >恢复默认基础 YAML</n-button
            >
          </div>
          <YamlEditor v-model="p.baseYaml" label="基础 YAML" /><YamlEditor
            v-model="p.overrideYaml"
            label="覆写 YAML"
          />
        </section>
        <InfoSettings v-if="p.infoOptions" v-model="p.infoOptions" />
      </template>
      <ProfileRules
        v-else-if="section === '分流规则'"
        v-model="draft.document"
      />
      <template v-else-if="section === '分发与历史'">
        <p v-if="!draft.id" class="card">
          保存草稿后可管理版本，发布后可创建链接。
        </p>
        <section v-if="draft.id" class="card">
          <div class="row">
            <template v-if="draft.currentBuildId"
              ><n-button
                :loading="s.busy('profile-rebuild')"
                @click="s.run(() => operation('rebuild'), '', 'profile-rebuild')"
              >
                重新构建
              </n-button>
              <n-button @click="s.run(() => operation('copy'), '已复制发布版')">
                复制发布版
              </n-button></template
            >
            <n-button
              v-if="draft.currentBuildId"
              type="primary"
              @click="distribute(draft)"
              >分发</n-button
            >
          </div>
          <n-alert v-if="saved?.error && saved.error !== s.error" type="error">{{
            saved.error
          }}</n-alert>

          <n-collapse v-if="history.length"
            ><DisclosureItem title="发布历史">
              <article v-for="r in history" :key="r.id" class="revision">
                <div class="record-heading">
                  <b>{{ dateText(r.created) }}</b>
                  <n-tag
                    v-if="r.current"
                    type="success"
                    :bordered="false"
                    size="small"
                    >当前发布</n-tag
                  >
                  <n-button
                    size="small"
                    secondary
                    @click="s.run(() => operation(r.id), '已恢复为草稿')"
                    >恢复到草稿</n-button
                  >
                </div>
                <div v-for="b in r.builds" :key="b.id" class="build-line">
                  <time>构建于 {{ dateText(b.created) }}</time>
                  <details v-if="b.inputs.length">
                    <summary>快照 · {{ b.inputs.length }}</summary>
                    <code v-for="input in b.inputs" :key="input">{{
                      input
                    }}</code>
                  </details>
                </div>
              </article>
            </DisclosureItem></n-collapse
          >
        </section> </template
      ><NodeWorkspace v-else v-model="draft.document" :section="section" /></div
  ></template>
</template>
