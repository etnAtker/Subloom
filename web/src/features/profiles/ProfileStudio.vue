<script setup lang="ts">
import ProfileList from "./ProfileList.vue";
import { status } from "./profileStatus";
import DisclosureItem from "../../components/DisclosureItem.vue";
import IconButton from "../../components/IconButton.vue";
import {
  NButton,
  useMessage,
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
import { useConfirm } from "../../composables/useConfirm";
import { builtin } from "./order";
import defaultYaml from "./default.yaml?raw";
import { defaultInfoGroup, upgradeProfile } from "./profileSetup";
import DistributionDrawer from "../distribution/DistributionDrawer.vue";

import ProfileRules from "./ProfileRules.vue";
import NodeWorkspace from "./nodes/NodeWorkspace.vue";
import "./studio.css";
import InfoSettings from "./InfoSettings.vue";
import { dateText } from "../../utils/dateText";
import { computed, h, onBeforeUnmount, ref, watch } from "vue";

import {
  ArrowLeft,
  FileCode2,
  Settings2,
  Layers,
  Network,
  ListOrdered,
  Send,
} from "lucide-vue-next";
import { useStore } from "../../stores/store";
import HistoryList from "../../components/HistoryList.vue";
import type { Draft, ProfileItem, Types } from "../../api/models";
import { defineAsyncComponent } from "vue";
const YamlEditor = defineAsyncComponent(
  () => import("../../components/YamlEditor.vue"),
);
const confirmAction = useConfirm();
const message = useMessage();
const s = useStore();
type Revision = {
  id: string;
  current: boolean;
  created: string;
  builds: { id: string; created: string; inputs: string }[];
};
const historyVersion = ref(0);
function inputs(b: Revision["builds"][number]): string[] {
  return JSON.parse(b.inputs);
}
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
  await s.loadProfiles();
  if (action === "rebuild") {
    if (draft.value?.id === id) historyVersion.value++;
  } else if (action !== "copy") {
    dirty.value = false;
    await edit(id);
  }
}
const dirty = defineModel<boolean>("dirty", { required: true });
const uuid = () => crypto.randomUUID();
const draft = ref<Draft>();
const saved = computed(() => s.profiles.find((x) => x.id === draft.value?.id));
const p = computed(() => draft.value!.document);
const preview = ref("");
let previewRequest: AbortController | undefined;
onBeforeUnmount(() => previewRequest?.abort());
async function previewYaml() {
  previewRequest?.abort();
  const controller = (previewRequest = new AbortController());
  try {
    const yaml = await s.api(
      "profiles/preview",
      p.value,
      "POST",
      undefined,
      controller.signal,
    );
    if (!controller.signal.aborted) preview.value = yaml;
  } catch (error) {
    if (!controller.signal.aborted) throw error;
  }
}
const distributing = ref<ProfileItem>();
function distribute(item: ProfileItem) {
  s.error = "";
  distributing.value = item;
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
    previewRequest?.abort();
    preview.value = "";
  },
  { deep: true },
);
async function open(item?: Draft) {
  if (dirty.value && !(await confirmAction("放弃未保存的修改？"))) return;
  if (!draft.value || !item) section.value = "基础设置";
  historyVersion.value++;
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
}
let editing = 0;
async function edit(id?: string) {
  const seq = ++editing;
  const [item] = await Promise.all([
    id ? s.api("profiles/" + id) : undefined,
    s.loadResources(true),
    s.loadResources(false),
  ]);
  if (seq === editing) await open(item ?? empty());
}
async function save(publish: boolean) {
  const current = draft.value!;
  if (!current.name.trim()) throw Error("请填写配置名称");
  const submitted: Draft = JSON.parse(JSON.stringify(current));
  const id = await s.api("profiles", submitted);
  function markSaved() {
    submitted.id = current.id = id;
    submitted.version = current.version = Number(submitted.version) + 1;
    if (draft.value === current) {
      baseline = JSON.stringify(submitted);
      dirty.value = JSON.stringify(current) !== baseline;
    }
  }
  markSaved();
  try {
    if (publish) {
      const path = "profiles/" + id;
      const { added, removed }: Types["PublicationChanges"] = await s.api(
        path + "/sharing-changes",
      );
      const describe = (items: Types["GrantChange"][]) =>
        items.map((x) => x.person + " · " + x.resource).join("、");
      if (added.length || removed.length) {
        const text = [
          added.length
            ? "新增自动授权 " +
              describe(added) +
              "。接收者可读取节点凭据或复制规则连接参数。"
            : "",
          removed.length
            ? "收回自动授权 " +
              describe(removed) +
              "。将清理失效引用，重建失败的配置会暂停分发。"
            : "",
          "确认发布？",
        ].join("");
        if (!(await confirmAction(text))) {
          message.info("草稿已保存，未发布");
          return;
        }
      }
      const key = ({ resourceId, userId }: Types["GrantChange"]) => ({
        resourceId,
        userId,
      });
      await s.api(path + "/publish?version=" + current.version, {
        added: added.map(key),
        removed: removed.map(key),
      });
      markSaved();
      message.success(() => h("span", { role: "status" }, "发布成功"));
    }
  } finally {
    await s.loadProfiles();
    const latest = s.profiles.find((item) => item.id === id);
    if (
      publish &&
      draft.value === current &&
      !dirty.value &&
      latest &&
      latest.version !== current.version
    )
      await edit(id);
    historyVersion.value++;
  }
}
</script>
<template>
  <DistributionDrawer
    v-if="distributing?.id"
    :id="distributing.id"
    :name="distributing.name"
    :blocked="distributing.blocked"
    @close="distributing = undefined"
  />
  <ProfileList
    v-if="!draft"
    @create="s.run(() => edit())"
    @open="s.run(() => edit($event.id!))"
    @distribute="distribute"
  />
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
            <n-button @click="s.run(previewYaml)">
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
              @click="s.run(() => save(true), '', 'profile-save')"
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
          saved?.diagnostic && !dirty && saved.diagnostic.message !== s.error
        "
        type="error"
      >
        草稿 · {{ saved.diagnostic.message }}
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
            <template v-if="saved?.publishedRevisionId"
              ><n-button
                :loading="s.busy('profile-rebuild')"
                @click="
                  s.run(() => operation('rebuild'), '', 'profile-rebuild')
                "
              >
                重新构建
              </n-button>
              <n-button @click="s.run(() => operation('copy'), '已复制发布版')">
                复制发布版
              </n-button></template
            >
            <n-button
              v-if="saved?.publishedRevisionId"
              type="primary"
              @click="distribute(saved)"
              >分发</n-button
            >
          </div>
          <n-alert
            v-if="saved?.error && saved.error !== s.error"
            type="error"
            >{{ saved.error }}</n-alert
          >

          <n-collapse v-if="saved?.publishedRevisionId" display-directive="if"
            ><DisclosureItem title="发布历史">
              <!-- @vue-generic {Revision} -->
              <HistoryList
                :key="historyVersion"
                v-slot="{ item: r }"
                :path="'profiles/' + draft.id + '/history'"
                empty="暂无记录"
              >
                <article class="revision">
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
                    <details v-if="inputs(b).length">
                      <summary>快照 · {{ inputs(b).length }}</summary>
                      <code v-for="input in inputs(b)" :key="input">{{
                        input
                      }}</code>
                    </details>
                  </div>
                </article></HistoryList
              >
            </DisclosureItem></n-collapse
          >
        </section> </template
      ><NodeWorkspace v-else v-model="draft.document" :section="section" /></div
  ></template>
</template>
