<script setup lang="ts">
import { ref } from "vue";
import { NButton, NInput, NTag } from "naive-ui";
import { useStore } from "../../stores/store";
const s = useStore();
const dirty = defineModel<boolean>("dirty", { required: true });
const name = ref(""),
  password = ref("");
function clear() {
  selected.value = newPassword.value = newName.value = "";
  name.value = password.value = "";
  s.error = s.message = "";
  dirty.value = false;
}
function create() {
  return s.run(
    async () => {
      await s.api("users", { name: name.value, password: password.value });
      clear();
      await s.loadUsers();
    },
    "已创建",
    "create-user",
  );
}
function edit(id: string, data: object) {
  return s.run(async () => {
    await s.api("users/" + id, data, "PATCH");
    await s.loadUsers();
  }, "已更新");
}
const selected = ref(""),
  newPassword = ref(""),
  newName = ref("");
</script>
<template>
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
          >{{ u.admin ? "管理员" : u.enabled ? "已启用" : "已禁用" }}</n-tag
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
