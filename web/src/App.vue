<script setup lang="ts">
import { NModal, NInput, NButton, NAlert, NTag, useMessage } from "naive-ui";
import { useConfirm } from "./useConfirm";
import { ref, computed, watch, h, onMounted, defineAsyncComponent } from "vue";

import {
  KeyRound,
  Server,
  Activity,
  LayoutDashboard,
  Layers,
  SlidersHorizontal,
  Users,
  Workflow,
  LogOut,
  Network,
} from "lucide-vue-next";
import { useStore } from "./store";
const Studio = defineAsyncComponent(() => import("./ProfileStudio.vue"));
const ResourceView = defineAsyncComponent(() => import("./ResourceView.vue"));
const SystemView = defineAsyncComponent(() => import("./SystemView.vue"));
const confirmAction = useConfirm();
const s = useStore();
const name = ref(""),
  password = ref("");
const tab = ref("配置"),
  dirty = ref(false);
const pages = [
  ["概览", LayoutDashboard],
  ["配置", SlidersHorizontal],
  ["订阅源", Network],
  ["规则碎片", Layers],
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
const init = computed(() => !s.session?.initialized);
onMounted(() => s.run(s.refresh, "", "session"));
function clear() {
  selected.value = newPassword.value = newName.value = "";
  name.value = password.value = "";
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
async function navigate(next: string) {
  if (tab.value !== next && (await leave())) {
    clear();
    tab.value = next;
  }
}
function login() {
  return s.run(
    async () => {
      const input = { name: name.value, password: password.value };
      if (init.value) await s.api("auth/initialize", input);
      await s.api("auth/login", input);
      clear();
      await s.refresh();
    },
    "",
    "login",
  );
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
function create() {
  return s.run(
    async () => {
      await s.api("users", { name: name.value, password: password.value });
      clear();
      await s.refresh();
    },
    "已创建",
    "create-user",
  );
}
function edit(id: string, data: object) {
  return s.run(async () => {
    await s.api("users/" + id, data, "PATCH");
    await s.refresh();
  }, "已更新");
}
const selected = ref(""),
  newPassword = ref(""),
  newName = ref("");
const changeOpen = ref(false),
  currentPassword = ref(""),
  replacement = ref("");
function resetPasswordForm() {
  currentPassword.value = replacement.value = "";
}
function changePassword() {
  return s.run(
    async () => {
      await s.api("auth/password", {
        currentPassword: currentPassword.value,
        newPassword: replacement.value,
      });
      changeOpen.value = false;
      resetPasswordForm();
    },
    "密码已修改",
    "password",
  );
}
</script>
<template>
  <div class="shell" :class="{ guest: !s.session?.user }">
    <aside>
      <strong class="logo"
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
      </div>
    </aside>
    <n-modal
      v-if="s.session?.user"
      v-model:show="changeOpen"
      preset="card"
      title="修改密码"
      style="width: min(400px, 92vw)"
      @after-leave="resetPasswordForm"
    >
      <form class="password-form" @submit.prevent="changePassword">
        <label
          >当前密码<n-input
            v-model:value="currentPassword"
            type="password"
            :input-props="{ required: true, autocomplete: 'current-password' }"
        /></label>
        <label
          >新密码<n-input
            v-model:value="replacement"
            type="password"
            maxlength="256"
            :input-props="{
              required: true,
              autocomplete: 'new-password',
              minlength: '8',
            }"
        /></label>
        <n-alert v-if="s.error" role="alert" type="error">{{
          s.error
        }}</n-alert>
        <n-button
          type="primary"
          attr-type="submit"
          :loading="s.busy('password')"
          >确认修改</n-button
        >
      </form></n-modal
    >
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
      <form
        v-else-if="!s.session.user"
        class="card auth"
        @submit.prevent="login"
      >
        <div class="mark"><Workflow aria-hidden="true" /></div>
        <h1>{{ init ? "创建管理员" : "登录 Subloom" }}</h1>
        <label
          >用户名<n-input
            v-model:value.trim="name"
            maxlength="64"
            :input-props="{ required: true, autocomplete: 'username' }"
        /></label>
        <label
          >密码<n-input
            v-model:value="password"
            type="password"
            maxlength="256"
            :placeholder="init ? '至少 8 位' : ''"
            :input-props="{
              required: true,
              autocomplete: init ? 'new-password' : 'current-password',
              minlength: '8',
            }"
        /></label>
        <n-button
          block
          type="primary"
          attr-type="submit"
          :loading="s.busy('login')"
          >{{ init ? "创建并登录" : "登录" }}</n-button
        >
      </form>
      <template v-else>
        <div v-if="!['概览', '任务', '系统'].includes(tab)" class="row spread">
          <h1>{{ tab }}</h1>
          <span class="muted">{{ s.session.user.name }}</span>
        </div>
        <Studio v-if="tab === '配置'" v-model:dirty="dirty" />
        <ResourceView
          v-else-if="tab === '订阅源' || tab === '规则碎片'"
          :key="'resource-' + tab"
          v-model:dirty="dirty"
          :source="tab === '订阅源'"
        />
        <SystemView
          v-else-if="tab !== '用户'"
          :key="'system-' + tab"
          :tab="tab"
          @navigate="navigate"
        />
        <template v-else>
          <form class="card" @submit.prevent="create" @input="dirty = true">
            <h2>新增用户</h2>
            <div class="row">
              <label
                >用户名<n-input
                  v-model:value.trim="name"
                  maxlength="64"
                  :input-props="{ required: true }"
              /></label>
              <label
                >初始密码<n-input
                  v-model:value="password"
                  type="password"
                  placeholder="至少 8 位"
                  :input-props="{
                    required: true,
                    autocomplete: 'new-password',
                    minlength: '8',
                  }"
              /></label>
              <n-button
                type="primary"
                attr-type="submit"
                :loading="s.busy('create-user')"
                >创建用户</n-button
              >
            </div>
          </form>
          <section class="card record-list">
            <article v-for="u in s.users" :key="u.id">
              <div class="record-heading">
                <b>{{ u.name }}</b><n-tag
                  size="small"
                  :type="u.enabled ? 'success' : 'default'"
                  >{{
                    u.admin ? "管理员" : u.enabled ? "已启用" : "已禁用"
                  }}</n-tag
                >
                <div v-if="!u.admin" class="row-actions">
                  <n-button
                    size="small"
                    secondary
                    @click="
                      selected = u.id;
                      newName = u.name;
                      newPassword = '';
                    "
                  >
                    编辑
                  </n-button>
                  <n-button
                    size="small"
                    quaternary
                    @click="edit(u.id, { logout: true })"
                  >
                    强制注销
                  </n-button>
                  <n-button
                    size="small"
                    quaternary
                    :type="u.enabled ? 'error' : 'primary'"
                    @click="edit(u.id, { enabled: !u.enabled })"
                  >
                    {{ u.enabled ? "禁用" : "启用" }}
                  </n-button>
                </div>
              </div>
              <form
                v-if="selected === u.id"
                class="row"
                @submit.prevent="
                  edit(u.id, {
                    name: newName,
                    password: newPassword || null,
                  });
                  selected = '';
                "
              >
                <label
                  >用户名<n-input
                    v-model:value="newName"
                    :input-props="{ required: true }" /></label
                ><label
                  >重置密码<n-input
                    v-model:value="newPassword"
                    type="password"
                    placeholder="留空保留原密码"
                    :input-props="{
                      autocomplete: 'new-password',
                      minlength: '8',
                    }"
                /></label>
                <n-button @click="selected = ''">取消</n-button
                ><n-button attr-type="submit" type="primary">保存</n-button>
              </form>
            </article>
          </section>
        </template>
      </template>
    </main>
  </div>
</template>
