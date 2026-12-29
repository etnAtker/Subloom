<script setup lang="ts">
import { ref } from "vue";
import { NButton, NInput, NModal, NAlert } from "naive-ui";
import { useStore } from "../../stores/store";
const s = useStore();
const changeOpen = defineModel<boolean>({ required: true });
const currentPassword = ref(""),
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
  <n-modal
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
      <n-alert v-if="s.error" role="alert" type="error">{{ s.error }}</n-alert>
      <n-button type="primary" attr-type="submit" :loading="s.busy('password')"
        >确认修改</n-button
      >
    </form></n-modal
  >
</template>
