<script setup lang="ts">
import { NButton, NAlert, useMessage } from "naive-ui";
import { useConfirm } from "./composables/useConfirm";
import { ref, watch, h, onMounted, defineAsyncComponent } from "vue";

import {
  KeyRound,
  Server,
  Activity,
  LayoutDashboard,
  Layers,
  SlidersHorizontal,
  Users,
  Workflow,
  Share2,
  LogOut,
  Network,
} from "lucide-vue-next";
import { useStore } from "./stores/store";
import PasswordDialog from "./features/auth/PasswordDialog.vue";
import LoginForm from "./features/auth/LoginForm.vue";
const Studio = defineAsyncComponent(
  () => import("./features/profiles/ProfileStudio.vue"),
);
const SharingView = defineAsyncComponent(
  () => import("./features/sharing/SharingView.vue"),
);
const resourceId = ref("");
const ResourceView = defineAsyncComponent(
  () => import("./features/resources/ResourceView.vue"),
);
const OverviewView = defineAsyncComponent(
  () => import("./features/overview/OverviewView.vue"),
);
const TaskView = defineAsyncComponent(
  () => import("./features/tasks/TaskView.vue"),
);
const UserView = defineAsyncComponent(
  () => import("./features/users/UserView.vue"),
);
const changeOpen = ref(false);
const SystemView = defineAsyncComponent(
  () => import("./features/system/SystemView.vue"),
);
const confirmAction = useConfirm();
const s = useStore();
const tab = ref("配置"),
  dirty = ref(false);
const pages = [
  ["概览", LayoutDashboard],
  ["配置", SlidersHorizontal],
  ["订阅源", Network],
  ["规则碎片", Layers],
  ["共享管理", Share2],
  ["任务", Activity],
  ["系统", Server],
  ["用户", Users],
] as const;
const message = useMessage();
watch(
  () => s.message,
  (value) => {
    if (value) message.success(() => h("span", { role: "status" }, value));
    else message.destroyAll();
  },
  { flush: "sync" },
);
onMounted(() => s.run(s.refresh, "", "session"));
const ready = ref(false);
let navigation = 0;
async function loadPage() {
  const seq = ++navigation;
  ready.value = false;
  if (!s.session?.user) return;
  const page = tab.value;
  await s.run(
    async () => {
      if (page === "配置")
        await Promise.all([s.loadProfiles(), s.loadShared()]);
      else if (page === "订阅源" || page === "规则碎片")
        await Promise.all([
          s.loadResources(page === "订阅源"),
          s.loadAgents(),
          s.loadMirrors(),
        ]);
      else if (page === "用户") await s.loadUsers();
      if (seq === navigation) ready.value = true;
    },
    "",
    "page-" + seq,
  );
}
watch([tab, () => s.session?.user?.id], loadPage);
function clear() {
  s.error = s.message = "";
  dirty.value = false;
}
async function leave() {
  return !dirty.value || (await confirmAction("放弃未保存的修改？"));
}
window.addEventListener("beforeunload", (e) => {
  if (dirty.value) {
    e.preventDefault();
    e.returnValue = true;
  }
});
async function navigate(next: string, target = "") {
  if (tab.value !== next && (await leave())) {
    clear();
    resourceId.value = target;
    tab.value = next;
  }
}
async function logout() {
  if (await leave())
    return s.run(async () => {
      await s.api("auth/logout", {});
      clear();
      tab.value = "配置";
      await s.refresh();
    });
}
</script>
<template>
  <div class="shell" :class="{ guest: !s.session?.user }">
    <aside>
      <strong class="logo" :title="s.session?.serverVersion ?? undefined"
        ><Workflow aria-hidden="true" /><span>Subloom</span></strong
      >
      <nav v-if="s.session?.user">
        <template v-for="[title, icon] in pages" :key="title">
          <button
            v-if="!['用户', '系统'].includes(title) || s.session.user.admin"
            :aria-label="title"
            :title="title"
            :aria-current="tab === title ? 'page' : undefined"
            @click="navigate(title)"
          >
            <component :is="icon" aria-hidden="true" /><span>{{ title }}</span>
          </button>
        </template>
      </nav>
      <div v-if="s.session?.user" class="tools">
        <button
          v-if="!s.session.user.admin"
          aria-label="修改密码"
          title="修改密码"
          @click="
            s.error = '';
            changeOpen = true;
          "
        >
          <KeyRound aria-hidden="true" /><span class="tool-label"
            >修改密码</span
          >
        </button>
        <button aria-label="退出" title="退出" @click="logout">
          <LogOut aria-hidden="true" /><span class="tool-label">退出</span>
        </button>
        <small v-if="s.session.serverVersion" class="server-version">{{
          s.session.serverVersion
        }}</small>
      </div>
    </aside>
    <PasswordDialog v-if="s.session?.user" v-model="changeOpen" />
    <main>
      <n-alert
        v-if="s.error && !changeOpen"
        role="alert"
        type="error"
        closable
        @close="s.error = ''"
        >{{ s.error }}</n-alert
      >
      <template v-if="!s.session"
        ><n-button
          v-if="!s.busy('session')"
          @click="s.run(s.refresh, '', 'session')"
        >
          重试
        </n-button></template
      >
      <LoginForm v-else-if="!s.session.user" />
      <template v-else-if="!ready">
        <n-button v-if="!s.busy('page-' + navigation)" @click="loadPage"
          >重试</n-button
        >
      </template>
      <template v-else>
        <div v-if="!['概览', '任务', '系统'].includes(tab)" class="row spread">
          <h1>{{ tab }}</h1>
          <span class="muted">{{ s.session.user.name }}</span>
        </div>
        <Studio v-if="tab === '配置'" v-model:dirty="dirty" />
        <SharingView
          v-else-if="tab === '共享管理'"
          @open="navigate($event.kind, $event.id)"
        />
        <ResourceView
          v-else-if="tab === '订阅源' || tab === '规则碎片'"
          :key="'resource-' + tab"
          v-model:dirty="dirty"
          :initial-id="resourceId"
          :source="tab === '订阅源'"
        />
        <OverviewView v-else-if="tab === '概览'" @navigate="navigate" />
        <TaskView v-else-if="tab === '任务'" />
        <SystemView v-else-if="tab === '系统'" />
        <UserView v-else v-model:dirty="dirty" />
      </template>
    </main>
  </div>
</template>
