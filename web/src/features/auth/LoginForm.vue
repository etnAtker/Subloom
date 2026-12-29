<script setup lang="ts">
import { computed, ref } from "vue";
import { NButton, NInput } from "naive-ui";
import { Workflow } from "lucide-vue-next";
import { useStore } from "../../stores/store";
const s = useStore();
const name = ref(""),
  password = ref("");
const init = computed(() => !s.session?.initialized);
function login() {
  return s.run(
    async () => {
      const input = { name: name.value, password: password.value };
      if (init.value) await s.api("auth/initialize", input);
      await s.api("auth/login", input);
      name.value = password.value = "";
      await s.refresh();
    },
    "",
    "login",
  );
}
</script>
<template>
  <form class="card auth" @submit.prevent="login">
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
</template>
